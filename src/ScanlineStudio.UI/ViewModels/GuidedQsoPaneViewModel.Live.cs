using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ScanlineStudio.Abstractions.Imaging;
using ScanlineStudio.Abstractions.Radio;
using ScanlineStudio.Abstractions.Sstv;
using ScanlineStudio.Application;

namespace ScanlineStudio.UI.ViewModels;

public sealed partial class GuidedQsoPaneViewModel
{
    private readonly IImageFileLoader _loader;
    private readonly IRadioSessionService _radio;
    private readonly Func<IGuidedTransmission, Task<bool>> _send;
    internal Func<ReplyContact, Task<bool>>? OpenLog { get; set; }
    internal Func<string>? Keying { get; set; }

    private SstvModeDefinition? _mode;
    private IImageSource? _rendered;
    private IGuidedTransmission? _approval;
    private QsoCard? _approvedCard;
    private GuidedPicture? _loaded;
    private ReceiveHistoryEntry? _primary;
    private ReplyContact? _draft;
    private DateTimeOffset _started;
    private DateTimeOffset _reportSentAt;
    private bool _logOpened;
    private bool _sending;
    private long _revision;
    private bool _senderEdited;
    private QsoCard? _appliedCw;
    private ReceiveHistoryEntry? _shown;

    // Keep only the immediately preceding receive step until its reply is sent.
    private sealed record PendingReply(GuidedPicture Picture, GuidedQso Before, SstvModeDefinition? Mode,
        ReceiveHistoryEntry? Primary, DateTimeOffset Started, GuidedIdentity? Evidence, QsoCard Accepted);
    private PendingReply? _pendingReply;

    [ObservableProperty] private bool _live;
    [ObservableProperty] private SstvModeDefinition? _callingMode;
    [ObservableProperty] private GuidedPicture? _selectedPicture;
    [ObservableProperty] private string _senderCall = "";
    [ObservableProperty] private string _theirReport = "";
    [ObservableProperty] private string _echo = "";
    [ObservableProperty] private bool _confirmedR;
    [ObservableProperty] private bool _stationIds;

    public IReadOnlyList<SstvModeDefinition> Modes => _session.AvailableModes;
    public bool PracticeStep => !Live && Active && !Completed;
    public bool Listening => Live && _exchange is { OurTurn: false } && !Completed;
    public bool SendingStep => Live && _exchange is { OurTurn: true };
    public bool CanChangePicture => !ReleaseUnconfirmed && SendingStep && _pendingReply != null;
    public bool Reading => Listening && _loaded != null && _loaded == SelectedPicture;
    public bool ReadReport => Reading && Turn is QsoTurn.Report or QsoTurn.ConfirmAndReport;
    public bool ReadAck => Reading && Turn is QsoTurn.ConfirmAndReport or QsoTurn.ConfirmAndClose;
    public bool ShowStationChoice => Live && ShowReplyId;
    public bool CanReview => !ReplyConflict && !ReleaseUnconfirmed && SendingStep && _rendered != null && _mode != null;
    public bool CanSend => CanReview && _approval != null;
    public bool CanLog => Live && Completed && !_logOpened && _primary != null;
    public bool ShowBuiltin => Active && _exchange!.OurTurn && (_layout == null || _problem == "IncompleteLayout");
    public string IncomingCaption => !Live || _shown == null ? T("Incoming")
        : T("Signal", _shown.ModeId, SnrDisplay.Format(_strings, _shown.SnrDb));
    private string DefaultReport => _station.DefaultRst ?? OperatorSettings.DefaultRstFallback;
    public bool CanUseDefault => Live && NeedsReport && GuidedQso.IsReport(DefaultReport);
    public bool MatchesDefault => CanUseDefault && Report == DefaultReport;
    public string DefaultLabel => T(MatchesDefault ? "MatchesDefault" : "Default", DefaultReport);
    public string Status => Live ? T("Live", _mode?.DisplayName ?? "—") : T(Idle ? "Choose" : "Offline");
    public string AcceptLabel => Automatic && !ManualPicture && Turn != QsoTurn.Final73
        ? Turn == QsoTurn.Cq ? T("AutoAcceptCq") + " · " + SenderCall : T("AutoAccept", _exchange?.Station ?? "")
        : Turn != QsoTurn.Cq ? T("ForMe", _exchange?.Station ?? "")
        : GuidedQso.IsCall(SenderCall.Trim()) ? T("ConfirmCqFrom", SenderCall.Trim().ToUpperInvariant()) : T("AcceptCq");
    public string SendLabel => Turn == QsoTurn.Cq ? T("SendCq") : T("SendTo", _exchange?.Peer ?? "—");
    public string? ReviewSummary
    {
        get
        {
            if (_approval is not { } tx) return null;
            var id = tx.Identification;
            var ids = new List<string>();
            if (id.FskIdEnabled)
            {
                ids.Add(T("Fsk") + " " + id.Callsign);
                if (!string.IsNullOrEmpty(id.NrRstText)) ids.Add(T("ConfiguredNr", id.NrRstText));
            }
            if (id.CwEnabled) ids.Add(T("Cw") + " " + id.CwResolvedText);
            var mode = tx.Mode.DisplayName;
            if (tx.Rig is { FrequencyHz: > 0, Mode: { } modulation })
                mode += " · " + _strings.GetString("Panes.RxImage.LatchedFrequencyWithModeFormat",
                    tx.Rig.FrequencyHz.Value / 1_000_000m, modulation);
            return T("ReviewSummary", mode, Math.Ceiling(tx.Duration.TotalSeconds),
                ids.Count == 0 ? T("PictureOnly") : string.Join(" · ", ids), Keying?.Invoke() ?? "—");
        }
    }

