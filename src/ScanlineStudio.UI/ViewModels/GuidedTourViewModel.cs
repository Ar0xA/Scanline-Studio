using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using ScanlineStudio.Abstractions.Localization;
using ScanlineStudio.Settings;
using ScanlineStudio.UI.Settings;

namespace ScanlineStudio.UI.ViewModels;

public sealed partial class GuidedTourViewModel : ViewModelBase
{
    // First five entries correspond to main tabs. Additional routes share a tab or run in a dialog.
    public const int Audio = 5;
    public const int Radio = 6;
    public const int Calibration = 7;
    public const int TemplateEditor = 8;
    public const int Station = 9;
    public const int Identification = 10;
    public const int Decode = 11;
    public const int Spectrum = 12;
    public const int Favourites = 13;
    public const int Macros = 14;
    public const int Qrz = 15;
    public const int Wav = 16;
    public const int HamDrm = 17;
    public const int Storage = 18;
    public const int LastRoute = Storage;

    internal static int OptionsPage(int id, int step = 0) => id switch
    {
        Audio => OptionsWindowViewModel.AudioTabIndex,
        Radio => OptionsWindowViewModel.RadioTabIndex,
        Station => OptionsWindowViewModel.TxTabIndex,
        Identification => 6,
        Decode => 5,
        Qrz => step < 2 ? 8 : 9,
        HamDrm => step == 0 ? 5 : OptionsWindowViewModel.TxTabIndex,
        Storage => 0,
        _ => -1,
    };

    internal int CurrentOptionsPage => Active ? OptionsPage(_routeId, _index) : -1;
    public bool OfferSetup => Active && _routeId == 0 && First;
    public IRelayCommand? SetupCommand { get; private init; }

    private sealed record Step(string Target, string Heading, string Text);
    private sealed record Route(string Key, Step[] Steps);

