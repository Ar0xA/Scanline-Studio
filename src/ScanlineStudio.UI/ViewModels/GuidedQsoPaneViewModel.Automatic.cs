using CommunityToolkit.Mvvm.Input;
using ScanlineStudio.Abstractions.Radio;
using ScanlineStudio.Abstractions.Sstv;
using ScanlineStudio.Application;

namespace ScanlineStudio.UI.ViewModels;

public sealed partial class GuidedQsoPaneViewModel
{
    private GuidedChannelWatch? _watch;
    private CancellationTokenSource? _automaticStop;
    private string? _waitKey;
    private string? _previewReport;
    private GuidedRig _previewRig;
    private string? _previewCall;
    private bool _missingRx;
    private bool _missingCat;
    private bool _missingId;
    public bool CanStartLive => !ReleaseUnconfirmed && (!PreviewAutomatic || !_missingRx && !_missingCat && !_missingId);
    public string AutoRequirements
    {
        get
        {
            var missing = new List<string>();
            if (_missingRx) missing.Add("RX · " + _strings.GetString("Panes.RxImage.AutoDetect"));
            if (_missingCat) missing.Add(T("AutoRig"));
            if (_missingId) missing.Add(T("AutoId"));
            return missing.Count == 0 ? T("AutoReady") : T("AutoNeeds", string.Join("  /  ", missing));
        }
    }

    public string DefaultPath => T("ChangeRsv", _previewReport ?? DefaultReport) + "  ·  " +
        string.Join(" → ", _strings.GetString("Options.Title"),
        _strings.GetString("Options.Tx.Tab"), _strings.GetString("Options.Tx.DefaultRst"));

    public string AutoInstructions => T("QueueHelp", _strings.GetString("RadioStatus.StopTx"));
    private long _armRevision;
    private long _firstSequence;
    public bool ManualSendStep => SendingStep && !Automatic;
    public bool Automatic => _watch != null;
    public bool PreviewAutomatic => _previewReport != null;
    public bool ShowAutoNotice => Automatic || PreviewAutomatic;
    public string AutoNotice => T(_waitKey ?? (PreviewAutomatic ? "AutoIntro" : "AutoActive"),
        _previewReport ?? DefaultReport);
    public string StartCallerLabel => T(PreviewAutomatic ? "AutoCq" : "StartCaller");
    public string StartResponderLabel => T(PreviewAutomatic ? "AutoAnswer" : "StartResponder");

    [RelayCommand]
    private Task PreviewAutoAsync() => RunAsync("PreviewAuto", CheckAutomaticAsync);

    [RelayCommand]
    private Task RefreshAutoAsync() => !PreviewAutomatic ? Task.CompletedTask : RunAsync("RefreshAuto", CheckAutomaticAsync);

    // This is a snapshot for the operator. Arm, review and the channel watch still
    // validate live conditions independently before any automatic transmission.
    private async Task CheckAutomaticAsync()
    {
        if (Touring || !Idle) return;
        var revision = _armRevision;
        await LoadSettingsAsync();
        if (_disposed || revision != _armRevision || ReleaseUnconfirmed) return;
        var id = await _session.GetStationIdTransmitOptionsAsync();
        if (_disposed || revision != _armRevision || ReleaseUnconfirmed) return;
        if (!GuidedQso.IsReport(DefaultReport))
        {
            Disarm();
            _problem = "InvalidReport";
            return;
        }
        _previewReport = DefaultReport;
        _previewRig = GuidedRig.Capture(_radio);
        _previewCall = _station.Callsign?.Trim().ToUpperInvariant();
        _missingRx = !_session.IsReceiving || _session.IsTransmitting || _session.IsAutoDetectPaused;
        _missingCat = _radio.ConnectionIdentity == null ||
            _previewRig is not { Connected: true, Backend: not "none", FrequencyHz: > 0, Mode: not null and not RadioMode.Unknown } ||
            !_radio.Capabilities.HasFlag(RadioCapabilities.PttControl | RadioCapabilities.SignalMeter);
        _missingId = !GuidedQso.IsCall(_previewCall) || !id.FskIdEnabled || id.SoundFileIdEnabled ||
            !id.Callsign.Trim().Equals(_previewCall, StringComparison.OrdinalIgnoreCase) ||
            StationIdCallsignNormalizer.Normalize(id.Callsign) != _previewCall;
    }