    private int Width => _mode?.ImageWidth ?? 320;
    private int Height => _mode?.ImageHeight ?? 256;

    [RelayCommand]
    private Task StartLiveAsync(string role) => RunAsync("StartLive", async () =>
    {
        if (Touring || !Idle || !CanStartLive || role is not ("Caller" or "Responder")) return;
        var revision = _armRevision;
        var auto = PreviewAutomatic;
        await LoadSettingsAsync();
        if (_disposed || revision != _armRevision) return;
        var station = _station.Callsign?.Trim().ToUpperInvariant();
        if (station == null || !GuidedQso.IsCall(station))
        {
            _problem = "SetCall";
            return;
        }
        var caller = role == "Caller";
        if (caller && CallingMode == null)
        {
            _problem = "SelectMode";
            return;
        }
        if (auto && !Arm(station)) return;
        Inbox.Prune();
        Live = true;
        _started = default;
        _mode = caller ? CallingMode : null;
        _exchange = GuidedQso.Start(station, caller);
        Report = "";
        await PrepareAsync();
        if (caller && auto) await QueueAutomaticAsync();
    });

    partial void OnSelectedPictureChanged(GuidedPicture? value)
    {
        if (value == _pendingPicture) _pendingPicture = null;
        if (!Listening) return;
        ClearReading();
        Incoming = null;
        _shown = null;
        _problem = null;
        Refresh();
    }

    private QsoCard? CwOffer =>
        !Automatic && ReadReport && _loaded is { Conflict: false, CwCard: { Report: not null } card } picture &&
        Inbox.Eligible(picture) && _exchange?.Accept(card) != null &&
        card.From.Equals(SenderCall.Trim(), StringComparison.OrdinalIgnoreCase) ? card : null;

    public bool CanUseCw => !NeedsCorrection && string.IsNullOrWhiteSpace(TheirReport) && CwOffer != null;
    public string CwOfferLabel => T("UseCw", CwOffer?.Report ?? "—");

    partial void OnSenderCallChanged(string value)
    {
        _senderEdited = true;
        if (!_suggesting && Reading && (_ocrSender ?? _loaded?.Suggested ?? _hint?.Sender) is { } previous &&
            !value.Trim().Equals(previous, StringComparison.OrdinalIgnoreCase))
        {
            if (Automatic) Disarm();
            if (_ocrReport != null) TheirReport = "";
            if (_hint?.OtherContact != true) _hint = null;
        }
        PictureFieldEdited();
        _ocrSender = null;
        CheckCwOffer();
    }

    partial void OnTheirReportChanged(string value)
    {
        _appliedCw = null;
        PictureFieldEdited();
        _ocrReport = null;
        OnPropertyChanged(nameof(CanUseCw));
    }

