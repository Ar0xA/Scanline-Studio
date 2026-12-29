using CommunityToolkit.Mvvm.Input;
using ScanlineStudio.Application;

namespace ScanlineStudio.UI.ViewModels;

public sealed partial class GuidedQsoPaneViewModel
{
    private GuidedChannelWatch? _watch;
    private CancellationTokenSource? _automaticStop;
    private string? _waitKey;
    private string? _previewReport;
    private GuidedRig _previewRig;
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
    private Task PreviewAutoAsync() => RunAsync("PreviewAuto", async () =>
    {
        if (Touring || !Idle || PreviewAutomatic) return;
        var revision = _armRevision;
        await LoadSettingsAsync();
        if (_disposed || revision != _armRevision) return;
        if (!GuidedQso.IsReport(DefaultReport))
        {
            _problem = "InvalidReport";
            return;
        }
        _previewReport = DefaultReport;
        _previewRig = GuidedRig.Capture(_radio);
        Refresh();
    });

    private bool Arm()
    {
        if (_previewReport != DefaultReport || _previewRig != GuidedRig.Capture(_radio))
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
            watch.BeginTurn();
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
            var start = TimeProvider.System.GetTimestamp();
            while (_watch == watch)
            {
                var status = watch.Status;
                if (status == GuidedChannelState.Invalid || !CanSend || !ValidIncoming() ||
                    TimeProvider.System.GetElapsedTime(start) > TimeSpan.FromMinutes(2))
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
