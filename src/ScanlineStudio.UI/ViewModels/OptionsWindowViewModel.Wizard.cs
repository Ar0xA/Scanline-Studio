using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;

namespace ScanlineStudio.UI.ViewModels;

public sealed partial class OptionsWindowViewModel
{
    // Navigate the real Options controls so validation, credential handling and saving
    // are identical to the normal editor. Navigation never invokes a hardware command.
    private int _wizardStep = -1;
    public bool WizardActive => _wizardStep >= 0;
    public bool WizardReady => !WizardActive || _loadSucceeded;
    public bool WizardHasBack => _wizardStep > 0 && WizardCanNavigate;
    public bool WizardCanNavigate => _loadSucceeded && !IsKeyingTestActive && !IsConnectingRadio;
    public bool WizardHasNext => _wizardStep is >= 0 and < 3;
    private int WizardPage => _wizardStep switch { 0 => AudioTabIndex, 1 => TxTabIndex, 2 => RadioTabIndex, 3 => 6, _ => -1 };
    public string WizardHeading => !WizardActive ? "" : _localization.GetString("GuidedQso.TourTitle",
        _wizardStep + 1, 4, _localization.GetString(_wizardStep switch
        {
            0 => "Options.Audio.Tab", 1 => "Options.Tx.Tab", 2 => "Options.Radio.Tab", _ => "Options.Identification.Tab",
        }));
    public string WizardHint => !WizardActive ? "" : _localization.GetString(_wizardStep switch
    {
        0 => "Tours.WizardAudio", 1 => "Tours.WizardStation", 2 => "Tours.WizardCat", _ => "Tours.WizardId",
    });

    [RelayCommand]
    private void StartWizard()
    {
        if (IsKeyingTestActive || CanRunTour?.Invoke(GuidedTourViewModel.Audio) == false) return;
        Tour.Leave();
        SetWizardStep(0);
    }

    [RelayCommand]
    private void WizardNext()
    {
        if (WizardHasNext && WizardCanNavigate) SetWizardStep(_wizardStep + 1);
    }

    [RelayCommand]
    private void WizardBack()
    {
        if (WizardHasBack) SetWizardStep(_wizardStep - 1);
    }

    [RelayCommand]
    private void ExitWizard() => SetWizardStep(-1);

    private void SetWizardStep(int step)
    {
        _wizardStep = step;
        WizardNavigation(_logger, step);
        if (WizardActive) SelectedTabIndex = WizardPage;
        OnPropertyChanged(nameof(WizardActive));
        OnPropertyChanged(nameof(WizardReady));
        OnPropertyChanged(nameof(WizardHasBack));
        OnPropertyChanged(nameof(WizardHasNext));
        OnPropertyChanged(nameof(WizardHeading));
        OnPropertyChanged(nameof(WizardHint));
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "Station setup wizard step {Step}")]
    private static partial void WizardNavigation(ILogger logger, int step);
}