    private void CheckCwOffer()
    {
        if (_appliedCw != null && _appliedCw != CwOffer) TheirReport = "";
        OnPropertyChanged(nameof(CwOfferLabel));
        OnPropertyChanged(nameof(CanUseCw));
    }

    [RelayCommand]
    private void UseCw()
    {
        if (_disposed || Busy || !CanUseCw || CwOffer is not { Report: { } report } card) return;
        Action(_log, "UseCw");
        TheirReport = report;
        _appliedCw = card;
    }

    private void UpdateSuggestion(object? sender, PropertyChangedEventArgs args)
    {
        if (_loaded == null || sender != _loaded) return;
        CheckCwOffer();
        _correcting = false;
        var suggested = _loaded.Suggested ?? "";
        var changed = suggested.Length != 0 && (_hint?.DisagreesWith(suggested) == true ||
            SenderCall.Length != 0 && !SenderCall.Trim().Equals(suggested, StringComparison.OrdinalIgnoreCase));
        var contraryCw = _loaded.CwCard is { } cw &&
            (_exchange?.Accept(cw) == null || _ocrReport != null && cw.Report != _ocrReport);
        if (_loaded.Conflict || suggested.Length != 0)
        {
            if (Automatic && (_ocrSender != null || _ocrReport != null || changed || _loaded.Conflict || OtherContact)) Disarm();
            if (suggested.Length > 0) _hint = _hint?.WithDecodedSender(suggested);
            if (_hint?.OtherContact != true && (changed || contraryCw || !CanScan(_loaded))) StopOcr();
            if (_loaded.Conflict || changed) ClearOcrValues();
            else if (contraryCw && _ocrReport != null) TheirReport = "";
            if (!_senderEdited) SuggestSender(changed ? "" : suggested);
            Refresh();
        }
        if (_loaded.Conflict || changed || contraryCw)
        {
            _problem = "Conflict";
            OnPropertyChanged(nameof(Problem));
            OnPropertyChanged(nameof(FooterProblem));
        }
    }

    private void ClearReading()
    {
        if (_loaded != null) _loaded.PropertyChanged -= UpdateSuggestion;
        _loaded = null;
        _correcting = false;
        StopOcr();
        SenderCall = TheirReport = Echo = "";
        ConfirmedR = false;
    }

    [RelayCommand]
    private Task LoadPictureAsync() => !CanLoadPicture ? Task.CompletedTask : RunAsync("LoadPicture", async () =>
    {
        if (!Listening) return;
        var picture = SelectedPicture;
        ClearReading();
        Incoming = null;
        _shown = null;
        if (picture?.Entry == null || !Inbox.Eligible(picture))
        {
            Inbox.Prune();
            _problem = "ChoosePicture";
            return;
        }
        var image = await _loader.LoadOriginalAsync(picture.Entry.FilePath);
        if (_disposed || SelectedPicture != picture) return;
        if (!Inbox.Eligible(picture))
        {
            Inbox.Prune();
            _problem = "ChoosePicture";
            return;
        }
        Incoming = _rx.Blit(image);
        _inset = image;
        _shown = picture.Entry;
        RefreshIdentity(picture);
        _loaded = picture;
        _loaded.PropertyChanged += UpdateSuggestion;
        SuggestSender(picture.Suggested ?? "");
        if (Automatic && (picture.Conflict || OtherContact)) Disarm();
        if (picture.Conflict) _problem = "Conflict";
        else if (picture.CwCard == null && CanScan(picture) && _ocr != null && _exchange != null)
            _ = ScanAsync(_ocr, picture, image, _exchange);
    });