    // Names identify actual controls, including those nested inside editor views.
    private static Route GetRoute(int index) => index switch
    {
        0 => new("Receive", [
            new("RxListening", "Panes.RxImage.AutoDetect", "Tours.Listening"),
            new("IncomingPicture", "Panes.RxImage.CardHeader", "Tours.Incoming"),
            new("TheirCall", "Workflow.TheirCall", "Tours.TheirCall"),
            new("PrepareReply", "Workflow.PrepareReply", "Tours.Reply")]),
        MainViewModel.TransmitTabIndex => new("Transmit", [
            new("TxModeChoice", "Panes.TxControls.ModeLabel", "Tours.Mode"),
            new("TxReplyPicture", "Templates.Default.ReplyPicture", "Tours.Card"),
            new("TxCardPreview", "Panes.TxImageEditor.PreviewLabel", "Tours.Preview"),
            new("TransmitButton", "Panes.TxImageEditor.Transmit", "Tours.Send")]),
        MainViewModel.GalleryTabIndex => new("Gallery", [
            new("GallerySearch", "MainWindow.Tabs.Gallery", "Tours.Search"),
            new("GalleryDetails", "Panes.RxHistory.SelectedFrameHeader", "Tours.Picture"),
            new("GalleryReply", "Workflow.UsePicture", "Tours.Use"),
            new("GalleryInset", "Workflow.Inset", "Tours.Inset")]),
        MainViewModel.GuidedQsoTabIndex => new("GuidedQso", [
            new("PracticeCaller PracticeResponder", "GuidedQso.TourPracticeTitle", "GuidedQso.TourPractice"),
            new("SetTemplates", "GuidedQso.Setup", "GuidedQso.TourTemplates"),
            new("LiveCaller", "GuidedQso.Call", "GuidedQso.TourCall"),
            new("LiveResponder", "GuidedQso.Answer", "GuidedQso.TourAnswer"),
            new("AutomaticOptions", "GuidedQso.AutoOptions", "GuidedQso.TourAutomatic")]),
        MainViewModel.LogbookTabIndex => new("Logbook", [
            new("LogSearch", "MainWindow.Tabs.Logbook", "Tours.Filter"),
            new("LogCall", "Panes.Logbook.FormHeader", "Tours.Draft"),
            new("LogSent LogReceived", "GuidedQso.Report", "Tours.Reports"),
            new("LogActions", "Panes.Logbook.Log", "Tours.Save")]),
        Audio => new("Audio", [
            new("TourCapture", "Options.Audio.CaptureDevice", "Tours.Capture"),
            new("TourPlayback", "Options.Audio.PlaybackDevice", "Tours.Playback"),
            new("TourRate", "Options.Audio.SampleRate", "Tours.Rate"),
            new("TourChannels", "Options.Audio.StereoSource", "Tours.Channels")]),
        Radio => new("Radio", [
            new("TourBackend", "Options.Radio.Backend", "Tours.Backend"),
            new("TourConnect", "Options.Radio.Connect", "Tours.Connect"),
            new("TourPower", "Options.Radio.PwrHeader", "Tours.Power"),
            new("TourSwr", "Options.Radio.SafetyHeader", "Tours.Swr")]),
        Calibration => new("Calibration", [
            new("TourFrequency", "ToneGenerator.FrequencyLabel", "Tours.Frequency"),
            new("TourDuration", "ToneGenerator.DurationLabel", "Tours.Duration"),
            new("TourLevel", "Options.Radio.PwrHeader", "Tours.Level"),
            new("TourTune", "RadioStatus.Tune", "Tours.Tune")]),
        TemplateEditor => new("TemplateEditor", [
            new("CancelButton", "Panes.TxImageEditor.NewTemplate", "Tours.NewTemplate"),
            new("AddTextButton", "Panes.TxImageEditor.AddText", "Tours.AddText"),
            new("TourInspector", "Panes.TxImageEditor.InspectorHeader", "Tours.Inspector"),
            new("TourFields", "Panes.TxImageEditor.QsoFillHeader", "Tours.Fields"),
            new("ContextBarSaveButton", "Panes.TxImageEditor.SaveTemplate", "Tours.SaveTemplate")]),
        Station => new("Station", [
            new("StationCall", "Options.Tx.Callsign", "Tours.StationCall"),
            new("StationGrid", "Options.Tx.OperatorGrid", "Tours.StationGrid"),
            new("StationRsv", "Options.Tx.DefaultRst", "Tours.StationRsv")]),
        Identification => new("Identification", [
            new("IdMethod", "Options.Identification.IdMethodHeader", "Tours.IdMethod"),
            new("IdSend", "Options.Identification.FskEncode", "Tours.IdSend"),
            new("IdRead", "Options.Identification.FskDecode", "Tours.IdRead"),
            new("IdCw", "Options.Identification.CwDecode", "Tours.IdCw"),
            new("IdReport", "Options.Identification.NrRstEnabled", "Tours.IdReport")]),
        Decode => new("Decode", [
            new("DecSense", "Options.Decode.SenseLevel", "Tours.DecSense"),
            new("DecFilter", "Options.Decode.RxBpf", "Tours.DecFilter"),
            new("DecBuffer", "Options.Decode.RxBuffer", "Tours.DecBuffer"),
            new("DecSlant", "Options.Decode.AutoSlant", "Tours.DecSlant")]),
        Spectrum => new("Spectrum", [
            new("PlotView", "Panes.Waterfall.CardHeader", "Tours.PlotView"),
            new("PlotSpan", "Panes.Waterfall.Span", "Tours.PlotSpan"),
            new("PlotGain", "Panes.Waterfall.Gain", "Tours.PlotGain"),
            new("PlotPeak", "Panes.Waterfall.PeakHold", "Tours.PlotPeak")]),
        Favourites => new("Favourites", [
            new("FavAdd", "FavouritesEditor.AddButton", "Tours.FavAdd"),
            new("FavMHz", "FavouritesEditor.FrequencyColumn", "Tours.FavMHz"),
            new("FavMode", "FavouritesEditor.ModeColumn", "Tours.FavMode"),
            new("FavSave", "FavouritesEditor.SaveButton", "Tours.FavSave")]),
        Macros => new("Macros", [
            new("MacroTokens", "Macros.TokensHeader", "Tours.MacroTokens"),
            new("MacroFields", "Macros.VariablesHeader", "Tours.MacroFields"),
            new("MacroSample", "Macros.PreviewHeader", "Tours.MacroSample")]),
        Qrz => new("Qrz", [
            new("QrzEnable", "Options.Qrz.QrzLookupHeader", "Tours.QrzEnable"),
            new("QrzTest", "Options.Qrz.TestButton", "Tours.QrzTest"),
            new("QrzForward", "Options.Forwarding.Header", "Tours.QrzForward"),
            new("QrzAdd", "Options.Forwarding.AddButton", "Tours.QrzAdd")]),
        Wav => new("Wav", [
            new("WavRecord", "Panes.RxImage.Record", "Tours.WavRecord"),
            new("PictureActions", "Panes.RxImage.RedecodeAction", "Tours.PictureActions"),
            new("IncomingPicture", "Panes.RxImage.CardHeader", "Tours.IncomingPicture")]),
        HamDrm => new("HamDrm", [
            new("DrmReceive", "Options.Decode.DrmReceive.Header", "Tours.DrmReceive"),
            new("DrmProfiles", "Options.Drm.Header", "Tours.DrmProfiles"),
            new("DrmVox", "Options.Drm.VoxTone", "Tours.DrmVox")]),
        Storage => new("Storage", [
            new("StorageImages", "Options.General.Storage.Images.Label", "Tours.StorageImages"),
            new("StorageWav", "Options.General.Storage.Audio.Label", "Tours.StorageWav"),
            new("StorageConfig", "Options.General.Storage.Header", "Tours.StorageConfig"),
            new("StorageDb", "Options.General.Storage.Header", "Tours.StorageDb")]),
        _ => throw new ArgumentOutOfRangeException(nameof(index)),
    };

