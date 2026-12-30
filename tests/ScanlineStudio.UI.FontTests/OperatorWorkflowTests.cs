using System.Globalization;
using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using ScanlineStudio.Abstractions.Localization;
using ScanlineStudio.Application;
using ScanlineStudio.Abstractions.Imaging;
using ScanlineStudio.Settings;
using ScanlineStudio.Core.Localization;
using ScanlineStudio.UI.Settings;
using ScanlineStudio.UI.Services;
using ScanlineStudio.UI.Tests;
using ScanlineStudio.UI.ViewModels;
using ScanlineStudio.UI.Views;

namespace ScanlineStudio.UI.FontTests;

public sealed class OperatorWorkflowTests
{
    public static IEnumerable<object[]> LanguageScales()
    {
        var locale = new JsonLocalizationService(Path.Combine(Path.GetDirectoryName(RealWindowTestSupport.FontPath)!, "..", "locale"),
            NullLogger<JsonLocalizationService>.Instance);
        foreach (var culture in locale.AvailableCultures)
        {
            yield return [culture.Name, AppFontScale.Normal];
            yield return [culture.Name, AppFontScale.Large];
        }
    }

    [AvaloniaTheory]
    [MemberData(nameof(LanguageScales))]
    public async Task PriorityActionsOnShortDesktop(string language, AppFontScale scale)
    {
        var original = App.Services;
        var locale = new JsonLocalizationService(Path.Combine(Path.GetDirectoryName(RealWindowTestSupport.FontPath)!, "..", "locale"),
            NullLogger<JsonLocalizationService>.Instance);
        await locale.SetCultureAsync(CultureInfo.GetCultureInfo(language));
        using var services = new ServiceCollection().AddSingleton<ILocalizationService>(locale).BuildServiceProvider();
        App.Services = services;
        MainWindow? window = null;
        try
        {
            App.ApplyFontScale(scale);
            var session = new FakeSstvSessionService { AvailableModes = ScanlineStudio.Core.Sstv.SstvModeRegistry.All };
            var history = new FakeReceiveHistoryStore
            {
                EntriesToReturn = [new ReceiveHistoryEntry("1", DateTimeOffset.UtcNow, "robot36", "frame.png", null, ReceiveDecodeState.Completed)],
                ThumbnailToReturn = RealWindowTestSupport.CreateSource(320, 256)
            };
            var vm = CreateMain(session, locale, services, new FakeTemplateStore(), realImages: true, arrivals: history);
            window = new MainWindow { Width = 1280, Height = 640, DataContext = vm };
            window.Show();
            RealWindowTestSupport.PumpDispatcher();
            await vm.Tour.EndCommand.ExecuteAsync(null);
            Button Find(string name) => window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == name);
            void Show(int tab)
            {
                vm.SelectedTabIndex = tab;
                RealWindowTestSupport.PumpDispatcher();
            }

            var abort = window.GetVisualDescendants().OfType<Button>().Single(b => b.Command == vm.RxImage.AbortCommand);
            session.SyncSource = ScanlineStudio.Abstractions.Sstv.SstvSyncSource.Locked;
            vm.RxImage.PollTelemetry();
            RealWindowTestSupport.PumpDispatcher();
            Assert.True(abort.IsEffectivelyEnabled);
            Click(abort, window);
            Assert.Equal(1, session.AbortReceptionCallCount);
            session.SyncSource = ScanlineStudio.Abstractions.Sstv.SstvSyncSource.Idle;
            Click(Find("ToggleRx"), window);
            vm.RxImage.PollTelemetry();
            RealWindowTestSupport.PumpDispatcher();
            Assert.False(abort.IsEffectivelyEnabled);
            Assert.False(Find("WavRecord").IsEffectivelyEnabled);
            Assert.Equal(locale.GetString("Workflow.DetectionEnabled"), Find("RxListening").Content);
            Assert.True(Find("RxListening").IsEffectivelyEnabled);
            Click(Find("ToggleRx"), window);
            vm.RxImage.PollTelemetry();
            RealWindowTestSupport.PumpDispatcher();
            Assert.True(Find("WavRecord").IsEffectivelyEnabled);

            Show(MainViewModel.TransmitTabIndex);
            CheckVisible(Find("StartWithPhoto"), window);
            CheckVisible(Find("StartWithText"), window);
            Assert.Same(vm.TxControls.SelectImageCommand, Find("StartWithPhoto").Command);
            Assert.False(Find("TransmitButton").IsEffectivelyEnabled);
            Click(Find("TransmitButton"), window);
            Assert.Empty(session.TransmitCalls);
            Click(Find("StartWithText"), window);
            Assert.True(Find("TransmitButton").IsEffectivelyEnabled);
            vm.ActiveEditor!.UndoCommand.Execute(null);
            RealWindowTestSupport.PumpDispatcher();
            Assert.False(Find("TransmitButton").IsEffectivelyEnabled);
            vm.TxControls.SelectedTarget = vm.TxControls.AvailableTargets[^1];
            RealWindowTestSupport.PumpDispatcher();
            Assert.True(vm.TxControls.IsDrmSelected);
            Assert.False(Find("TransmitButton").IsEffectivelyEnabled);
            Assert.Empty(session.TransmitDrmCalls);

            Show(MainViewModel.GalleryTabIndex);
            vm.RxHistory.FilterFlaggedOnly = true;
            RealWindowTestSupport.PumpDispatcher();
            CheckVisible(Find("ResetGallery"), window);
            Click(Find("ResetGallery"), window);
            vm.RxHistory.SelectedEntry = Assert.Single(vm.RxHistory.FilteredEntries);
            RealWindowTestSupport.PumpDispatcher();
            CheckVisible(Find("GalleryReply"), window);
            Assert.True(window.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Name == "GalleryReplyHint").IsEffectivelyVisible);