    [RelayCommand]
    private Task AcceptPictureAsync() => RunAsync("AcceptPicture", async () =>
    {
        if (!CanAcceptPicture || _exchange is not { } q || _loaded is not { Entry: { } entry } picture) return;
        if (!Inbox.Eligible(picture))
        {
            ClearReading();
            Inbox.Prune();
            _problem = "ChoosePicture";
            return;
        }
        if (RefreshIdentity(picture) || !CanAcceptPicture) return;
        if (_appliedCw != null && _appliedCw != CwOffer)
        {
            TheirReport = "";
            _problem = "Conflict";
            return;
        }
        var sender = SenderCall.Trim().ToUpperInvariant();
        var report = ReadReport ? TheirReport.Trim() : null;
        var echo = ReadAck && !string.IsNullOrWhiteSpace(Echo) ? Echo.Trim() : null;
        var card = new QsoCard(q.Turn, sender, q.Turn == QsoTurn.Cq ? null : q.Station, report,
            ReadAck && ConfirmedR, echo);
        if (q.Accept(card) is not { } accepted)
        {
            _problem = !GuidedQso.IsCall(sender) || sender == q.Station || (q.Peer != null && sender != q.Peer)
                ? "CheckSender" : ReadReport && !GuidedQso.IsReport(report) ? "InvalidReport" : "CheckAck";
            return;
        }
        var mode = Modes.FirstOrDefault(m => m.Id == entry.ModeId);
        if (mode == null)
        {
            _problem = "SelectMode";
            return;
        }
        if (Automatic && picture.CwCard is { } cw && Contradicts(cw, card))
        {
            Disarm();
            _problem = "Conflict";
            return;
        }
        if (Automatic && !SameChannel(picture))
        {
            Disarm();
            _problem = "RigChanged";
            return;
        }
        if (Automatic && picture.Fsk == null && !picture.Conflict) Disarm();
        // Pin the exact evidence the operator saw before any asynchronous rendering.
        var evidence = picture.Evidence;
        if (Automatic && (evidence == null || !ReferenceEquals(evidence, _session.CurrentGuidedIdentity) ||
            picture.Conflict || picture.Fsk != sender || picture.Sequence != _session.CurrentReceptionSequence))
        {
            Disarm();
            _problem = "Conflict";
            return;
        }
        SetPendingReply(new(picture, q, _mode, _primary, _started, evidence, card));
        if (q.Turn == QsoTurn.Cq) _started = entry.ReceivedAt;
        if (ReadReport) _primary = entry;
        _mode ??= mode;
        _exchange = accepted;
        // Each role gives one report. Seed it once, never on refresh, retry or review.
        if ((Automatic || _profile.PrefillReport) && CanUseDefault && Report.Length == 0) Report = DefaultReport;
        ClearReading();
        SelectedPicture = null;
        if (Completed) ConsumePicture();
        await PrepareAsync();
        if (Completed) Disarm();
        else await QueueAutomaticAsync();
    });

    private void ConsumePicture(long cutoff = 0)
    {
        var sequence = Math.Max(cutoff, _pendingReply?.Picture.Sequence ?? 0);
        SetPendingReply(null);
        if (sequence > 0) Inbox.AdvancePast(sequence);
    }

    [RelayCommand]
    private Task ChangePictureAsync() => RunAsync("ChangePicture", async () =>
    {
        if (!CanChangePicture || _pendingReply is not { } pending) return;
        SetPendingReply(null);
        _exchange = pending.Before;
        _mode = pending.Mode;
        _primary = pending.Primary;
        _started = pending.Started;
        Report = _exchange.Sent ?? "";
        _inset = null;
        Incoming = null;
        _shown = null;
        ClearReading();
        Inbox.Prune();
        SelectedPicture = Inbox.Eligible(pending.Picture) ? pending.Picture : null;
        await PrepareAsync();
    });

    internal void OnRadioChanged(RadioState state)
    {
        if (_disposed) return;
        if (_watch is { CanContinue: false })
        {
            Disarm();
            RadioChanged();
            return;
        }
        if (_approval is not { } tx) return;
        if (tx.Rig.FrequencyHz != state.FrequencyHz || tx.Rig.Mode != state.Mode ||
            tx.Rig != GuidedRig.Capture(_radio)) RadioChanged();
    }

    private void RadioChanged()
    {
        Revoke();
        _problem = "RigChanged";
        OnPropertyChanged(nameof(Problem));
        OnPropertyChanged(nameof(FooterProblem));
    }

    internal void StationSettingsChanged()
    {
        Disarm();
        if (Live && !_disposed) Revoke();
    }

    private void Revoke()
    {
        _revision++;
        _approvedCard = null;
        _approval = null;
        OnPropertyChanged(nameof(CanSend));
        OnPropertyChanged(nameof(ReviewSummary));
    }