    internal static string TabKey(int index) => GetRoute(index).Key;
    private readonly Func<int> _selected;
    private readonly Func<int, bool> _available;
    private readonly Action<int>? _navigate;
    private readonly Action<bool>? _setQsoTour;
    internal event Action<int>? Dismissed;
    private int _routeId;
    private readonly ISettingsStore _settings;
    private readonly ILocalizationService _strings;
    private readonly ILogger _log;
    private readonly Dictionary<int, int> _positions = [];
    private int _revision;
    private Route? _route;
    private int _index;
    private Step? Current => _route?.Steps[_index];
    public bool Active => _route != null;
    public bool ShowingSpectrum => Active && _routeId == Spectrum;
    public bool First => _index == 0;
    public bool Last => _index + 1 == _route?.Steps.Length;
    public string Target => Current?.Target ?? "";
    public string Heading => Current is { } step ? _strings.GetString("GuidedQso.TourTitle",
        _index + 1, _route!.Steps.Length, _strings.GetString(step.Heading)) : "";
    public string Explanation => Current is { } step ? _strings.GetString(step.Text) : "";
    public string NextLabel => _strings.GetString(Last ? "GuidedQso.TourDone" : "GuidedQso.TourNext");

    internal GuidedTourViewModel(MainViewModel owner, ISettingsStore settings, ILocalizationService strings, ILogger logger)
        : this(settings, strings, logger, () => owner.SelectedTabIndex, id =>
            id is >= 0 and <= LastRoute && owner.TxControls.CanChangeMode &&
            !owner.TxControls.GuidedQso.ShowAutoNotice &&
            (id != MainViewModel.GuidedQsoTabIndex || owner.TxControls.GuidedQso is { Idle: true, Busy: false }))
    {
        SetupCommand = owner.OpenSetupCommand;
        _navigate = id => owner.SelectedTabIndex = id switch
        {
            TemplateEditor => MainViewModel.TransmitTabIndex,
            Spectrum or Wav => 0,
            _ => id,
        };
        _setQsoTour = active => owner.TxControls.GuidedQso.Touring = active;
        owner.TxControls.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is null or "" or nameof(TxControlsPaneViewModel.CanChangeMode))
                UpdateAvailability();
        };
        owner.TxControls.GuidedQso.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is null or "" or nameof(GuidedQsoPaneViewModel.Busy)
                or nameof(GuidedQsoPaneViewModel.Idle) or nameof(GuidedQsoPaneViewModel.ShowAutoNotice))
                UpdateAvailability();
        };
    }

    internal GuidedTourViewModel(ISettingsStore settings, ILocalizationService strings, ILogger logger,
        Func<int> selected, Func<int, bool> available)
    {
        _settings = settings;
        _strings = strings;
        _log = logger;
        _selected = selected;
        _available = available;
    }

    internal bool Available(int id) => _available(id);

    internal async Task VisitAsync(int tab, Func<bool> receiving)
    {
        var revision = ++_revision;
        Close();
        UpdateAvailability();
        if (!Available(tab) || receiving()) return;
        try
        {
            var fallback = _settings.FallbackServeCount;
            var settings = await _settings.LoadAsync();
            if (revision != _revision || _settings.FallbackServeCount != fallback || !Available(tab) || receiving()) return;
            var reminders = TourSettings.Load(settings).NextVisit;
            if (reminders.GetValueOrDefault(TabKey(tab)))
            {
                Open(tab, _positions.GetValueOrDefault(tab));
                // Receive is the landing page. Switching away or closing the app mid-tour
                // should not trigger another walkthrough on the next visit.
                if (tab == 0) await ClearReminderAsync(TabKey(tab));
            }
            else if (tab == 0 && reminders.GetValueOrDefault(TabKey(Spectrum)))
                Open(Spectrum, _positions.GetValueOrDefault(Spectrum));
            else if (tab == 0 && reminders.GetValueOrDefault(TabKey(Wav)))
                Open(Wav, _positions.GetValueOrDefault(Wav));
            else if (tab == MainViewModel.TransmitTabIndex && reminders.GetValueOrDefault(TabKey(TemplateEditor)))
                Open(TemplateEditor, _positions.GetValueOrDefault(TemplateEditor));
        }
        catch (Exception ex) { Failed(_log, ex); }
    }

    internal void UpdateAvailability()
    {
        // Only the modal dialogs can cover Stop. A QSO command briefly sets Busy before
        // checking Touring, so the main tour must stay active through that notification.
        if (Active && _navigate == null && !Available(_routeId)) Close();
        ShowCommand.NotifyCanExecuteChanged();
        ShowEditorCommand.NotifyCanExecuteChanged();
    }

    private bool CanShow() => Available(_selected());

    [RelayCommand(CanExecute = nameof(CanShow))]
    private void Show() => Start(_selected());

    [RelayCommand]
    private void ShowReceiveTool(string key)
    {
        if (key == nameof(Spectrum)) Start(Spectrum);
        if (key == nameof(Wav)) Start(Wav);
    }

    private bool CanShowEditor() => Available(TemplateEditor);

    [RelayCommand(CanExecute = nameof(CanShowEditor))]
    private void ShowEditor() => Start(TemplateEditor);

    internal void Start(int tab)
    {
        if (!Available(tab)) return;
        _navigate?.Invoke(tab);
        ++_revision;
        Open(tab, 0);
    }

    private void Open(int tab, int step)
    {
        _routeId = tab;
        _route = GetRoute(tab);
        _index = step;
        _setQsoTour?.Invoke(tab == MainViewModel.GuidedQsoTabIndex);
        Refresh();
    }

    internal void RefreshLanguage()
    {
        if (Active) OnPropertyChanged(string.Empty);
    }

    private void Refresh()
    {
        Navigation(_log, Target);
        if (Active) _positions[_routeId] = _index;
        OnPropertyChanged(string.Empty);
    }

    internal void Leave()
    {
        ++_revision;
        Close();
        UpdateAvailability();
    }

    private void Close()
    {
        if (!Active) return;
        _route = null;
        _setQsoTour?.Invoke(false);
        Refresh();
    }

    [RelayCommand]
    private void Previous()
    {
        if (!Active || First) return;
        _index--;
        Refresh();
    }

    [RelayCommand]
    private Task NextAsync()
    {
        if (!Active) return Task.CompletedTask;
        if (Last) return EndAsync();
        _index++;
        Refresh();
        return Task.CompletedTask;
    }

    [RelayCommand]
    private async Task EndAsync()
    {
        if (_route is not { } route) return;
        ++_revision;
        _positions.Remove(_routeId);
        Dismissed?.Invoke(_routeId);
        Close();
        await ClearReminderAsync(route.Key);
    }

    private async Task ClearReminderAsync(string key)
    {
        try
        {
            await _settings.UpdateAsync(s =>
            {
                // Only write this choice. In particular, do not freeze the Guided QSO
                // default on startup, before the operator has saved their first setup.
                var type = TourSettingsJsonContext.Default.TourSettings;
                var saved = s.GetSection(TourSettings.SectionKey, type) ?? new TourSettings();
                return saved.WithFirstVisitDefault(s).NextVisit.GetValueOrDefault(key)
                    ? s.WithSection(TourSettings.SectionKey, saved.With(key, false), type)
                    : s;
            });
        }
        catch (Exception ex) { Failed(_log, ex); }
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "Tour target {Target}")]
    private static partial void Navigation(ILogger logger, string target);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not read or save tab tour preferences")]
    private static partial void Failed(ILogger logger, Exception exception);
}