            Show(MainViewModel.LogbookTabIndex);
            CheckVisible(Find("ShowScoreboard"), window);
            Assert.True(window.FindControl<TextBox>("LogCall")!.Bounds.Width > 85);
            var save = window.GetVisualDescendants().OfType<Button>().Single(b => b.Command == vm.Logbook.LogCommand);
            CheckVisible(save, window);
            vm.Logbook.FormCallsign = "DL1ABC";
            RealWindowTestSupport.PumpDispatcher();
            Click(save, window);
            Assert.Equal("DL1ABC", Assert.Single(vm.Logbook.Entries).Callsign);
            var export = Find("AdifExport");
            CheckVisible(export, window);
            var menu = Assert.IsType<MenuFlyout>(export.Flyout);
            menu.ShowAt(export);
            RealWindowTestSupport.PumpDispatcher();
            var items = menu.Items.OfType<MenuItem>().ToArray();
            Assert.Equal(2, items.Length);
            Assert.All(items, item => Assert.Same(vm.Logbook.ExportAdifCommand, item.Command));
            Assert.Equal("All", items[0].CommandParameter);
            Assert.Null(items[1].CommandParameter);
            Assert.Equal(vm.Logbook.ExportMatchesLabel, items[1].Header);
            menu.Hide();
        }
        finally
        {
            if (window?.IsVisible == true) window.Close();
            Dispatcher.UIThread.RunJobs();
            App.ApplyFontScale(AppFontScale.Normal);
            App.Services = original;
        }
    }

    [AvaloniaTheory]
    [MemberData(nameof(LanguageScales))]
    public async Task ReplyFromReceiveKeepsSendControlsVisible(string language, AppFontScale scale)
    {
        var original = App.Services;
        var locale = new JsonLocalizationService(Path.Combine(Path.GetDirectoryName(RealWindowTestSupport.FontPath)!, "..", "locale"),
            NullLogger<JsonLocalizationService>.Instance);
        await locale.SetCultureAsync(CultureInfo.GetCultureInfo(language));
        using var services = new ServiceCollection().AddSingleton<ILocalizationService>(locale).BuildServiceProvider();
        App.Services = services;
        MainWindow? window = null;
        try
        {
            App.ApplyFontScale(scale);
            var session = new FakeSstvSessionService { AvailableModes = [RealWindowTestSupport.TestMode] };
            var templates = new FakeTemplateStore();
            var seeder = new DefaultTemplateSeeder(templates, new FakeSettingsStore(), locale,
                NullLogger<DefaultTemplateSeeder>.Instance, "missing-backdrops");
            await seeder.SeedIfNeededAsync();
            var vm = CreateMain(session, locale, services, templates);
            window = new MainWindow { Width = 1280, Height = 720, DataContext = vm };
            window.Show();
            Dispatcher.UIThread.RunJobs();
            await vm.Tour.EndCommand.ExecuteAsync(null);
            var editor = Assert.IsType<TxImageEditorPaneViewModel>(vm.ActiveEditor);
            var capture = window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "ToggleRx");
            CheckVisible(capture, window);
            var labels = window.GetVisualDescendants().OfType<TextBlock>().ToArray();
            var favourites = labels.Single(t => t.Text == locale.GetString("RadioStatus.FavouritesHeader") && t.Classes.Contains("IndustryGbTitle"));
            var transceiver = labels.Single(t => t.Text == locale.GetString("RadioStatus.TransceiverHeader") && t.Classes.Contains("IndustryGbTitle"));
            var state = labels.Single(t => t.Name == "RxState");
            double CenterY(TextBlock t) => t.TranslatePoint(new Point(0, t.Bounds.Height / 2), window)!.Value.Y;
            Assert.InRange(Math.Abs(CenterY(favourites) - CenterY(transceiver)), 0, 1);
            Assert.InRange(Math.Abs(CenterY(favourites) - CenterY(state)), 0, 1);
            Assert.Equal(locale.GetString("Workflow.StopRx"), capture.Content);
            vm.RadioStatus.ToggleCaptureCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();
            Assert.False(session.IsReceiving);
            Assert.Equal(locale.GetString("Workflow.StartRx"), capture.Content);
            vm.RadioStatus.ToggleCaptureCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(locale.GetString("Workflow.StopRx"), capture.Content);
            Assert.True(session.IsReceiving);
            session.ActiveReceiveMode = RealWindowTestSupport.TestMode;
            vm.RxImage.PollTelemetry();
            Dispatcher.UIThread.RunJobs();
            CheckVisible(window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "RestartRxMode"), window);
            await editor.ReadyRack.RefreshAsync();
            session.CurrentReceptionSequence = 1;
            session.RaiseModeDetected(RealWindowTestSupport.TestMode);
            Dispatcher.UIThread.RunJobs();
            vm.RxImage.OverrideCallsign = "PA0ABC";
            Dispatcher.UIThread.RunJobs();
            var picture = window.GetVisualDescendants().OfType<Border>().Single(c => c.Name == "IncomingPicture");
            var viewport = window.GetVisualDescendants().OfType<Grid>().Single(c => c.Name == "PictureViewport");
            Assert.True(viewport.Bounds.Height > 100);
            foreach (var corner in new[] { new Point(0, 0), new Point(320, 0), new Point(0, 256), new Point(320, 256) })
            {
                var point = picture.TranslatePoint(corner, viewport)!.Value;
                Assert.InRange(point.X, -1, viewport.Bounds.Width + 1);
                Assert.InRange(point.Y, -1, viewport.Bounds.Height + 1);
                var screen = picture.TranslatePoint(corner, window)!.Value;
                Assert.InRange(screen.X, 0, window.ClientSize.Width);
                Assert.InRange(screen.Y, 0, window.ClientSize.Height);
            }
            var plot = window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "ShowPlot");
            var height = viewport.Bounds.Height;
            Click(plot, window);
            Assert.True(viewport.Bounds.Height > height + 100);
            Click(plot, window);
            Assert.Equal(height, viewport.Bounds.Height);
            CheckVisible(window.GetVisualDescendants().OfType<Button>().Single(b => b.Command == vm.RxImage.AbortCommand), window);
            CheckVisible(window.GetVisualDescendants().OfType<Button>().Single(b => b.Command == vm.RxImage.ToggleRecordingCommand), window);
            var prepare = window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "PrepareReply");
            Assert.Same(vm.PrepareReplyCommand, prepare.Command);
            Assert.True(prepare.IsEffectivelyEnabled);
            CheckVisible(prepare, window);
            var actions = window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "PictureActions");
            CheckVisible(actions, window);
            var menu = Assert.IsType<MenuFlyout>(actions.Flyout);
            menu.ShowAt(actions);
            Dispatcher.UIThread.RunJobs();
            var items = menu.Items.OfType<MenuItem>().ToArray();
            Assert.Equal(4, items.Length);
            Assert.Same(vm.TxControls.CopyReceivedImageToTxCommand, items[0].Command);
            Assert.Same(vm.InsertReceptionCommand, items[1].Command);
            Assert.Same(vm.RxImage.SaveFrameCommand, items[2].Command);
            Assert.Same(vm.RxImage.RedecodeCommand, items[3].Command);
            menu.Hide();
            await vm.PrepareReplyCommand.ExecuteAsync(null);
            Dispatcher.UIThread.RunJobs();
            var reply = window.GetVisualDescendants().OfType<Button>().Single(b => b.Command == editor.RecallStarterCommand && b.CommandParameter as string == "Picture");
            CheckVisible(reply, window);
            reply.Command!.Execute(reply.CommandParameter);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("PA0ABC", Assert.Single(editor.TemplateVariableRows, row => row.Key == "his_call").Value);
            Assert.True(editor.HasReplyFrame);
            Assert.Equal(locale.GetString("Workflow.PicturePending"), editor.ReplyPictureStatus);
            editor.AddBoxElementCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();
            CheckVisible(window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "ContextBarSaveButton"), window);
            CheckVisible(window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "ExportOutgoing"), window);
            var canvas = window.GetVisualDescendants().OfType<ScrollViewer>().Single(v => v.Name == "EditorScrollViewer");
            Assert.True(canvas.Bounds.Height >= 100, $"Visible canvas height {canvas.Bounds.Height}");
            var send = window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "TransmitButton");
            CheckVisible(send, window);
            var call = window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "SetMyCall");
            CheckVisible(call, window);
            Assert.Same(vm.OpenOptionsToTxTabCommand, call.Command);
            editor.RefreshOperatorSettings(new OperatorSettings { Callsign = "G0ABC" });
            Dispatcher.UIThread.RunJobs();
            Assert.False(call.IsVisible);
            Assert.Contains(window.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == locale.GetString("Workflow.SentReport"));
            CheckVisible(window.GetVisualDescendants().OfType<Button>().Single(b => b.Command == vm.TxControls.StopTransmitCommand), window);
            var log = window.GetVisualDescendants().OfType<Button>().Single(b => b.Command == vm.OpenReplyLogCommand);
            CheckVisible(log, window);
            Assert.True(log.IsEffectivelyEnabled);
            await vm.OpenReplyLogCommand.ExecuteAsync(null);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("PA0ABC", vm.Logbook.FormCallsign);
            Assert.Contains(window.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == locale.GetString("Workflow.PicturePending"));
            CheckVisible(window.GetVisualDescendants().OfType<Button>().Single(b => b.Command == vm.Logbook.EndNowCommand), window);
            Assert.Empty(session.TransmitCalls);

            session.BlockUntilCancelled = true;
            editor.ApplyAndTransmitCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();
            Assert.True(vm.TxControls.IsTransmitting);
            Assert.False(vm.RadioStatus.TuneCommand.CanExecute(null));
            vm.RadioStatus.OpenFavouritesEditorCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();
            var dialog = Assert.Single(window.OwnedWindows.OfType<FavouritesEditorWindowView>());
            var stop = dialog.GetVisualDescendants().OfType<Button>().Single(b => b.Command == vm.TxControls.StopTransmitCommand);
            CheckVisible(stop, dialog);
            Assert.True(stop.IsEffectivelyEnabled);
            Click(stop, dialog);
            await vm.TxControls.TransmitCommand.ExecutionTask!.WaitAsync(TimeSpan.FromSeconds(3));
            Assert.False(vm.TxControls.IsTransmitting);
            dialog.Close();

            vm.Logbook.FormNotes = "keep";
            window.Close();
            Dispatcher.UIThread.RunJobs();
            var discard = Assert.Single(window.OwnedWindows.OfType<ConfirmActionDialogView>());
            Assert.IsType<ConfirmActionDialogViewModel>(discard.DataContext).CancelCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();
            Assert.True(window.IsVisible);
            Assert.Equal("keep", vm.Logbook.FormNotes);
            vm.Logbook.ConfirmRequested = _ => Task.FromResult(true);
            window.Close();
            Dispatcher.UIThread.RunJobs();
            Assert.False(window.IsVisible);
        }
        finally
        {
            if (window?.DataContext is MainViewModel vm) vm.Logbook.ConfirmRequested = _ => Task.FromResult(true);
            if (window?.IsVisible == true) window.Close();
            Dispatcher.UIThread.RunJobs();
            App.ApplyFontScale(AppFontScale.Normal);
            App.Services = original;
        }
    }

    [AvaloniaTheory]
    [MemberData(nameof(LanguageScales))]
    public async Task ReceiverInputOnShortDesktop(string language, AppFontScale scale)
    {
        var original = App.Services;
        var locale = new JsonLocalizationService(Path.Combine(Path.GetDirectoryName(RealWindowTestSupport.FontPath)!, "..", "locale"),
            NullLogger<JsonLocalizationService>.Instance);
        await locale.SetCultureAsync(CultureInfo.GetCultureInfo(language));
        using var store = new FakeSettingsStore();
        var session = new FakeSstvSessionService { AvailableModes = ScanlineStudio.Core.Sstv.SstvModeRegistry.All };
        session.SignalPeakLevel = 0.28;
        var devices = new FakeAudioDeviceEnumerator();
        using var services = new ServiceCollection().AddSingleton<ILocalizationService>(locale)
            .AddSingleton<Func<OptionsWindowViewModel>>(() => new OptionsWindowViewModel(TestOptionsSettings.Create(store),
                locale, devices, new FakeLogbookSessionService(), store,
                new FakeRadioSessionService(), new FakeHamlibDiscoveryService(), new FakeFilePickerService(),
                session, new FakeSerialPortEnumerator(), new FakeReceiveHistoryStore(),
                new FakeAppLocationsService(), new FakeApplicationRestarter(), new FakeAppearanceSettingsService(),
                NullLogger<OptionsWindowViewModel>.Instance)).BuildServiceProvider();
        App.Services = services;
        MainWindow? main = null;
        try
        {
            App.ApplyFontScale(scale);
            var vm = CreateMain(session, locale, services, new FakeTemplateStore(), realImages: true, store: store);
            main = new MainWindow { Width = 1280, Height = 640, DataContext = vm };
            main.Show();
            RealWindowTestSupport.PumpDispatcher();
            await vm.Tour.EndCommand.ExecuteAsync(null);
            var button = main.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "CheckInput");
            var hint = main.GetVisualDescendants().OfType<TextBlock>().Single(b => b.Name == "InputHint");
            OptionsWindowView OpenSettings()
            {
                Click(button, main);
                var dialog = Assert.Single(main.OwnedWindows.OfType<OptionsWindowView>());
                dialog.Width = 660;
                dialog.Height = 420;
                RealWindowTestSupport.PumpDispatcher();
                return dialog;
            }
            CheckVisible(button, main);
            // A guest can see an incoming test pattern without entering a callsign or visiting setup.
            session.ActiveCaptureDevice = new("usb", "USB Audio CODEC", 1, 0, [48000], true);
            session.RawInputPeakLevel = 0.4;
            vm.RxImage.PollTelemetry();
            var buffer = (FakeReceivedImageBuffer)session.ReceivedImage;
            var bars = new Rgb24[] { new(255,255,255), new(255,255,0), new(0,255,255), new(0,255,0),
                new(255,0,255), new(255,0,0), new(0,0,255), new(0,0,0) };
            buffer.Current = new Core.Imaging.ArrayImageSource(320, 256,
                Enumerable.Range(0, 320 * 256).Select(i => bars[i % 320 / 40]).ToArray());
            buffer.RaiseUpdated();
            RealWindowTestSupport.PumpDispatcher();
            Assert.NotNull(vm.RxImage.Image);
            session.SyncSource = ScanlineStudio.Abstractions.Sstv.SstvSyncSource.Locked;
            vm.RxImage.PollTelemetry();
            RealWindowTestSupport.PumpDispatcher();
            Assert.Equal(locale.GetString("Panes.RxImage.CardHeader"), vm.RxImage.FrameHeading);
            Assert.Equal(locale.GetString("Input.Present"), hint.Text);
            var toggle = main.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "ToggleRx");
            Click(toggle, main);
            // Stop can leave the decoder locked until the next stream.
            session.ActiveCaptureDevice = null;
            session.RawInputPeakLevel = 0;
            session.SignalPeakLevel = 0;
            vm.RxImage.PollTelemetry();
            RealWindowTestSupport.PumpDispatcher();
            Assert.Equal(locale.GetString("Input.Off"), hint.Text);
            Assert.Equal(locale.GetString("Input.Last"), vm.RxImage.FrameHeading);
            var empty = OpenSettings();
            var instructions = empty.GetVisualDescendants().OfType<TextBlock>().Single(b => b.Name == "InputInstructions");
            Assert.Equal(locale.GetString("Input.None"), instructions.Text);
            empty.Close();
            RealWindowTestSupport.PumpDispatcher();
            devices.InputDevices = [new("mic", "Built-in microphone", 1, 0, [48000], true),
                new("usb", "USB Audio CODEC · Receiver interface", 1, 0, [48000])];
            session.SyncSource = ScanlineStudio.Abstractions.Sstv.SstvSyncSource.Idle;
            session.ActiveCaptureDevice = devices.InputDevices[0];
            Click(toggle, main);
            for (var i = 0; i < 4; ++i) vm.RxImage.PollTelemetry();
            RealWindowTestSupport.PumpDispatcher();
            Assert.Equal(locale.GetString("Input.Silent"), hint.Text);
            var options = OpenSettings();
            var settings = Assert.IsType<OptionsWindowViewModel>(options.DataContext);
            Assert.Equal(OptionsWindowViewModel.AudioTabIndex, settings.SelectedTabIndex);
            Assert.Contains(locale.GetString("Input.Default"), settings.InputInstructions, StringComparison.Ordinal);
            var picker = options.GetVisualDescendants().OfType<ComboBox>().Single(b => b.Name == "TourCapture");
            picker.SelectedIndex = 1;
            var apply = options.GetVisualDescendants().OfType<Button>().Single(b => b.Command == settings.ApplyCommand);
            RealWindowTestSupport.PumpDispatcher();
            CheckVisible(apply, options);
            Assert.Equal("Built-in microphone", vm.RxImage.Input.DeviceName);
            // The USB input vanished and the backend fell back to the microphone.
            Click(apply, options);
            RealWindowTestSupport.PumpDispatcher();
            var warning = Assert.Single(options.OwnedWindows.OfType<SampleRateChangeDeferredDialogView>());
            Assert.Equal(locale.GetString("Input.Fallback"),
                Assert.IsType<SampleRateChangeDeferredDialogViewModel>(warning.DataContext).Message);
            Click(warning.GetVisualDescendants().OfType<Button>().Single(b => b.IsDefault), warning);
            if (settings.ApplyCommand.ExecutionTask is { } firstApply) await firstApply;
            RealWindowTestSupport.PumpDispatcher();
            Assert.True(options.IsVisible);
            session.ActiveCaptureDevice = devices.InputDevices[1];
            Click(apply, options);
            if (settings.ApplyCommand.ExecutionTask is { } task) await task;
            Assert.Equal("usb", session.LastRequestedCaptureDevice?.DeviceId);
            Assert.Equal(locale.GetString("Input.Verify"), settings.InputInstructions);
            session.RawInputPeakLevel = 0.42;
            vm.RxImage.PollTelemetry();
            RealWindowTestSupport.PumpDispatcher();
            var peak = options.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Name == "RawPeak");
            Assert.Equal(locale.GetString("Input.Peak", "42"), peak.Text);
            Assert.InRange(peak.TranslatePoint(default, options)!.Value.Y + peak.Bounds.Height, 1, apply.TranslatePoint(default, options)!.Value.Y);
            Assert.Equal(locale.GetString("Input.Filtered"), hint.Text);
            options.Close();
            session.SignalPeakLevel = 0.33;
            vm.RxImage.PollTelemetry();
            RealWindowTestSupport.PumpDispatcher();
            Assert.Equal(locale.GetString("Input.Present"), hint.Text);
            CheckVisible(button, main);
            Assert.Empty(session.TransmitCalls);
        }
        finally
        {
            if (main?.IsVisible == true) main.Close();
            Dispatcher.UIThread.RunJobs();
            App.ApplyFontScale(AppFontScale.Normal);
            App.Services = original;
        }
    }

    [AvaloniaTheory]
    [MemberData(nameof(LanguageScales))]
    public async Task KeyboardReachesWrappedForwardingAndApply(string language, AppFontScale scale)
    {
        var original = App.Services;
        var locale = new JsonLocalizationService(Path.Combine(Path.GetDirectoryName(RealWindowTestSupport.FontPath)!, "..", "locale"),
            NullLogger<JsonLocalizationService>.Instance);
        await locale.SetCultureAsync(CultureInfo.GetCultureInfo(language));
        using var services = new ServiceCollection().AddSingleton<ILocalizationService>(locale).BuildServiceProvider();
        App.Services = services;
        OptionsWindowView? window = null;
        try
        {
            App.ApplyFontScale(scale);
            using var store = new FakeSettingsStore();
            using var vm = new OptionsWindowViewModel(TestOptionsSettings.Create(store),
                locale, new FakeAudioDeviceEnumerator(), new FakeLogbookSessionService(), store,
                new FakeRadioSessionService(), new FakeHamlibDiscoveryService(), new FakeFilePickerService(),
                new FakeSstvSessionService(), new FakeSerialPortEnumerator(), new FakeReceiveHistoryStore(),
                new FakeAppLocationsService(), new FakeApplicationRestarter(), new FakeAppearanceSettingsService(),
                NullLogger<OptionsWindowViewModel>.Instance);
            window = new OptionsWindowView { DataContext = vm, Width = 660, Height = 420 };
            window.Show();
            RealWindowTestSupport.PumpDispatcher();
            void Press(Key key, PhysicalKey physical)
            {
                window.KeyPress(key, RawInputModifiers.None, physical, null);
                window.KeyRelease(key, RawInputModifiers.None, physical, null);
                RealWindowTestSupport.PumpDispatcher();
            }

            var tabs = window.GetVisualDescendants().OfType<TabItem>().ToArray();
            var forwarding = tabs.Single(t => Equals(t.Header, locale.GetString("Options.Forwarding.Tab")));
            // Some translations fit on a single row even at minimum width. Exercise the
            // same route in every locale and require the wrapped layout in these fixtures.
            if (language is "en" or "de")
                Assert.True(forwarding.TranslatePoint(default, window)!.Value.Y > tabs[0].TranslatePoint(default, window)!.Value.Y);
            Press(Key.Tab, PhysicalKey.Tab);
            Assert.True(tabs[0].IsFocused);
            for (var i = 1; i < tabs.Length; ++i) Press(Key.Right, PhysicalKey.ArrowRight);
            Assert.True(forwarding.IsFocused, $"Selected {vm.SelectedTabIndex}, focused {window.FocusManager?.GetFocusedElement()}");
            Assert.True(forwarding.IsSelected);
            var apply = window.GetVisualDescendants().OfType<Button>().Single(b => b.Command == vm.ApplyCommand);
            for (var i = 0; i < 24 && !apply.IsFocused; ++i) Press(Key.Tab, PhysicalKey.Tab);
            Assert.True(apply.IsFocused);
            CheckVisible(apply, window);
        }
        finally
        {
            if (window?.IsVisible == true) window.Close();
            Dispatcher.UIThread.RunJobs();
            App.ApplyFontScale(AppFontScale.Normal);
            App.Services = original;
        }
    }

    [AvaloniaTheory]
    [MemberData(nameof(LanguageScales))]
    public async Task TourOptionsRunSelectedTab(string language, AppFontScale scale)
    {
        var original = App.Services;
        var locale = new JsonLocalizationService(Path.Combine(Path.GetDirectoryName(RealWindowTestSupport.FontPath)!, "..", "locale"),
            NullLogger<JsonLocalizationService>.Instance);
        await locale.SetCultureAsync(CultureInfo.GetCultureInfo(language));
        using var services = new ServiceCollection().AddSingleton<ILocalizationService>(locale).BuildServiceProvider();
        App.Services = services;
        OptionsWindowView? window = null;
        try
        {
            App.ApplyFontScale(scale);
            using var store = new FakeSettingsStore();
            using var vm = new OptionsWindowViewModel(TestOptionsSettings.Create(store),
                locale, new FakeAudioDeviceEnumerator(), new FakeLogbookSessionService(), store,
                new FakeRadioSessionService(), new FakeHamlibDiscoveryService(), new FakeFilePickerService(),
                new FakeSstvSessionService(), new FakeSerialPortEnumerator(), new FakeReceiveHistoryStore(),
                new FakeAppLocationsService(), new FakeApplicationRestarter(), new FakeAppearanceSettingsService(),
                NullLogger<OptionsWindowViewModel>.Instance);
            window = new OptionsWindowView { DataContext = vm, Width = 660 };
            window.Show();
            RealWindowTestSupport.PumpDispatcher();
            vm.Callsign = "N0CALL";
            var picker = window.GetVisualDescendants().OfType<ComboBox>().Single(b => b.Name == "TourTab");
            Assert.Equal(19, picker.ItemCount);
            var reminder = window.GetVisualDescendants().OfType<CheckBox>().Single(b => Equals(b.Content, locale.GetString("Tours.NextVisit")));
            picker.SelectedIndex = MainViewModel.GuidedQsoTabIndex;
            RealWindowTestSupport.PumpDispatcher();
            Assert.True(reminder.IsChecked);
            picker.SelectedIndex = MainViewModel.LogbookTabIndex;
            RealWindowTestSupport.PumpDispatcher();
            Assert.False(reminder.IsChecked);
            var run = window.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.CommandParameter, "Tour"));
            CheckVisible(run, window);
            CheckVisible(reminder, window);
            reminder.BringIntoView();
            RealWindowTestSupport.PumpDispatcher();
            Click(reminder, window);
            Assert.True(vm.ShowTourNextVisit);
            run.BringIntoView();
            RealWindowTestSupport.PumpDispatcher();
            Click(run, window);
            if (vm.SaveCommand.ExecutionTask is { } save) await save;
            Assert.Null(vm.SaveErrorMessage);
            Assert.Equal(MainViewModel.LogbookTabIndex, vm.LaunchTourOnClose);
        }
        finally
        {
            if (window?.IsVisible == true) window.Close();
            Dispatcher.UIThread.RunJobs();
            App.ApplyFontScale(AppFontScale.Normal);
            App.Services = original;
        }
    }

    [AvaloniaTheory]
    [MemberData(nameof(LanguageScales))]
    public async Task BuiltVersionNoticeFitsOnSmallDesktop(string language, AppFontScale scale)
    {
        var original = App.Services;
        var locale = new JsonLocalizationService(Path.Combine(Path.GetDirectoryName(RealWindowTestSupport.FontPath)!, "..", "locale"),
            NullLogger<JsonLocalizationService>.Instance);
        await locale.SetCultureAsync(CultureInfo.GetCultureInfo(language));
        using var services = new ServiceCollection().AddSingleton<ILocalizationService>(locale).BuildServiceProvider();
        using var store = new FakeSettingsStore();
        var stamp = typeof(VersionNoticeDialogView).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!;
        var notice = new VersionNoticeService(store, NullLogger<VersionNoticeService>.Instance, stamp.InformationalVersion);
        var vm = new VersionNoticeDialogViewModel(locale, notice.CurrentVersion, notice.IsPrerelease);
        Assert.NotEmpty(vm.ReleaseItems);
        App.Services = services;
        VersionNoticeDialogView? window = null;
        try
        {
            App.ApplyFontScale(scale);
            window = new VersionNoticeDialogView { DataContext = vm };
            window.Show();
            Dispatcher.UIThread.RunJobs();
            Assert.InRange(window.ClientSize.Height, 1, 680);
            var labels = window.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).ToArray();
            foreach (var item in vm.ReleaseItems)
            {
                var label = Assert.Single(labels, t => t.Text == item);
                Assert.True(label.TextLayout.Width <= label.Bounds.Width + 1, item);
                Assert.True(label.TextLayout.Height <= label.Bounds.Height + 1, item);
            }
            CheckVisible(window.GetVisualDescendants().OfType<Button>().Single(b => b.Command == vm.CloseCommand), window);
        }
        finally
        {
            if (window?.IsVisible == true) window.Close();
            Dispatcher.UIThread.RunJobs();
            App.ApplyFontScale(AppFontScale.Normal);
            App.Services = original;
        }
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ReceiveTourWaitsForWelcomeAndRemembersDismissal(bool showWelcome)
    {
        var original = App.Services;
        var locale = new JsonLocalizationService(Path.Combine(Path.GetDirectoryName(RealWindowTestSupport.FontPath)!, "..", "locale"),
            NullLogger<JsonLocalizationService>.Instance);
        using var services = new ServiceCollection().AddSingleton<ILocalizationService>(locale).BuildServiceProvider();
        App.Services = services;
        using var store = new FakeSettingsStore();
        var notice = new FakeVersionNoticeService { ShouldShow = showWelcome };
        MainWindow? window = null;
        try
        {
            for (var visit = 0; visit < 2; visit++)
            {
                var session = new FakeSstvSessionService { AvailableModes = [RealWindowTestSupport.TestMode] };
                var vm = CreateMain(session, locale, services, new FakeTemplateStore(), store: store, notice: notice);
                window = new MainWindow { Width = 1280, Height = 720, DataContext = vm };
                window.Show();
                RealWindowTestSupport.PumpDispatcher();
                if (showWelcome)
                {
                    Assert.False(vm.Tour.Active);
                    var welcome = Assert.Single(window.OwnedWindows.OfType<VersionNoticeDialogView>());
                    Assert.IsType<VersionNoticeDialogViewModel>(welcome.DataContext).CloseCommand.Execute(null);
                    await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
                    RealWindowTestSupport.PumpDispatcher();
                }
                if (visit == 0)
                {
                    Assert.Equal("RxListening", vm.Tour.Target);
                    CheckPopup(window, vm.Tour, 1);
                    if (showWelcome) await vm.Tour.EndCommand.ExecuteAsync(null);
                    else vm.SelectedTabIndex = MainViewModel.GalleryTabIndex;
                }
                else
                {
                    Assert.False(vm.Tour.Active);
                    vm.Tour.ShowCommand.Execute(null);
                    Assert.Equal("RxListening", vm.Tour.Target);
                }
                Assert.Empty(session.TransmitCalls);
                window.Close();
                Dispatcher.UIThread.RunJobs();
            }
        }
        finally
        {
            if (window?.IsVisible == true) window.Close();
            Dispatcher.UIThread.RunJobs();
            App.Services = original;
        }
    }

    [AvaloniaTheory]
    [MemberData(nameof(LanguageScales))]
    public async Task TabTourPointsToRealControls(string language, AppFontScale scale)
    {
        var original = App.Services;
        var locale = new JsonLocalizationService(Path.Combine(Path.GetDirectoryName(RealWindowTestSupport.FontPath)!, "..", "locale"),
            NullLogger<JsonLocalizationService>.Instance);
        await locale.SetCultureAsync(CultureInfo.GetCultureInfo(language));
        using var services = new ServiceCollection().AddSingleton<ILocalizationService>(locale).BuildServiceProvider();
        App.Services = services;
        MainWindow? window = null;
        try
        {
            App.ApplyFontScale(scale);
            var session = new FakeSstvSessionService { AvailableModes = [RealWindowTestSupport.TestMode] };
            var vm = CreateMain(session, locale, services, new FakeTemplateStore(), realImages: true);
            window = new MainWindow { Width = 1280, Height = 640, DataContext = vm };
            window.Show();
            Dispatcher.UIThread.RunJobs();
            var overlay = window.GetVisualDescendants().OfType<ScanlineStudio.UI.Controls.TourOverlay>().Single();
            foreach (var tab in new[] { 0, 1, 2, 4 })
            {
                vm.SelectedTabIndex = tab;
                RealWindowTestSupport.PumpDispatcher();
                if (tab == 0) Assert.Equal("RxListening", vm.Tour.Target);
                else
                {
                    Assert.False(vm.Tour.Active);
                    vm.Tour.ShowCommand.Execute(null);
                }
                // Let the first window layout and scroll animation settle before hit testing.
                if (tab == 0) await Task.Delay(350);
                RealWindowTestSupport.PumpDispatcher();
                for (var i = 0; i < 4; i++)
                {
                    Assert.True(vm.Tour.Active);
                    Assert.Contains($"{i+1} / 4", vm.Tour.Heading, StringComparison.Ordinal);
                    CheckPopup(window, vm.Tour, tab == 4 && i == 2 ? 2 : 1);
                    var next = overlay.GetVisualDescendants().OfType<Button>().Single(b => b.Command == vm.Tour.NextCommand);
                    CheckVisible(next, window);
                    var last = vm.Tour.Target;
                    Click(next, window);
                    RealWindowTestSupport.PumpDispatcher();
                    Assert.NotEqual(last, vm.Tour.Target);
                }
                Assert.False(vm.Tour.Active);
            }
            Assert.Empty(session.TransmitCalls);
        }
        finally
        {
            if (window?.IsVisible == true) window.Close();
            Dispatcher.UIThread.RunJobs();
            App.ApplyFontScale(AppFontScale.Normal);
            App.Services = original;
        }
    }

    [AvaloniaTheory]
    [MemberData(nameof(LanguageScales))]
    public async Task GuidedQsoTabRehearsesAReplyInTheMainWindow(string language, AppFontScale scale)
    {
        var original = App.Services;
        var locale = new JsonLocalizationService(Path.Combine(Path.GetDirectoryName(RealWindowTestSupport.FontPath)!, "..", "locale"),
            NullLogger<JsonLocalizationService>.Instance);
        await locale.SetCultureAsync(CultureInfo.GetCultureInfo(language));
        using var services = new ServiceCollection().AddSingleton<ILocalizationService>(locale).BuildServiceProvider();
        App.Services = services;
        MainWindow? window = null;
        try
        {
            App.ApplyFontScale(scale);
            var session = new FakeSstvSessionService { AvailableModes = [RealWindowTestSupport.TestMode] };
            var arrivals = new FakeReceiveHistoryStore();
            var urls = new FakeUrlLauncher();
            var vm = CreateMain(session, locale, services, new FakeTemplateStore(), realImages: true, arrivals, urls);
            window = new MainWindow { Width = 1280, Height = 720, DataContext = vm };
            window.Show();
            Dispatcher.UIThread.RunJobs();
            vm.SelectedTabIndex = MainViewModel.GuidedQsoTabIndex;
            Dispatcher.UIThread.RunJobs();
            var help = window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "GuidedQsoHelp");
            CheckVisible(help, window);
            Assert.Equal(locale.GetString("MainWindow.Menu.Help.UserGuide"), help.Content);
            var pane = vm.TxControls.GuidedQso;
            Button Find(object command) => window.GetVisualDescendants().OfType<Button>().Single(b => b.Command == command);
            Assert.True(vm.Tour.First);
            var next = Find(vm.Tour.NextCommand);
            var roleButtons = window.GetVisualDescendants().OfType<Button>().Where(b => b.Command == pane.RehearseCommand).ToArray();
            Assert.Equal(2, roleButtons.Length);
            for (var step = 1; step <= 5; step++)
            {
                Assert.Contains($"{step} / 5", vm.Tour.Heading, StringComparison.Ordinal);
                CheckVisible(next, window);
                foreach (var target in roleButtons)
                {
                    Assert.False(target.IsEffectivelyEnabled);
                    CheckVisible(target, window);
                }
                CheckPopup(window, vm.Tour, step == 1 ? 2 : 1);
                Click(next, window);
            }
            Assert.False(pane.Touring);
            Assert.Empty(session.TransmitCalls);
            CheckVisible(Find(vm.Tour.ShowCommand), window);
            void Enter()
            {
                window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
                window.KeyRelease(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
                Dispatcher.UIThread.RunJobs();
            }
            Assert.True(Find(vm.Tour.ShowCommand).IsFocused);
            Enter();
            Assert.True(next.IsFocused);
            Enter();
            Assert.Equal("SetTemplates", vm.Tour.Target);
            Assert.True(Find(vm.Tour.PreviousCommand).Focus());
            Enter();
            Assert.True(vm.Tour.First);
            Assert.True(next.IsFocused);
            Assert.True(Find(vm.Tour.EndCommand).Focus());
            Enter();
            Assert.False(pane.Touring);
            Assert.True(Find(vm.Tour.ShowCommand).IsFocused);
            Click(help, window);
            var topic = new Uri(Assert.Single(urls.OpenedUrls));
            Assert.True(topic.IsFile);
            Assert.Equal("#guided-qso", topic.Fragment);
            Assert.Equal("index.html", Path.GetFileName(topic.LocalPath));
            var hints = window.GetVisualDescendants().OfType<ScanlineStudio.UI.Controls.InlineHelp>()
                .Where(h => h.IsEffectivelyVisible).ToArray();
            Assert.Equal(4, hints.Length);
            var hint = hints.Single(h => h.Topic == locale.GetString("GuidedQso.AutoOptions"));
            var hintButton = Assert.IsType<Button>(hint.Content);
            Assert.True(hintButton.Focus());
            Enter();
            var flyout = Assert.IsType<Flyout>(hintButton.Flyout);
            Assert.True(flyout.IsOpen);
            var body = Assert.IsType<StackPanel>(flyout.Content);
            Assert.Equal(hint.Explanation, Assert.IsType<TextBlock>(body.Children[1]).Text);
            flyout.Hide();
            Dispatcher.UIThread.RunJobs();
            CheckVisible(Find(pane.SetupCommand), window);
            foreach (var button in window.GetVisualDescendants().OfType<Button>().Where(b => b.Command == pane.StartLiveCommand))
            {
                CheckVisible(button, window);
                Assert.True(Find(pane.SetupCommand).TranslatePoint(default, window)!.Value.Y <
                    button.TranslatePoint(default, window)!.Value.Y);
            }
            CheckVisible(Find(pane.PreviewAutoCommand), window);
            Click(Find(pane.PreviewAutoCommand), window);
            Assert.True(pane.PreviewAutomatic);
            Assert.Contains("595", pane.AutoNotice, StringComparison.Ordinal);
            CheckVisible(Find(pane.DisarmCommand), window);
            CheckVisible(Find(pane.RefreshAutoCommand), window);
            Assert.Contains("595", pane.DefaultPath);
            foreach (var button in window.GetVisualDescendants().OfType<Button>().Where(b => b.Command == pane.StartLiveCommand))
            {
                CheckVisible(button, window);
                Assert.False(button.IsEffectivelyEnabled);
            }
            Click(Find(pane.DisarmCommand), window);
            Assert.False(pane.PreviewAutomatic);
            Assert.Empty(session.TransmitCalls);
            CheckVisible(Find(pane.SetupCommand), window);
            Click(Find(pane.SetupCommand), window);
            Assert.True(pane.InSetup);
            Assert.Contains(locale.GetString("GuidedQso.Answer"), pane.ReportSlot);
            Assert.StartsWith("4", pane.CloseSlot);
            CheckVisible(Find(pane.CancelSetupCommand), window);
            var backgrounds = window.GetVisualDescendants().OfType<Button>().Where(b => b.Command == pane.PickBackgroundCommand).ToArray();
            Assert.Equal(5, backgrounds.Length);
            foreach (var button in backgrounds) CheckVisible(button, window);
            var prefill = window.GetVisualDescendants().OfType<CheckBox>().Single(b => b.Name == "PrefillReport");
            CheckVisible(prefill, window);
            Click(prefill, window);
            Assert.True(pane.PrefillReport);
            var preview = window.GetVisualDescendants().OfType<Button>().Single(b =>
                b.Command == pane.PreviewLayoutCommand && b.CommandParameter as string == "ConfirmAndReport");
            CheckVisible(preview, window);
            Click(preview, window);
            Assert.NotNull(pane.Sample);
            CheckVisible(Find(pane.SaveSetupCommand), window);
            Click(Find(pane.SaveSetupCommand), window);
            Assert.True(pane.Idle);
            var start = window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "PracticeResponder");
            CheckVisible(start, window);
            Click(start, window);
            Assert.Equal(QsoTurn.Report, pane.Turn);
            Assert.NotNull(pane.Incoming);
            Assert.NotNull(pane.Outgoing);
            Assert.Null(pane.Problem);
            CheckVisible(Find(pane.AdvanceCommand), window);
            Click(Find(pane.AdvanceCommand), window);
            Assert.Equal(QsoTurn.ConfirmAndReport, pane.Turn);
            Assert.Contains(locale.GetString("GuidedQso.SimulateReceive"), pane.Title);
            Assert.Empty(session.TransmitCalls);

            Click(Find(pane.ResetCommand), window);
            var live = window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "LiveResponder");
            CheckVisible(live, window);
            Click(live, window);
            Assert.True(pane.Listening);
            void Receive(long sequence)
            {
                session.IsLiveReceptionStart = true;
                session.CurrentReceptionSequence = sequence;
                session.RaiseModeDetected(RealWindowTestSupport.TestMode);
                session.RaiseStationIdDecoded(new("DL2XYZ", ReceptionSequence: sequence));
                arrivals.RaiseRecorded(new ReceiveHistoryEntry($"rx-{sequence}", DateTimeOffset.UtcNow,
                    RealWindowTestSupport.TestMode.Id, "contact.png", null, ReceiveDecodeState.Completed) { ReceptionId = sequence });
                Dispatcher.UIThread.RunJobs();
                pane.SelectedPicture = Assert.Single(pane.Inbox.Pictures);
                Dispatcher.UIThread.RunJobs();
                Click(Find(pane.LoadPictureCommand), window);
                Assert.True(pane.Reading);
            }
            Receive(1);
            Assert.Contains("DL2XYZ", pane.AcceptLabel);
            Assert.False(Find(pane.LoadPictureCommand).IsEffectivelyEnabled);
            CheckVisible(Find(pane.AcceptPictureCommand), window);
            CheckVisible(Find(pane.IgnorePictureCommand), window);
            Assert.Equal(locale.GetString("GuidedQso.EndQso"), Find(pane.ResetCommand).Content);
            Click(Find(pane.AcceptPictureCommand), window);
            Assert.True(pane.MatchesDefault);
            CheckVisible(Find(pane.ChangePictureCommand), window);
            pane.Report = "574";
            Dispatcher.UIThread.RunJobs();
            var send = Find(pane.SendCommand);
            CheckVisible(send, window);
            Assert.False(send.IsEffectivelyEnabled);
            Click(Find(pane.ReviewCommand), window);
            Assert.Empty(session.TransmitCalls);
            Assert.True(send.IsEffectivelyEnabled);
            Click(send, window);
            Assert.Single(session.TransmitCalls);
            session.CurrentReceptionSequence = 2;
            session.RaiseModeDetected(RealWindowTestSupport.TestMode);
            arrivals.RaiseRecorded(new ReceiveHistoryEntry("rx-2", DateTimeOffset.UtcNow,
                RealWindowTestSupport.TestMode.Id, "contact.png", null, ReceiveDecodeState.Completed) { ReceptionId = 2 });
            Dispatcher.UIThread.RunJobs();
            Assert.True(pane.ManualPicture);
            CheckVisible(Find(pane.IgnorePictureCommand), window);
            Assert.Equal(locale.GetString("GuidedQso.ManualPicture"), pane.PicturePrompt);
            Assert.Empty(pane.SenderCall);
            Click(Find(pane.IgnorePictureCommand), window);
            Assert.True(pane.Listening);
            Assert.Single(session.TransmitCalls);
            session.CurrentReceptionSequence = 3;
            session.RaiseModeDetected(RealWindowTestSupport.TestMode);
            session.RaiseStationIdDecoded(new("DL2XYZ", ReceptionSequence: 3));
            arrivals.RaiseRecorded(new ReceiveHistoryEntry("rx-3", DateTimeOffset.UtcNow,
                RealWindowTestSupport.TestMode.Id, "contact.png", null, ReceiveDecodeState.Completed) { ReceptionId = 3 });
            Dispatcher.UIThread.RunJobs();
            Assert.True(pane.Reading);
            Assert.False(pane.ManualPicture);
            Assert.Equal("DL2XYZ", pane.SenderCall);
            CheckVisible(Find(pane.AcceptPictureCommand), window);
            pane.TheirReport = "585";
            pane.ConfirmedR = true;
            pane.Echo = "595";
            Dispatcher.UIThread.RunJobs();
            var echoHint = window.GetVisualDescendants().OfType<TextBlock>().Single(t => t.IsEffectivelyVisible &&
                t.Text == locale.GetString("GuidedQso.EchoMismatch", "574", "595"));
            Assert.True(echoHint.TranslatePoint(new Point(echoHint.Bounds.Width, echoHint.Bounds.Height), window) is { X: <= 1280, Y: <= 720 });
            CheckVisible(Find(pane.AcceptPictureCommand), window);
            pane.Echo = "574";
            Dispatcher.UIThread.RunJobs();
            Click(Find(pane.AcceptPictureCommand), window);
            Assert.Equal(QsoTurn.ConfirmAndClose, pane.Turn);
            Assert.Contains("R 585", pane.OutgoingText);
            Assert.Single(session.TransmitCalls);

            session.RaisePttFailure();
            Dispatcher.UIThread.RunJobs();
            var retry = Find(pane.RetryPttReleaseCommand);
            CheckVisible(retry, window);
            Assert.Equal(locale.GetString("GuidedQso.RetryOff"), retry.Content);
            Click(retry, window);
            Dispatcher.UIThread.RunJobs();
            Assert.True(pane.RecoveryFailed);
            CheckVisible(retry, window);
            session.CanRecoverPtt = true;
            Click(retry, window);
            Dispatcher.UIThread.RunJobs();
            Assert.False(pane.ReleaseUnconfirmed);
            Assert.Single(session.TransmitCalls);

        }
        finally
        {
            if (window?.IsVisible == true) window.Close();
            Dispatcher.UIThread.RunJobs();
            App.ApplyFontScale(AppFontScale.Normal);
            App.Services = original;
        }
    }

    [AvaloniaTheory]
    [MemberData(nameof(LanguageScales))]
    public async Task ExtraTourPopupsAreReadOnly(string language, AppFontScale scale)
    {
        var original = App.Services;
        var locale = new JsonLocalizationService(Path.Combine(Path.GetDirectoryName(RealWindowTestSupport.FontPath)!, "..", "locale"),
            NullLogger<JsonLocalizationService>.Instance);
        await locale.SetCultureAsync(CultureInfo.GetCultureInfo(language));
        using var services = new ServiceCollection().AddSingleton<ILocalizationService>(locale).BuildServiceProvider();
        App.Services = services;
        MainWindow? main = null;
        OptionsWindowView? options = null;
        ToneGeneratorWindowView? tone = null;
        try
        {
            App.ApplyFontScale(scale);
            using var store = new FakeSettingsStore();
            var session = new FakeSstvSessionService { AvailableModes = [RealWindowTestSupport.TestMode] };
            var radio = new FakeRadioSessionService();
            using var vm = new OptionsWindowViewModel(TestOptionsSettings.Create(store),
                locale, new FakeAudioDeviceEnumerator(), new FakeLogbookSessionService(), store,
                radio, new FakeHamlibDiscoveryService(), new FakeFilePickerService(), session,
                new FakeSerialPortEnumerator(), new FakeReceiveHistoryStore(),
                new FakeAppLocationsService(), new FakeApplicationRestarter(), new FakeAppearanceSettingsService(),
                NullLogger<OptionsWindowViewModel>.Instance);
            options = new OptionsWindowView { DataContext = vm, Width = 660, Height = 420 };
            options.Show();
            foreach (var tab in new[] { OptionsWindowViewModel.AudioTabIndex, OptionsWindowViewModel.RadioTabIndex })
            {
                vm.SelectedTabIndex = tab;
                RealWindowTestSupport.PumpDispatcher();
                Assert.False(vm.Tour.Active);
                var play = options.GetVisualDescendants().OfType<Button>().Single(b => b.Command == vm.Tour.ShowCommand && b.IsEffectivelyVisible);
                play.BringIntoView();
                RealWindowTestSupport.PumpDispatcher();
                Click(play, options);
                Walk(options, vm.Tour, 4);
            }
            options.Close();
            var owner = CreateMain(session, locale, services, new FakeTemplateStore(), realImages: true);
            tone = new ToneGeneratorWindowView { DataContext = owner.RadioStatus };
            tone.AttachTour(owner.CalibrationTour, () => false);
            tone.Show();
            RealWindowTestSupport.PumpDispatcher();
            Click(tone.GetVisualDescendants().OfType<Button>().Single(b => b.Command == owner.CalibrationTour.ShowCommand), tone);
            Walk(tone, owner.CalibrationTour, 4);
            tone.Close();
            main = new MainWindow { Width = 1280, Height = 640, DataContext = owner };
            main.Show();
            RealWindowTestSupport.PumpDispatcher();
            var editor = Assert.IsType<TxImageEditorPaneViewModel>(owner.ActiveEditor);
            var originalElements = editor.OverlayElements.ToArray();
            owner.Tour.ShowEditorCommand.Execute(null);
            Assert.Equal(MainViewModel.TransmitTabIndex, owner.SelectedTabIndex);
            Walk(main, owner.Tour, 5);
            Assert.Same(editor, owner.ActiveEditor);
            Assert.Equal(originalElements, editor.OverlayElements);
            Assert.Empty(session.TuneCalls);
            Assert.Empty(session.TransmitCalls);
            Assert.Empty(radio.TestPttCalls);
        }
        finally
        {
            if (tone?.IsVisible == true) tone.Close();
            if (options?.IsVisible == true) options.Close();
            if (main?.IsVisible == true) main.Close();
            Dispatcher.UIThread.RunJobs();
            App.ApplyFontScale(AppFontScale.Normal);
            App.Services = original;
        }

    }

    [AvaloniaTheory]
    [MemberData(nameof(LanguageScales))]
    public async Task SetupToursAndWizard(string language, AppFontScale scale)
    {
        var original = App.Services;
        var locale = new JsonLocalizationService(Path.Combine(Path.GetDirectoryName(RealWindowTestSupport.FontPath)!, "..", "locale"),
            NullLogger<JsonLocalizationService>.Instance);
        await locale.SetCultureAsync(CultureInfo.GetCultureInfo(language));
        using var services = new ServiceCollection().AddSingleton<ILocalizationService>(locale).BuildServiceProvider();
        App.Services = services;
        using var store = new FakeSettingsStore();
        var session = new FakeSstvSessionService { AvailableModes = [RealWindowTestSupport.TestMode] };
        var radio = new FakeRadioSessionService();
        var windows = new List<Window>();
        try
        {
            App.ApplyFontScale(scale);
            using var vm = new OptionsWindowViewModel(TestOptionsSettings.Create(store),
                locale, new FakeAudioDeviceEnumerator(), new FakeLogbookSessionService(), store,
                radio, new FakeHamlibDiscoveryService(), new FakeFilePickerService(), session,
                new FakeSerialPortEnumerator(), new FakeReceiveHistoryStore(),
                new FakeAppLocationsService(), new FakeApplicationRestarter(), new FakeAppearanceSettingsService(),
                NullLogger<OptionsWindowViewModel>.Instance);
            var options = new OptionsWindowView { DataContext = vm, Width = 660, Height = 420 };
            windows.Add(options);
            options.Show();
            RealWindowTestSupport.PumpDispatcher();
            Button Find(object command) => options.GetVisualDescendants().OfType<Button>().Single(b => b.Command == command);
            vm.FontScale = scale;
            var start = Find(vm.StartWizardCommand);
            start.BringIntoView();
            RealWindowTestSupport.PumpDispatcher();
            Click(start, options);
            Assert.True(vm.WizardActive);
            foreach (var page in new[] { 2, 4, 3, 6 })
            {
                RealWindowTestSupport.PumpDispatcher();
                Assert.Equal(page, vm.SelectedTabIndex);
                Assert.NotEmpty(vm.WizardHint);
                CheckVisible(Find(vm.ExitWizardCommand), options);
                if (page == 4) vm.Callsign = "PA1ABC";
                if (page < 6) Click(Find(vm.WizardNextCommand), options);
            }
            Click(Find(vm.WizardBackCommand), options);
            Assert.Equal(3, vm.SelectedTabIndex);
            Assert.Equal("PA1ABC", vm.Callsign);
            Click(Find(vm.ExitWizardCommand), options);
            Assert.False(vm.WizardActive);
            foreach (var (id, steps) in new[] { (9,3), (10,5), (11,4), (15,4), (17,3), (18,4) })
            {
                vm.SelectedTabIndex = 0;
                vm.SelectedTourTab = id;
                await vm.SaveCommand.ExecuteAsync("Tour");
                Assert.Null(vm.SaveErrorMessage);
                Walk(options, vm.Tour, steps);
            }
            options.Close();
            var owner = CreateMain(session, locale, services, new FakeTemplateStore(), realImages: true);
            var favourites = new FavouritesEditorWindowView { DataContext = owner.RadioStatus, Width = 560, Height = 360 };
            var macros = new MacrosReferenceWindowView
            {
                DataContext = new MacrosReferenceWindowViewModel(new MacroTextResolver(), store, locale, NullLogger<MacrosReferenceWindowViewModel>.Instance),
                Width = 420, Height = 420,
            };
            foreach (var (dialog, tour, id, steps) in new[] {
                ((Window)favourites, owner.FavouritesTour, GuidedTourViewModel.Favourites, 4),
                (macros, owner.MacrosTour, GuidedTourViewModel.Macros, 3) })
            {
                windows.Add(dialog);
                var play = dialog.FindControl<Button>("ReplayTour")!;
                dialog.FindControl<ScanlineStudio.UI.Controls.TourOverlay>("DialogTour")!.AttachDialog(dialog, play, tour, id, () => false);
                dialog.Show();
                RealWindowTestSupport.PumpDispatcher();
                Click(play, dialog);
                Walk(dialog, tour, steps);
                dialog.Close();
            }
            var main = new MainWindow { Width = 1280, Height = 640, DataContext = owner };
            windows.Add(main);
            main.Show();
            RealWindowTestSupport.PumpDispatcher();
            Assert.True(owner.Tour.OfferSetup);
            await owner.Tour.EndCommand.ExecuteAsync(null);
            var toggle = main.FindControl<Avalonia.Controls.Primitives.ToggleButton>("ShowPlot")!;
            var plot = main.FindControl<StackPanel>("PlotView")!;
            toggle.IsChecked = false;
            RealWindowTestSupport.PumpDispatcher();
            Assert.False(plot.IsEffectivelyVisible);
            owner.Tour.ShowReceiveToolCommand.Execute("Spectrum");
            Walk(main, owner.Tour, 4);
            RealWindowTestSupport.PumpDispatcher();
            Assert.False(toggle.IsChecked);
            Assert.False(plot.IsEffectivelyVisible);
            owner.Tour.ShowReceiveToolCommand.Execute("Spectrum");
            RealWindowTestSupport.PumpDispatcher();
            Assert.True(plot.IsEffectivelyVisible);
            var header = main.GetVisualDescendants().OfType<RadioHeaderView>().Single();
            var power = header.GetVisualDescendants().OfType<Slider>().Single();
            Assert.True(power.Focus());
            main.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            main.KeyRelease(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            RealWindowTestSupport.PumpDispatcher();
            Assert.False(owner.Tour.Active);
            Assert.False(plot.IsEffectivelyVisible);
            owner.Tour.ShowReceiveToolCommand.Execute("Wav");
            Walk(main, owner.Tour, 3);
            Assert.Empty(session.TuneCalls);
            Assert.Empty(session.TransmitCalls);
            Assert.Empty(radio.TestPttCalls);
        }
        finally
        {
            foreach (var window in windows.Where(w => w.IsVisible)) window.Close();
            Dispatcher.UIThread.RunJobs();
            App.ApplyFontScale(AppFontScale.Normal);
            App.Services = original;
        }
    }

    private static void Walk(Window window, GuidedTourViewModel tour, int steps)
    {
        // The popup is positioned from LayoutUpdated after the underlying tab is arranged.
        // Commit both the scroll and overlay before checking the compositor's input surface.
        for (var i = 1; i <= steps; i++)
        {
            RealWindowTestSupport.PumpDispatcher();
            RealWindowTestSupport.PumpDispatcher();
            Assert.True(tour.Active, $"No popup in {window.GetType().Name} at step {i}.");
            Assert.Contains($"{i} / {steps}", tour.Heading, StringComparison.Ordinal);
            CheckPopup(window, tour, 1);
            var target = window.GetVisualDescendants().OfType<Control>()
                .Single(c => c.Name == tour.Target && c.IsEffectivelyVisible);
            foreach (var viewport in target.GetVisualAncestors().OfType<ScrollViewer>())
            {
                var center = target.TranslatePoint(new Point(target.Bounds.Width / 2, target.Bounds.Height / 2), viewport)!.Value;
                Assert.True(new Rect(viewport.Bounds.Size).Contains(center), $"{tour.Target} scrolled out of view at {center}.");
            }
            var overlay = window.GetVisualDescendants().OfType<ScanlineStudio.UI.Controls.TourOverlay>().Single();
            var spot = overlay.TranslatePoint(overlay.Highlights.Single().Center, window)!.Value;
            var hit = window.InputHitTest(spot);
            Assert.True(ReferenceEquals(overlay, hit), $"{tour.Target} at {spot} hit {hit}, {string.Join("/", (hit as Control)?.GetVisualAncestors().OfType<Control>().Take(6).Select(c => c.Name ?? c.GetType().Name) ?? [])}.");
            var next = window.GetVisualDescendants().OfType<Button>().Single(b => b.Command == tour.NextCommand);
            CheckVisible(next, window);
            Click(next, window);
        }
        Assert.False(tour.Active);
    }

    private static void CheckPopup(Window window, GuidedTourViewModel tour, int expected)
    {
        var overlay = window.GetVisualDescendants().OfType<ScanlineStudio.UI.Controls.TourOverlay>().Single();
        Assert.True(overlay.IsEffectivelyVisible);
        Assert.True(overlay.Highlights.Count == expected, $"{tour.Target} has {overlay.Highlights.Count} targets.");
        var card = Assert.IsType<Border>(overlay.Child);
        Assert.True(card.Bounds.Height > 60 && card.Bounds.Width > 200, card.Bounds.ToString());
        Assert.True(new Rect(overlay.Bounds.Size).Contains(card.Bounds));
        foreach (var rect in overlay.Highlights)
        {
            Assert.True(rect.Width > 10 && rect.Height > 10, $"{tour.Target} is clipped at {rect}.");
            Assert.False(rect.Intersects(card.Bounds), $"{tour.Target} at {rect} overlaps popup {card.Bounds}.");
        }
    }

    [AvaloniaTheory]
    [InlineData("en", AppFontScale.Normal)]
    [InlineData("de", AppFontScale.Large)]
    [InlineData("ja", AppFontScale.Normal)]
    [InlineData("fr", AppFontScale.Large)]
    public async Task PinRecallAndDigitalGuidance(string language, AppFontScale scale)
    {
        var original = App.Services;
        var locale = new JsonLocalizationService(Path.Combine(Path.GetDirectoryName(RealWindowTestSupport.FontPath)!, "..", "locale"),
            NullLogger<JsonLocalizationService>.Instance);
        await locale.SetCultureAsync(CultureInfo.GetCultureInfo(language));
        using var services = new ServiceCollection().AddSingleton<ILocalizationService>(locale).BuildServiceProvider();
        App.Services = services;
        App.ApplyFontScale(scale);
        var session = new FakeSstvSessionService { AvailableModes = ScanlineStudio.Core.Sstv.SstvModeRegistry.All };
        var templates = new FakeTemplateStore();
        await new DefaultTemplateSeeder(templates, new FakeSettingsStore(), locale, NullLogger<DefaultTemplateSeeder>.Instance, "missing-backdrops").SeedIfNeededAsync();
        using var store = new FakeSettingsStore();
        var vm = CreateMain(session, locale, services, templates, true, new FakeReceiveHistoryStore(), store: store);
        var window = new MainWindow { Width = 1280, Height = 640, DataContext = vm };
        try
        {
            window.Show();
            RealWindowTestSupport.PumpDispatcher();
            await vm.Tour.EndCommand.ExecuteAsync(null);
            vm.SelectedTabIndex = 1;
            RealWindowTestSupport.PumpDispatcher();
            var rack = vm.ActiveEditor!.ReadyRack;
            var shortcut = window.GetVisualDescendants().OfType<Button>().First(b => b.IsEffectivelyVisible &&
                Equals(b.Content, locale.GetString("Panes.TxImageEditor.PinFromLibraryHint")));
            shortcut.BringIntoView();
            RealWindowTestSupport.PumpDispatcher();
            Click(shortcut, window);
            var search = window.GetVisualDescendants().OfType<TextBox>().Single(b => b.Name == "LibrarySearch" && b.IsEffectivelyVisible);
            Assert.True(search.IsFocused);
            var id = rack.FilteredTemplates[0].Id;
            rack.SelectedLibraryItem = rack.FilteredTemplates[0];
            RealWindowTestSupport.PumpDispatcher();
            var pin = window.GetVisualDescendants().OfType<Button>().Single(b => b.Command == rack.TogglePinCommand && b.IsEffectivelyVisible);
            pin.BringIntoView();
            RealWindowTestSupport.PumpDispatcher();
            void PressOne()
            {
                window.KeyPress(Key.D1, RawInputModifiers.None, PhysicalKey.Digit1, null);
                window.KeyRelease(Key.D1, RawInputModifiers.None, PhysicalKey.Digit1, null);
                RealWindowTestSupport.PumpDispatcher();
            }

            var choices = new List<string>();
            rack.TemplateSelected += choices.Add;
            var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            store.SaveGate = gate.Task;
            Click(pin, window);
            PressOne();
            PressOne();
            Assert.Empty(choices);
            gate.SetResult();
            await rack.TogglePinCommand.ExecutionTask!;
            await rack.RecallSlotCommand.ExecutionTask!;
            RealWindowTestSupport.PumpDispatcher();
            Assert.Equal(id, rack.Slots[0].Template?.Id);
            Assert.Equal("1", window.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Name == "PinRecallKey" && t.IsEffectivelyVisible).Text);
            Assert.Equal(id, Assert.Single(choices));
            Assert.True(rack.Slots[0].IsLoaded);
            choices.Clear();
            Assert.True(search.Focus());
            PressOne();
            Assert.Empty(choices);
            await vm.TxControls.SelectImageCommand.ExecuteAsync(null);
            vm.TxControls.SelectedTarget = vm.TxControls.AvailableTargets[^1];
            foreach (var (index, guide) in new[] { (1, "Normal"), (0, "Robust"), (2, "Fast"), (3, "Custom") })
            {
                vm.TxControls.DrmProfileIndex = index;
                await Task.Delay(750);
                RealWindowTestSupport.PumpDispatcher();
                Assert.Contains(window.GetVisualDescendants().OfType<TextBlock>(), t => t.IsEffectivelyVisible &&
                    t.Text == locale.GetString("Panes.TxControls.Drm.Guide" + guide));
                Assert.False(string.IsNullOrEmpty(vm.TxControls.DrmEstimateText));
            }

            Assert.NotEmpty(session.EstimateDrmCalls);
            Assert.NotEmpty(session.EstimateDrmDurationCalls);
            Assert.Empty(session.TransmitCalls);
        }
        finally
        {
            window.Close();
            App.ApplyFontScale(AppFontScale.Normal);
            App.Services = original;
        }
    }

    [AvaloniaTheory]
    [InlineData("en", AppFontScale.Normal)]
    [InlineData("de", AppFontScale.Large)]
    [InlineData("ja", AppFontScale.Normal)]
    [InlineData("fr", AppFontScale.Large)]
    public async Task SimpleReceiveKeepsPictureAndControls(string language, AppFontScale scale)
    {
        var original = App.Services;
        var locale = new JsonLocalizationService(Path.Combine(Path.GetDirectoryName(RealWindowTestSupport.FontPath)!, "..", "locale"),
            NullLogger<JsonLocalizationService>.Instance);
        await locale.SetCultureAsync(CultureInfo.GetCultureInfo(language));
        using var services = new ServiceCollection().AddSingleton<ILocalizationService>(locale).BuildServiceProvider();
        App.Services = services;
        App.ApplyFontScale(scale);
        var session = new FakeSstvSessionService { AvailableModes = ScanlineStudio.Core.Sstv.SstvModeRegistry.All };
        using var store = new FakeSettingsStore();
        var vm = CreateMain(session, locale, services, new FakeTemplateStore(), true, new FakeReceiveHistoryStore(), store: store);
        var window = new MainWindow { Width = 1280, Height = 640, DataContext = vm };
        try
        {
            window.Show();
            RealWindowTestSupport.PumpDispatcher();
            await vm.Tour.EndCommand.ExecuteAsync(null);
            session.ActiveCaptureDevice = new("usb", "USB Audio CODEC", 1, 0, [48000], true);
            session.RawInputPeakLevel = 0.25;
            session.SignalPeakLevel = 0.12;
            vm.RxImage.PollTelemetry();
            var buffer = (FakeReceivedImageBuffer)session.ReceivedImage;
            Rgb24[] bars = [new(245,245,245), new(245,221,35), new(78,215,201), new(79,170,95),
                new(169,80,152), new(221,90,90), new(75,117,185), new(25,35,46)];
            buffer.Current = new Core.Imaging.ArrayImageSource(320, 256,
                Enumerable.Range(0, 320 * 256).Select(i => bars[i % 320 / 40]).ToArray());
            session.RaiseModeDetected(session.AvailableModes.First(m => m.ImageWidth == 320 && m.ImageHeight == 256));
            buffer.Progress = 0.5;
            buffer.RaiseUpdated();
            await Task.Delay(320);
            vm.RxImage.OverrideCallsign = "DL2XYZ";
            RealWindowTestSupport.PumpDispatcher();
            var picture = window.FindControl<Grid>("PictureViewport")!;
            var plot = window.FindControl<Avalonia.Controls.Primitives.ToggleButton>("ShowPlot")!;
            var toggle = window.FindControl<Button>("ReceiveView")!;
            var export = window.FindControl<Button>("ExportFrame")!;
            var originalHeight = picture.Bounds.Height;
            var image = vm.RxImage.Image;
            Assert.NotNull(image);
            Assert.False(vm.SimpleReceive);
            CheckVisible(export, window);
            Click(export, window);
            Assert.Single(buffer.SavedPaths);
            Click(plot, window);
            Click(toggle, window);
            Assert.True(vm.SimpleReceive);
            Assert.False(plot.IsEffectivelyVisible);
            Assert.True(picture.Bounds.Height > originalHeight + 100);
            Assert.True(session.IsReceiving);
            Assert.Equal("DL2XYZ", vm.RxImage.OverrideCallsign);
            Assert.Same(image, vm.RxImage.Image);
            CheckVisible(window.FindControl<Button>("CheckInput")!, window);
            CheckVisible(window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "ToggleRx"), window);
            CheckVisible(window.FindControl<Button>("PrepareReply")!, window);
            Click(export, window);
            Assert.Equal(2, buffer.SavedPaths.Count);
            Assert.True(toggle.Focus());
            window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
            window.KeyRelease(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
            RealWindowTestSupport.PumpDispatcher();
            Assert.False(vm.SimpleReceive);
            Assert.True(plot.IsEffectivelyVisible);
            Assert.False(plot.IsChecked);
            Click(toggle, window);
            vm.Tour.ShowReceiveToolCommand.Execute("Spectrum");
            RealWindowTestSupport.PumpDispatcher();
            Assert.True(plot.IsEffectivelyVisible);
            await vm.Tour.EndCommand.ExecuteAsync(null);
            RealWindowTestSupport.PumpDispatcher();
            Assert.True(vm.SimpleReceive);
            Assert.Same(image, vm.RxImage.Image);
            Click(window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "ToggleRx"), window);
            Assert.False(session.IsReceiving);
            Assert.Empty(session.TransmitCalls);
            var reopened = CreateMain(new FakeSstvSessionService(), locale, services, new FakeTemplateStore(), store: store);
            Assert.True(reopened.SimpleReceive);
        }
        finally
        {
            window.Close();
            App.ApplyFontScale(AppFontScale.Normal);
            App.Services = original;
        }
    }

    [AvaloniaTheory]
    [InlineData("en", AppFontScale.Normal)]
    [InlineData("de", AppFontScale.Large)]
    [InlineData("fr", AppFontScale.Large)]
    [InlineData("ja", AppFontScale.Normal)]
    public async Task LoggerStandingsFollowLocalReplacements(string language, AppFontScale scale)
    {
        var original = App.Services;
        var locale = new JsonLocalizationService(Path.Combine(Path.GetDirectoryName(RealWindowTestSupport.FontPath)!, "..", "locale"),
            NullLogger<JsonLocalizationService>.Instance);
        await locale.SetCultureAsync(CultureInfo.GetCultureInfo(language));
        var file = Path.Combine(Path.GetTempPath(), $"standings-{Guid.NewGuid():N}.csv");
        var picker = new FakeFilePickerService { ScoreboardPath = file };
        var board = new ScoreboardViewModel(new ScoreboardReader(NullLogger<ScoreboardReader>.Instance), picker, locale,
            NullLogger<ScoreboardViewModel>.Instance);
        using var services = new ServiceCollection().AddSingleton<ILocalizationService>(locale).AddSingleton(board).BuildServiceProvider();
        App.Services = services;
        App.ApplyFontScale(scale);
        var session = new FakeSstvSessionService();
        var vm = CreateMain(session, locale, services, new FakeTemplateStore(), true, new FakeReceiveHistoryStore());
        var window = new MainWindow { Width = 1280, Height = 640, DataContext = vm };
        try
        {
            window.Show();
            RealWindowTestSupport.PumpDispatcher();
            await vm.Tour.EndCommand.ExecuteAsync(null);
            vm.SelectedTabIndex = 4;
            RealWindowTestSupport.PumpDispatcher();
            var launch = window.FindControl<Button>("ShowScoreboard")!;
            CheckVisible(launch, window);
            Click(launch, window);
            var dialog = Assert.Single(window.OwnedWindows.OfType<ScoreboardWindow>());
            RealWindowTestSupport.PumpDispatcher();
            const string initial = "callsign,score,rate\nDL2XYZ,220,18\nPA1ABC,150,9\nF4ABC,100,6\n";
            await File.WriteAllTextAsync(file, initial);
            Click(dialog.FindControl<Button>("ChooseScoreboard")!, dialog);
            await board.ChooseCommand.ExecutionTask!;
            RealWindowTestSupport.PumpDispatcher();
            Assert.Equal("DL2XYZ", board.Rows[0].Callsign);
            Assert.Equal(locale.GetString("Scoreboard.Me", "PA1ABC", 2, 150, 9), board.MyStanding);
            Assert.Equal(initial, await File.ReadAllTextAsync(file));
            await File.WriteAllTextAsync(file + ".next", "callsign,score,rate\nDL2XYZ,230,18\nPA1ABC,250,24\nF4ABC,100,6\n");
            File.Move(file + ".next", file, true);
            for (var i = 0; i < 100 && board.Rows[0].Callsign != "PA1ABC"; i++) await Task.Delay(100);
            RealWindowTestSupport.PumpDispatcher();
            Assert.Equal(locale.GetString("Scoreboard.Me", "PA1ABC", 1, 250, 24), board.MyStanding);
            Assert.Contains(dialog.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "DL2XYZ" && t.IsEffectivelyVisible);
            await File.WriteAllTextAsync(file, "callsign,score,rate\nPA1ABC,5");
            Click(dialog.FindControl<Button>("RefreshScoreboard")!, dialog);
            await board.RefreshCommand.ExecutionTask!;
            RealWindowTestSupport.PumpDispatcher();
            Assert.Equal(locale.GetString("Scoreboard.Retained"), board.Warning);
            Assert.Equal(250, board.Rows[0].Score);
            dialog.Close();
            Assert.False(board.RefreshCommand.CanExecute(null));
            Assert.Empty(session.TransmitCalls);
        }
        finally
        {
            window.Close();
            App.ApplyFontScale(AppFontScale.Normal);
            App.Services = original;
            File.Delete(file);
            File.Delete(file + ".next");
        }
    }

    private static void Click(Button button, Window window)
    {
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        var point = button.TranslatePoint(new Point(button.Bounds.Width / 2, button.Bounds.Height / 2), window)!.Value;
        window.MouseDown(point, MouseButton.Left, RawInputModifiers.None);
        window.MouseUp(point, MouseButton.Left, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
    }

    private static void CheckVisible(Button button, Window window)
    {
        var bottom = button.TranslatePoint(new Point(button.Bounds.Width, button.Bounds.Height), window)!.Value;
        Assert.True(button.IsEffectivelyVisible && button.Bounds.Height > 0);
        foreach (var label in button.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible))
        {
            Assert.True(label.TextLayout.Width <= label.Bounds.Width + 1,
                $"Clipped button '{label.Text}' needs {label.TextLayout.Width} but has {label.Bounds.Width}.");
        }
        Assert.InRange(bottom.X, 1, window.ClientSize.Width);
        Assert.InRange(bottom.Y, 1, window.ClientSize.Height);
    }

    private static MainViewModel CreateMain(FakeSstvSessionService session, ILocalizationService locale, IServiceProvider services, FakeTemplateStore templates, bool realImages = false, FakeReceiveHistoryStore? arrivals = null, FakeUrlLauncher? urls = null, FakeSettingsStore? store = null, FakeVersionNoticeService? notice = null)
    {
        store ??= new FakeSettingsStore();
        var history = arrivals ?? new FakeReceiveHistoryStore();
        if (arrivals != null)
            store.Settings = store.Settings.WithSection(OperatorSettings.SectionKey, new OperatorSettings { Callsign = "PA1ABC" },
                OperatorSettingsJsonContext.Default.OperatorSettings);
        var radio = new FakeRadioSessionService();
        var picker = new FakeFilePickerService();
        var log = new FakeLogbookSessionService();
        urls ??= new FakeUrlLauncher();
        return new MainViewModel(
            new WaterfallPaneViewModel(session, locale, store, NullLogger<WaterfallPaneViewModel>.Instance),
            new RxImagePaneViewModel(session, locale, log, picker, history, store, NullLogger<RxImagePaneViewModel>.Instance),
            new RxHistoryPaneViewModel(history, locale, NullLogger<RxHistoryPaneViewModel>.Instance, log,
                NullLogger<QsoLinkWindowViewModel>.Instance, new FakeReceivedFrameExporter(), picker, store, urls,
                new FakeClipboardImageService(), NullLogger<ImageViewerWindowViewModel>.Instance,
                new FakeRxAudioAutoSaver(), new FakeRxStationIdAttacher()),
            new TxControlsPaneViewModel(session, new FakeImageFileLoader
                { ResultToReturn = arrivals == null ? null : RealWindowTestSupport.CreateSource(320, 240) }, new FakeStockImageLibrary(),
                realImages ? new Core.Imaging.TransmitImagePreparer(RealWindowTestSupport.FontPath) : new FakeTransmitImagePreparer(),
                picker, locale, store, radio, new MacroTextResolver(),
                NullLogger<TxControlsPaneViewModel>.Instance, NullLogger<TxImageEditorPaneViewModel>.Instance,
                session.ReceivedImage, history, templates, new FakeImageSourceWriter(), NullLogger<ReadyRackViewModel>.Instance),
            new LogbookPaneViewModel(log, picker, session, locale, history, NullLogger<LogbookPaneViewModel>.Instance),
            new DecoderTracePaneViewModel(session, locale), radio, session, locale, TestOptionsSettings.Create(store),
            store, urls, new FakeFeedbackFormLauncher(), notice ?? new FakeVersionNoticeService(), new FakeUpdateChecker(),
            new FakeUpdatePreferencesService(), new FakeAppearanceSettingsService(), services, NullLogger<MainViewModel>.Instance,
            NullLogger<RadioStatusViewModel>.Instance);
    }
}