    private bool Arm(string station)
    {
        if (_previewCall != station || _previewReport != DefaultReport || _previewRig != GuidedRig.Capture(_radio))
        {
            Disarm();
            _problem = "RigChanged";
            return false;
        }
        _previewReport = null;
        _firstSequence = _session.CurrentReceptionSequence;
        _automaticStop = new CancellationTokenSource();
        _watch = new GuidedChannelWatch(_radio, _session, _automaticStop.Token);
        if (!_watch.CanContinue || !_session.IsReceiving || _session.IsTransmitting || _session.IsAutoDetectPaused)
        {
            Disarm();
            _problem = "AutoUnavailable";
            return false;
        }
        OnPropertyChanged(nameof(Automatic));
        return true;
    }

    [RelayCommand]
    internal void Disarm()
    {
        _armRevision++;
        if (!ShowAutoNotice) return;
        Action(_log, "Disarm");
        var stop = _automaticStop;
        _automaticStop = null;
        _watch?.Dispose();
        _watch = null;
        _waitKey = _previewReport = null;
        stop?.Cancel();
        stop?.Dispose();
        Revoke();
        if (!_disposed) Refresh();
    }

    private void SetWait(string? key)
    {
        if (_waitKey == key) return;
        _waitKey = key;
        OnPropertyChanged(nameof(AutoNotice));
    }

    private bool SameChannel(GuidedPicture picture) =>
        _watch is { } watch && picture.Entry is { } entry &&
        (entry.FrequencyHz == watch.Rig.FrequencyHz || entry.FrequencyHz == null && picture.Sequence > _firstSequence) &&
        (entry.RigMode == watch.Rig.Mode || entry.RigMode == null && picture.Sequence > _firstSequence);

    private bool ValidIncoming() => _pendingReply == null ||
        (SameChannel(_pendingReply.Picture) && Inbox.Eligible(_pendingReply.Picture) && !_pendingReply.Picture.Conflict &&
         ReferenceEquals(_pendingReply.Evidence, _session.CurrentGuidedIdentity) &&
         _pendingReply.Picture.Fsk == _exchange?.Peer &&
         _pendingReply.Picture.Sequence == _session.CurrentReceptionSequence);

    // FSK-ID supplies a sender, never a turn or an RSV. Only the operator's classification
    // of an incoming picture (or their explicit Start CQ) queues one transmission.
    private async Task QueueAutomaticAsync()
    {
        if (_watch is not { } watch) return;
        if (!SendingStep || !CanReview || !watch.CanContinue || !ValidIncoming())
        {
            Disarm();
            _problem ??= "AutoUnavailable";
            return;
        }
        var pending = _pendingReply?.Picture;
        void CheckSender(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
        {
            if (_watch == watch && !ValidIncoming())
            {
                Disarm();
                _problem = "Conflict";
            }
        }
        if (pending != null) pending.PropertyChanged += CheckSender;
        try
        {
            watch.BeginTurn(_pendingReply?.Evidence);
            SetWait("AutoUnknown");
            Refresh();
            await ReviewCoreAsync(watch);
            if (_watch != watch) return;
            if (!CanSend || _approval?.Rig != watch.Rig)
            {
                Disarm();
                _problem ??= "AutoUnavailable";
                return;
            }
            while (_watch == watch)
            {
                var status = watch.Status;
                if (status == GuidedChannelState.Invalid || !CanSend || !ValidIncoming())
                {
                    Disarm();
                    _problem = "AutoUnavailable";
                    return;
                }
                if (status == GuidedChannelState.Ready)
                {
                    SetWait("AutoSending");
                    await SendCoreAsync();
                    if (_watch != watch) return;
                    if (Completed || _problem != null || SendingStep) Disarm();
                    else SetWait(null);
                    return;
                }
                SetWait(status switch
                {
                    GuidedChannelState.Busy => "AutoBusy",
                    GuidedChannelState.Listening => "AutoQuiet",
                    _ => "AutoUnknown",
                });
                await Task.Delay(150, watch.Cancellation);
            }
        }
        catch (OperationCanceledException) when (watch.Cancellation.IsCancellationRequested)
        {
            // Disarm has already revoked this turn. Never retry a stopped transmission.
        }
        finally
        {
            if (pending != null) pending.PropertyChanged -= CheckSender;
        }
    }
}