    partial void OnReplyIdIndexChanged(int value) => Revoke();
    partial void OnStationIdsChanged(bool value) => Revoke();

    [RelayCommand]
    private void UseDefault()
    {
        if (_disposed || Busy || !CanUseDefault) return;
        Action(_log, "UseDefault");
        Report = DefaultReport;
    }

    [RelayCommand]
    private void UseBuiltIn()
    {
        if (_disposed || Busy || !ShowBuiltin || Turn == null) return;
        Action(_log, "UseBuiltIn");
        _layout = QsoCardLayout.BuiltIn(Turn.Value);
        Render();
    }

    private GuidedIdentification Identification => Automatic ? GuidedIdentification.Fsk : _exchange!.IsCaller || StationIds
        ? GuidedIdentification.Station : (GuidedIdentification)ReplyIdIndex;

    [RelayCommand]
    private Task ReviewAsync() => RunAsync("Review", () => ReviewCoreAsync(null));

    private async Task ReviewCoreAsync(GuidedChannelWatch? watch)
    {
        Revoke();
        if (!ReplyStillValid() || !CanReview || _exchange is not { } q || _mode == null || _rendered == null ||
            q.Prepare(Report) is not { } card) return;
        var image = _rendered;
        var choice = Identification;
        var revision = _revision;
        var tx = await _session.ReviewGuidedAsync(_mode, image, q.Station, choice, watch, watch?.Cancellation ?? default);
        if (_disposed || !ReplyStillValid() || revision != _revision || _exchange != q || _rendered != image || choice != Identification || q.Prepare(Report) != card) return;
        if (tx == null)
        {
            _problem = "CheckId";
            return;
        }
        if (tx.Rig != GuidedRig.Capture(_radio))
        {
            RadioChanged();
            return;
        }
        Outgoing = _tx.Blit(tx.Image);
        _approvedCard = card;
        _approval = tx;
    }

    [RelayCommand]
    private Task SendAsync() => !CanSend ? Task.CompletedTask : RunAsync("Send", SendCoreAsync);

    private async Task SendCoreAsync()
    {
        if (!ReplyStillValid() || _exchange is not { } q || _approval is not { } approved || _approvedCard is not { } card ||
            card != q.Prepare(Report)) return;
        if (approved.Rig != GuidedRig.Capture(_radio))
        {
            RadioChanged();
            return;
        }
        Revoke();
        var attemptStarted = _clock.GetUtcNow();
        _sending = true;
        try
        {
            if (!await _send(approved))
            {
                if (q.Prepare(Report) != card) Render();
                _problem = "Unsent";
                return;
            }
        }
        finally
        {
            _sending = false;
        }
        if (_disposed || _exchange != q) return;
        // A stopped or rejected CQ never starts a contact, even across UTC midnight.
        if (card.Turn == QsoTurn.Cq) _started = attemptStarted;
        if (card.Report != null) _reportSentAt = _clock.GetUtcNow();
        // RX may have acquired the reply before this dispatcher continuation ran.
        ConsumePicture(approved.ReceptionCutoff);
        Sent(q, card);
        if (card.Turn == QsoTurn.ConfirmAndClose) Disarm();
        await PrepareAsync();
    }

    [RelayCommand]
    private Task ReviewLogAsync() => RunAsync("ReviewLog", async () =>
    {
        if (!CanLog || OpenLog == null || _primary == null ||
            _exchange is not { Peer: { } peer, Received: { } received, Sent: { } sent }) return;
        if (_draft == null)
        {
            var reception = new ContactReception();
            reception.Record(_primary);
            reception.ReceiveReport(received);
            _draft = new(reception, peer, null, null, null, _primary.ModeId, _started, _primary.FrequencyHz, _primary.RigMode);
            reception.Complete(new(_draft, sent, _reportSentAt));
        }
        _logOpened = await OpenLog(_draft);
    });

    private void ResetLive()
    {
        Disarm();
        ConsumePicture();
        _pendingPicture = null;
        Live = false;
        StationIds = false;
        _mode = null;
        _rendered = null;
        _primary = null;
        _shown = null;
        _draft = null;
        _logOpened = false;
        ClearReading();
        SelectedPicture = null;
        Revoke();
    }
}
