using CommunityToolkit.Mvvm.Input;
using ScanlineStudio.Settings;
using ScanlineStudio.UI.Settings;

namespace ScanlineStudio.UI.ViewModels;

public sealed partial class GuidedQsoPaneViewModel
{
    // Keep dismissal independent of the card profile. Skipping must not create a setup.
    private const string TourSeenKey = "GuidedQsoTourSeen";
    private enum TourStep { None, Practice, Templates, Call, Answer, Automatic }
    private TourStep _tourStep;
    private bool _tourChecked;
    private bool _rememberTour;

    public bool Touring => _tourStep != TourStep.None;
    public bool CanShowTour => Idle && !ShowAutoNotice && !Touring;
    public bool TourTemplates => _tourStep == TourStep.Templates;
    public bool TourPractice => _tourStep == TourStep.Practice;
    public bool TourCall => _tourStep == TourStep.Call;
    public bool TourAnswer => _tourStep == TourStep.Answer;
    public bool TourAutomatic => _tourStep == TourStep.Automatic;
    public string TourTitle => !Touring ? "" : T("TourTitle", (int)_tourStep, (int)TourStep.Automatic,
        T(_tourStep switch
        {
            TourStep.Templates => "Setup",
            TourStep.Practice => "TourPracticeTitle",
            TourStep.Call => "Call",
            TourStep.Answer => "Answer",
            _ => "AutoOptions",
        }));
    public string TourText => Touring ? T("Tour" + _tourStep) : "";
    public string TourNextLabel => T(TourAutomatic ? "TourDone" : "TourNext");

    internal Task VisitAsync()
    {
        if (_tourChecked || !CanShowTour) return Task.CompletedTask;
        return RunAsync("CheckTour", async () =>
        {
            var fallback = _settings.FallbackServeCount;
            var settings = await _settings.LoadAsync();
            if (_disposed || fallback != _settings.FallbackServeCount) return;
            _tourChecked = true;
            if (settings.Sections.ContainsKey(GuidedQsoSettings.SectionKey) ||
                settings.GetSection(TourSeenKey, GuidedQsoSettingsJsonContext.Default.Boolean)) return;
            _rememberTour = true;
            _tourStep = TourStep.Practice;
        });
    }

    [RelayCommand]
    private void ShowTour()
    {
        if (_disposed || Busy || !CanShowTour) return;
        Action(_log, "ShowTour");
        _tourStep = TourStep.Practice;
        Refresh();
    }

    [RelayCommand]
    private void PreviousTourStep()
    {
        if (_disposed || Busy || !Touring || TourPractice) return;
        Action(_log, "PreviousTourStep");
        _tourStep--;
        Refresh();
    }

    [RelayCommand]
    private Task NextTourStepAsync()
    {
        if (_disposed || Busy || !Touring) return Task.CompletedTask;
        if (TourAutomatic) return EndTourAsync();
        Action(_log, "NextTourStep");
        _tourStep++;
        Refresh();
        return Task.CompletedTask;
    }

    [RelayCommand]
    private Task EndTourAsync() => RunAsync("EndTour", async () =>
    {
        if (!Touring) return;
        _tourStep = TourStep.None;
        if (!_rememberTour) return;
        await _settings.UpdateAsync(s => s.WithSection(TourSeenKey, true, GuidedQsoSettingsJsonContext.Default.Boolean));
        _rememberTour = false;
    });
}
