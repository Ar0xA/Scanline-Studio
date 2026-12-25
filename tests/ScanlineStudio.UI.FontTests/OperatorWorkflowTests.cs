using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using ScanlineStudio.Abstractions.Localization;
using ScanlineStudio.Application;
using ScanlineStudio.Core.Localization;
using ScanlineStudio.UI.Settings;
using ScanlineStudio.UI.Tests;
using ScanlineStudio.UI.ViewModels;
using ScanlineStudio.UI.Views;

namespace ScanlineStudio.UI.FontTests;

public sealed class OperatorWorkflowTests
{
    [AvaloniaTheory]
    [InlineData("en")]
    [InlineData("de")]
    public async Task ReplyFromReceiveKeepsSendControlsVisible(string language)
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
            App.ApplyFontScale(AppFontScale.Large);
            var session = new FakeSstvSessionService { AvailableModes = [RealWindowTestSupport.TestMode] };
            var templates = new FakeTemplateStore();
            var seeder = new DefaultTemplateSeeder(templates, new FakeSettingsStore(), locale,
                NullLogger<DefaultTemplateSeeder>.Instance, "missing-backdrops");
            await seeder.SeedIfNeededAsync();
            var vm = CreateMain(session, locale, services, templates);
            window = new MainWindow { Width = 1280, Height = 720, DataContext = vm };
            window.Show();
            Dispatcher.UIThread.RunJobs();
            var editor = Assert.IsType<TxImageEditorPaneViewModel>(vm.ActiveEditor);
            await editor.ReadyRack.RefreshAsync();
            session.CurrentReceptionSequence = 1;
            session.RaiseModeDetected(RealWindowTestSupport.TestMode);
            Dispatcher.UIThread.RunJobs();
            vm.RxImage.OverrideCallsign = "PA0ABC";
            Dispatcher.UIThread.RunJobs();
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
            var reply = window.GetVisualDescendants().OfType<Button>().Single(b => b.Command == editor.RecallStarterCommand && b.CommandParameter as string == "Reply");
            CheckVisible(reply, window);
            reply.Command!.Execute(reply.CommandParameter);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("PA0ABC", Assert.Single(editor.TemplateVariableRows, row => row.Key == "his_call").Value);
            var send = window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "TransmitButton");
            CheckVisible(send, window);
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
        }
        finally
        {
            window?.Close();
            App.ApplyFontScale(AppFontScale.Normal);
            App.Services = original;
        }
    }

    private static void CheckVisible(Button button, MainWindow window)
    {
        var bottom = button.TranslatePoint(new Point(button.Bounds.Width, button.Bounds.Height), window)!.Value;
        Assert.True(button.IsEffectivelyVisible && button.Bounds.Height > 0);
        Assert.InRange(bottom.X, 1, window.ClientSize.Width);
        Assert.InRange(bottom.Y, 1, window.ClientSize.Height);
    }

    private static MainViewModel CreateMain(FakeSstvSessionService session, ILocalizationService locale, IServiceProvider services, FakeTemplateStore templates)
    {
        var store = new FakeSettingsStore();
        var history = new FakeReceiveHistoryStore();
        var radio = new FakeRadioSessionService();
        var picker = new FakeFilePickerService();
        var log = new FakeLogbookSessionService();
        var urls = new FakeUrlLauncher();
        return new MainViewModel(
            new WaterfallPaneViewModel(session, locale, store, NullLogger<WaterfallPaneViewModel>.Instance),
            new RxImagePaneViewModel(session, locale, log, picker, history, store, NullLogger<RxImagePaneViewModel>.Instance),
            new RxHistoryPaneViewModel(history, locale, NullLogger<RxHistoryPaneViewModel>.Instance, log,
                NullLogger<QsoLinkWindowViewModel>.Instance, new FakeReceivedFrameExporter(), picker, store, urls,
                new FakeClipboardImageService(), NullLogger<ImageViewerWindowViewModel>.Instance,
                new FakeRxAudioAutoSaver(), new FakeRxStationIdAttacher()),
            new TxControlsPaneViewModel(session, new FakeImageFileLoader(), new FakeStockImageLibrary(),
                new FakeTransmitImagePreparer(), picker, locale, store, radio, new MacroTextResolver(),
                NullLogger<TxControlsPaneViewModel>.Instance, NullLogger<TxImageEditorPaneViewModel>.Instance,
                session.ReceivedImage, history, templates, new FakeImageSourceWriter(), NullLogger<ReadyRackViewModel>.Instance),
            new LogbookPaneViewModel(log, picker, session, locale, history, NullLogger<LogbookPaneViewModel>.Instance),
            new DecoderTracePaneViewModel(session, locale), radio, session, locale, TestOptionsSettings.Create(store),
            store, urls, new FakeFeedbackFormLauncher(), new FakeVersionNoticeService(), new FakeUpdateChecker(),
            new FakeUpdatePreferencesService(), new FakeAppearanceSettingsService(), services, NullLogger<MainViewModel>.Instance,
            NullLogger<RadioStatusViewModel>.Instance);
    }
}
