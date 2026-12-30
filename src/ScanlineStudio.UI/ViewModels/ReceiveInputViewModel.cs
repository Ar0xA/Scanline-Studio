using CommunityToolkit.Mvvm.ComponentModel;
using ScanlineStudio.Abstractions.Localization;
using ScanlineStudio.Application;

namespace ScanlineStudio.UI.ViewModels;

/// <summary>Shared by Receive and Audio settings. Only the existing UI telemetry tick polls it.
/// The last unfiltered peak is independent of the RX meter and does not prove a valid signal.</summary>
public sealed partial class ReceiveInputViewModel(ILocalizationService localization) : ViewModelBase
{
    private const int QuietPolls = 4;
    private int _zeros;
    private string? _deviceId;
    private string _hint = "Input.Off";

    [ObservableProperty]
    private string? _deviceName;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PeakDisplay))]
    private int? _peakPercent;

    public string Hint => localization.GetString(_hint);
    public string PeakDisplay => PeakPercent is int peak
        ? localization.GetString("Input.Peak", peak < 0 ? "<1" : peak.ToString(localization.CurrentCulture))
        : string.Empty;

    internal void RefreshLanguage()
    {
        OnPropertyChanged(nameof(Hint));
        OnPropertyChanged(nameof(PeakDisplay));
    }

    internal void Poll(ISstvSessionService session, double filteredPeak)
    {
        var input = session.IsReceiving ? session.ActiveCaptureDevice : null;
        if (input?.Id != _deviceId) _zeros = 0;
        _deviceId = input?.Id;
        DeviceName = input?.Name;
        var raw = input is null ? 0 : session.RawInputPeakLevel;
        _zeros = input is null || raw > 0 ? 0 : Math.Min(QuietPolls, _zeros + 1);
        PeakPercent = input is null ? null : raw is > 0 and < 0.01 ? -1
            : (int)Math.Round(Math.Clamp(raw, 0, 1) * 100, MidpointRounding.AwayFromZero);

        // A brief gap between buffers should not replace a useful reading with a warning.
        var next = input is null ? "Input.Off"
            : _zeros == QuietPolls ? "Input.Silent"
            : _zeros > 0 ? "Input.Checking"
            : filteredPeak < 0.005 ? "Input.Filtered"
            : "Input.Present";
        if (next == _hint) return;
        _hint = next;
        OnPropertyChanged(nameof(Hint));
    }
}
