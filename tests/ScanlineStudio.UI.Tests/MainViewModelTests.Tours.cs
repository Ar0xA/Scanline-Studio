using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Microsoft.Extensions.Logging.Abstractions;
using ScanlineStudio.Settings;
using ScanlineStudio.UI.Settings;
using ScanlineStudio.UI.ViewModels;

namespace ScanlineStudio.UI.Tests;

public sealed partial class MainViewModelTests
{
    private static OptionsWindowViewModel TourOptions(FakeSettingsStore store)
    {
        var vm = new OptionsWindowViewModel(TestOptionsSettings.Create(store, new FakeUiCredentialStore()),
            new FakeLocalizationService(), new FakeAudioDeviceEnumerator(), new FakeLogbookSessionService(), store,
            new FakeRadioSessionService(), new FakeHamlibDiscoveryService(), new FakeFilePickerService(),
            new FakeSstvSessionService(), new FakeSerialPortEnumerator(), new FakeReceiveHistoryStore(),
            new FakeAppLocationsService(), new FakeApplicationRestarter(), new FakeAppearanceSettingsService(),
            NullLogger<OptionsWindowViewModel>.Instance);
        Dispatcher.UIThread.RunJobs();
        vm.Callsign = "N0CALL";
        return vm;
    }

    [AvaloniaFact]
    public async Task StationWizard_WaitsForLoadAndNeverSavesOnNavigation()
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var store = new FakeSettingsStore { Gate = gate.Task };
        using var options = TourOptions(store);
        options.StartWizardCommand.Execute(null);
        Assert.True(options.WizardActive);
        Assert.False(options.WizardReady);
        options.WizardNextCommand.Execute(null);
        Assert.Equal(OptionsWindowViewModel.AudioTabIndex, options.SelectedTabIndex);
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        options.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(options.WizardReady) && options.WizardReady) ready.TrySetResult();
        };
        gate.SetResult();
        await ready.Task.WaitAsync(TimeSpan.FromSeconds(4));
        options.WizardNextCommand.Execute(null);
        Assert.Equal(OptionsWindowViewModel.TxTabIndex, options.SelectedTabIndex);
        options.Callsign = "PA1ABC";
        options.WizardNextCommand.Execute(null);
        options.WizardBackCommand.Execute(null);
        Assert.Equal("PA1ABC", options.Callsign);
        options.ExitWizardCommand.Execute(null);
        Assert.False(options.WizardActive);
        Assert.Empty(store.Settings.Sections);
    }

    [AvaloniaTheory]
    [InlineData(GuidedTourViewModel.Qrz, 8, 9, "QrzForward")]
    [InlineData(GuidedTourViewModel.HamDrm, 5, 4, "DrmVox")]
    public async Task OptionsTours_NavigateAcrossPagesAndRespectBack(int id, int firstTab, int nextTab, string thirdTarget)
    {
        using var store = new FakeSettingsStore();
        using var options = TourOptions(store);
        options.SelectedTourTab = id;
        options.ShowTourNextVisit = true;
        await options.SaveCommand.ExecuteAsync("Tour");
        Assert.Equal(firstTab, options.SelectedTabIndex);
        Assert.True(options.Tour.Active);
        await options.Tour.NextCommand.ExecuteAsync(null);
        await options.Tour.NextCommand.ExecuteAsync(null);
        Assert.Equal(nextTab, options.SelectedTabIndex);
        Assert.Equal(thirdTarget, options.Tour.Target);
        options.Tour.PreviousCommand.Execute(null);
        options.Tour.PreviousCommand.Execute(null);
        Assert.Equal(firstTab, options.SelectedTabIndex);
        Assert.True(options.Tour.First);
        await options.Tour.EndCommand.ExecuteAsync(null);
        Assert.False(options.ShowTourNextVisit);
    }

    [AvaloniaTheory]
    [InlineData(null, true)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public async Task ReceiveTour_RespectsExistingChoiceAndPreservesOtherReminders(bool? receive, bool expected)
    {
        using var store = new FakeSettingsStore();
        var preferences = new TourSettings().With("Logbook", true);
        if (receive is { } enabled) preferences = preferences.With("Receive", enabled);
        var type = TourSettingsJsonContext.Default.TourSettings;
        store.Settings = store.Settings.WithSection(TourSettings.SectionKey, preferences, type);
        var main = CreateMainViewModel(store: store).ViewModel;
        main.SelectedTabIndex = MainViewModel.GalleryTabIndex;
        main.SelectedTabIndex = 0;
        Assert.Equal(expected, main.Tour.Active);
        var stored = Assert.IsType<TourSettings>(store.Settings.GetSection(TourSettings.SectionKey, type));
        Assert.False(stored.NextVisit["Receive"]);
        Assert.True(stored.NextVisit["Logbook"]);
        Assert.False(stored.NextVisit.ContainsKey("GuidedQso"));
        await main.Tour.EndCommand.ExecuteAsync(null);
        main.SelectedTabIndex = MainViewModel.GalleryTabIndex;
        main.SelectedTabIndex = 0;
        Assert.False(main.Tour.Active);
    }

    [AvaloniaTheory]
    [InlineData(null)]
    [InlineData("Tour")]
    public async Task TourOptions_ReenableOneTabAndRunOnlyOnRequest(string? action)
    {
        using var store = new FakeSettingsStore();
        using var options = TourOptions(store);
        Assert.True(options.ShowTourNextVisit);
        options.SelectedTourTab = MainViewModel.GuidedQsoTabIndex;
        Assert.True(options.ShowTourNextVisit);
        options.ShowTourNextVisit = false;
        options.SelectedTourTab = MainViewModel.GalleryTabIndex;
        Assert.False(options.ShowTourNextVisit);
        options.ShowTourNextVisit = true;
        await options.SaveCommand.ExecuteAsync(action);
        Assert.Null(options.SaveErrorMessage);
        Assert.Equal(action == null ? (int?)null : MainViewModel.GalleryTabIndex, options.LaunchTourOnClose);

        var (main, session, _, _, _, _) = CreateMainViewModel(store: store);
        main.SelectedTabIndex = MainViewModel.GuidedQsoTabIndex;
        Assert.False(main.Tour.Active);
        main.SelectedTabIndex = MainViewModel.GalleryTabIndex;
        Assert.Equal("GallerySearch", main.Tour.Target);
        await main.Tour.EndCommand.ExecuteAsync(null);
        main.SelectedTabIndex = 0;
        main.SelectedTabIndex = MainViewModel.GalleryTabIndex;
        Assert.False(main.Tour.Active);
        main.Tour.ShowCommand.Execute(null);
        Assert.Equal("GallerySearch", main.Tour.Target);
        await main.Tour.EndCommand.ExecuteAsync(null);
        using var reopened = TourOptions(store);
        reopened.SelectedTourTab = MainViewModel.GalleryTabIndex;
        Assert.False(reopened.ShowTourNextVisit);
        reopened.SelectedTourTab = MainViewModel.GuidedQsoTabIndex;
        reopened.ShowTourNextVisit = true;
        await reopened.SaveCommand.ExecuteAsync(null);
        main.SelectedTabIndex = MainViewModel.GuidedQsoTabIndex;
        Assert.True(main.Tour.Active);
        Assert.Empty(session.TransmitCalls);
    }

    [AvaloniaTheory]
    [InlineData(GuidedTourViewModel.Audio, OptionsWindowViewModel.AudioTabIndex, "TourCapture")]
    [InlineData(GuidedTourViewModel.Radio, OptionsWindowViewModel.RadioTabIndex, "TourBackend")]
    public async Task TourOptions_StartsInDialogAndClearsOnlyItsReminder(int id, int tab, string first)
    {
        using var store = new FakeSettingsStore();
        using var options = TourOptions(store);
        options.SelectedTourTab = GuidedTourViewModel.Calibration;
        options.ShowTourNextVisit = true;
        options.SelectedTourTab = id;
        options.ShowTourNextVisit = true;
        var closed = false;
        options.RequestClose += () => closed = true;
        await options.SaveCommand.ExecuteAsync("Tour");
        Assert.False(closed);
        Assert.Null(options.LaunchTourOnClose);
        Assert.Equal(tab, options.SelectedTabIndex);
        Assert.Equal(first, options.Tour.Target);
        await options.Tour.EndCommand.ExecuteAsync(null);
        Assert.False(options.ShowTourNextVisit);
        await options.ApplyCommand.ExecuteAsync(null);
        using var reopened = TourOptions(store);
        reopened.SelectedTabIndex = tab;
        Assert.False(reopened.Tour.Active);
        reopened.SelectedTourTab = GuidedTourViewModel.Calibration;
        Assert.True(reopened.ShowTourNextVisit);
        reopened.SelectedTourTab = id;
        reopened.ShowTourNextVisit = true;
        await reopened.SaveCommand.ExecuteAsync(null);
        using var next = TourOptions(store);
        next.SelectedTabIndex = tab;
        Assert.Equal(first, next.Tour.Target);
    }

    [AvaloniaFact]
    public async Task TourOptions_EditorAndTransmitHaveIndependentReminders()
    {
        using var store = new FakeSettingsStore();
        using var options = TourOptions(store);
        options.SelectedTourTab = MainViewModel.TransmitTabIndex;
        options.ShowTourNextVisit = true;
        options.SelectedTourTab = GuidedTourViewModel.TemplateEditor;
        options.ShowTourNextVisit = true;
        await options.SaveCommand.ExecuteAsync("Tour");
        Assert.Equal(GuidedTourViewModel.TemplateEditor, options.LaunchTourOnClose);
        var (main, session, _, _, _, _) = CreateMainViewModel(store: store);
        main.SelectedTabIndex = MainViewModel.TransmitTabIndex;
        Assert.Equal("TxModeChoice", main.Tour.Target);
        await main.Tour.EndCommand.ExecuteAsync(null);
        main.SelectedTabIndex = 0;
        main.SelectedTabIndex = MainViewModel.TransmitTabIndex;
        Assert.Equal("CancelButton", main.Tour.Target);
        await main.Tour.EndCommand.ExecuteAsync(null);
        main.SelectedTabIndex = 0;
        main.SelectedTabIndex = MainViewModel.TransmitTabIndex;
        Assert.False(main.Tour.Active);
        Assert.Empty(session.TransmitCalls);
    }

    [AvaloniaFact]
    public async Task TourOptions_CalibrationCannotCoverStopDuringTune()
    {
        var (main, session, _, _, _, _) = CreateMainViewModel();
        Dispatcher.UIThread.RunJobs();
        session.TuneGate = new TaskCompletionSource();
        var tune = main.RadioStatus.TuneCommand.ExecuteAsync(null);
        Assert.False(main.CalibrationTour.ShowCommand.CanExecute(null));
        main.CalibrationTour.ShowCommand.Execute(null);
        Assert.False(main.CalibrationTour.Active);
        main.TxControls.StopTransmitCommand.Execute(null);
        await tune.WaitAsync(TimeSpan.FromSeconds(3));
        Dispatcher.UIThread.RunJobs();
        Assert.True(main.CalibrationTour.ShowCommand.CanExecute(null));
        main.CalibrationTour.ShowCommand.Execute(null);
        Assert.Equal("TourFrequency", main.CalibrationTour.Target);
        Assert.Single(session.TuneCalls);
    }

    [AvaloniaTheory]
    [InlineData("true", false)]
    [InlineData("false", true)]
    [InlineData("\"invalid\"", true)]
    public void TourOptions_HandlesPreviousDismissalPreference(string json, bool show)
    {
        var settings = new AppSettings();
        settings.Sections["GuidedQsoTourSeen"] = System.Text.Json.JsonSerializer.Deserialize<System.Text.Json.JsonElement>(json);
        Assert.Equal(show, TourSettings.Load(settings).NextVisit["GuidedQso"]);
    }

    [AvaloniaFact]
    public async Task TourOptions_GalleryChangeDoesNotFreezeFirstVisitOrOverwriteAnotherReminder()
    {
        using var store = new FakeSettingsStore();
        using var options = TourOptions(store);
        options.SelectedTourTab = MainViewModel.GalleryTabIndex;
        options.ShowTourNextVisit = true;
        var type = TourSettingsJsonContext.Default.TourSettings;
        store.Settings = store.Settings.WithSection(TourSettings.SectionKey, new TourSettings().With("Logbook", true), type);
        await options.SaveCommand.ExecuteAsync(null);
        Assert.Null(options.SaveErrorMessage);
        var saved = Assert.IsType<TourSettings>(store.Settings.GetSection(TourSettings.SectionKey, type));
        Assert.True(saved.NextVisit["Gallery"]);
        Assert.True(saved.NextVisit["Logbook"]);
        Assert.DoesNotContain("Receive", saved.NextVisit.Keys);
        Assert.DoesNotContain("GuidedQso", saved.NextVisit.Keys);
        store.Settings = store.Settings.WithSection(GuidedQsoSettings.SectionKey, new GuidedQsoSettings(),
            GuidedQsoSettingsJsonContext.Default.GuidedQsoSettings);
        var (main, _, _, _, _, _) = CreateMainViewModel(store: store);
        main.SelectedTabIndex = MainViewModel.GuidedQsoTabIndex;
        Assert.False(main.Tour.Active);
    }
}
