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

    [AvaloniaTheory]
    [InlineData(null)]
    [InlineData("Tour")]
    public async Task TourOptions_ReenableOneTabAndRunOnlyOnRequest(string? action)
    {
        using var store = new FakeSettingsStore();
        using var options = TourOptions(store);
        Assert.False(options.ShowTourNextVisit);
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
    [InlineData("true", false)]
    [InlineData("false", true)]
    [InlineData("\"invalid\"", true)]
    public void TourOptions_HandlesPreviousDismissalPreference(string json, bool show)
    {
        var settings = new AppSettings();
        settings.Sections["GuidedQsoTourSeen"] = System.Text.Json.JsonSerializer.Deserialize<System.Text.Json.JsonElement>(json);
        Assert.Equal(show, TourSettings.Load(settings).NextVisit["GuidedQso"]);
    }
}
