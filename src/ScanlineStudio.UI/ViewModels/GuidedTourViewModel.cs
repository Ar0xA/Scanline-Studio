using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using ScanlineStudio.Abstractions.Localization;
using ScanlineStudio.Settings;
using ScanlineStudio.UI.Settings;

namespace ScanlineStudio.UI.ViewModels;

public sealed partial class GuidedTourViewModel : ViewModelBase
{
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
        _ => throw new ArgumentOutOfRangeException(nameof(index)),
    };

    internal static string TabKey(int index) => GetRoute(index).Key;
    private readonly MainViewModel _owner;
    private readonly ISettingsStore _settings;
    private readonly ILocalizationService _strings;
    private readonly ILogger _log;
    private readonly Dictionary<int, int> _positions = [];
    private int _revision;
    private Route? _route;
    private int _index;
    private Step? Current => _route?.Steps[_index];
    public bool Active => _route != null;
    public bool First => _index == 0;
    public bool Last => _index + 1 == _route?.Steps.Length;
    public string Target => Current?.Target ?? "";
    public string Heading => Current is { } step ? _strings.GetString("GuidedQso.TourTitle",
        _index + 1, _route!.Steps.Length, _strings.GetString(step.Heading)) : "";
    public string Explanation => Current is { } step ? _strings.GetString(step.Text) : "";
    public string NextLabel => _strings.GetString(Last ? "GuidedQso.TourDone" : "GuidedQso.TourNext");

    internal GuidedTourViewModel(MainViewModel owner, ISettingsStore settings, ILocalizationService strings, ILogger logger)
    {
        _owner = owner;
        _settings = settings;
        _strings = strings;
        _log = logger;
        owner.TxControls.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is null or "" or nameof(TxControlsPaneViewModel.CanChangeMode))
                ShowCommand.NotifyCanExecuteChanged();
        };
        owner.TxControls.GuidedQso.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is null or "" or nameof(GuidedQsoPaneViewModel.Busy)
                or nameof(GuidedQsoPaneViewModel.Idle) or nameof(GuidedQsoPaneViewModel.ShowAutoNotice))
                ShowCommand.NotifyCanExecuteChanged();
        };
    }

    internal bool Available(int tab) => tab is >= 0 and <= MainViewModel.LogbookTabIndex &&
        _owner.TxControls.CanChangeMode &&
        !_owner.TxControls.GuidedQso.ShowAutoNotice &&
        (tab != MainViewModel.GuidedQsoTabIndex || _owner.TxControls.GuidedQso is { Idle: true, Busy: false });

    internal async Task VisitAsync(int tab)
    {
        var revision = ++_revision;
        Close();
        ShowCommand.NotifyCanExecuteChanged();
        if (!Available(tab) || _owner.RadioStatus.IsDecodingImage) return;
        try
        {
            var fallback = _settings.FallbackServeCount;
            var settings = await _settings.LoadAsync();
            if (revision != _revision || _settings.FallbackServeCount != fallback || !Available(tab) || _owner.RadioStatus.IsDecodingImage) return;
            if (TourSettings.Load(settings).NextVisit.GetValueOrDefault(TabKey(tab)))
                Open(tab, _positions.GetValueOrDefault(tab));
        }
        catch (Exception ex) { Failed(_log, ex); }
    }

    private bool CanShow() => Available(_owner.SelectedTabIndex);

    [RelayCommand(CanExecute = nameof(CanShow))]
    private void Show() => Start(_owner.SelectedTabIndex);

    internal void Start(int tab)
    {
        if (!Available(tab)) return;
        _owner.SelectedTabIndex = tab;
        ++_revision;
        Open(tab, 0);
    }

    private void Open(int tab, int step)
    {
        _route = GetRoute(tab);
        _index = step;
        _owner.TxControls.GuidedQso.Touring = tab == MainViewModel.GuidedQsoTabIndex;
        Refresh();
    }

    internal void RefreshLanguage()
    {
        if (Active) OnPropertyChanged(string.Empty);
    }

    private void Refresh()
    {
        Navigation(_log, Target);
        if (Active) _positions[_owner.SelectedTabIndex] = _index;
        OnPropertyChanged(string.Empty);
    }

    private void Close()
    {
        if (!Active) return;
        _route = null;
        _owner.TxControls.GuidedQso.Touring = false;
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
        _positions.Remove(_owner.SelectedTabIndex);
        Close();
        try
        {
            await _settings.UpdateAsync(s =>
            {
                var current = TourSettings.Load(s);
                return current.NextVisit.GetValueOrDefault(route.Key)
                    ? s.WithSection(TourSettings.SectionKey, current.With(route.Key, false), TourSettingsJsonContext.Default.TourSettings)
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
