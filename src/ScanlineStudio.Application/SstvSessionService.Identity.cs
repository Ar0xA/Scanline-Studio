using ScanlineStudio.Abstractions.Sstv;

namespace ScanlineStudio.Application;

/// <summary>Immutable sender evidence for a single live picture. Conflicts persist across
/// later matches. A change replaces the snapshot, even when UI delivery is delayed.</summary>
public sealed record GuidedIdentity(long Sequence, long Capture, long Epoch)
{
    public string? Fsk { get; private init; }
    public string? Cw { get; private init; }
    public QsoCard? CwCard { get; private init; }
    public bool Conflict { get; private init; }
    public int Revision { get; private init; }

    // Outside the tail, a call can veto a pending reply but cannot identify this picture.
    internal GuidedIdentity CheckLateCall(string call)
    {
        var normalized = call.ToUpperInvariant();
        if (Conflict || !GuidedQso.IsCall(normalized) ||
            ((Fsk == null || Fsk == normalized) && (Cw == null || Cw == normalized))) return this;
        return this with { Conflict = true, Revision = Revision + 1 };
    }

    public GuidedIdentity WithId(string? call, string? cwText = null)
    {
        var normalized = call?.ToUpperInvariant();
        var parsed = cwText == null ? null : GuidedCw.Parse(cwText);
        normalized ??= parsed?.From;
        if (cwText == null && !GuidedQso.IsCall(normalized)) return this;
        var fsk = cwText == null ? normalized : Fsk;
        var cw = cwText != null && GuidedQso.IsCall(normalized) ? normalized : Cw;
        return this with
        {
            Fsk = fsk, Cw = cw, CwCard = cwText == null ? CwCard : parsed, Revision = Revision + 1,
            Conflict = Conflict || (Fsk != null && Fsk != fsk) || (Cw != null && Cw != cw) ||
                (cw != null && fsk != null && cw != fsk) || (parsed != null &&
                (parsed.From != normalized || (CwCard != null && CwCard != parsed))),
        };
    }
}

public sealed partial class SstvSessionService
{
    // Decoder callbacks own the sample window. The CW worker only updates the immutable
    // identity via CAS. Neither path waits for the dispatcher or changes ordinary ID routing.
    private GuidedIdentity? _identity;
    private int _lastRow;
    private int _identityRate;
    private long? _tailStart;
    private long _inputEpoch;
    private long _identityInputEpoch;

    public GuidedIdentity? CurrentGuidedIdentity
    {
        get
        {
            var id = Volatile.Read(ref _identity);
            return id != null && id.Capture == CaptureGeneration && id.Epoch == ReceptionSourceEpoch &&
                id.Sequence == CurrentReceptionSequence ? id : null;
        }
    }

    private void StartIdentity(SstvModeDefinition mode)
    {
        _tailStart = null;
        _identityInputEpoch = Interlocked.Read(ref _inputEpoch);
        _identityRate = _liveRate;
        _lastRow = mode.ImageHeight - RowsPerTransmissionLine(mode);
        Volatile.Write(ref _identity, IsLiveReceptionStart
            ? new GuidedIdentity(CurrentReceptionSequence, CaptureGeneration, ReceptionSourceEpoch) : null);
    }

    private void ObserveIdentityLine(DecodedImageUpdate update)
    {
        if (_inLivePush && _tailStart == null && update.Line >= _lastRow && CurrentGuidedIdentity != null)
            _tailStart = Interlocked.Read(ref _pushedSampleCount);
    }

    private void ObserveFsk(FskStationIdDecodedInfo info)
    {
        // An ordinary ID (including NR only) is channel activity even when the
        // decoder never locks a picture. Keep sender attribution independent.
        if (_inLivePush) Interlocked.Increment(ref _inputInterruptions);
        // A missed VIS leaves the previous sequence in place. Only accept calls in the
        // five seconds of live samples following the first completed image, never NR alone.
        if (info.Callsign == null || !_inLivePush || _tailStart is not { } start) return;
        var late = _identityInputEpoch != Interlocked.Read(ref _inputEpoch) || _liveRate != _identityRate ||
            Interlocked.Read(ref _pushedSampleCount) - start > 5L * _liveRate;
        RecordIdentity(info.ReceptionSequence, info.Callsign, null, late);
    }

    private void RecordIdentity(long sequence, string? call, string? cwText, bool lateFsk = false)
    {
        while (CurrentGuidedIdentity is { } current && current.Sequence == sequence)
        {
            var next = lateFsk && call != null ? current.CheckLateCall(call) : current.WithId(call, cwText);
            if (ReferenceEquals(Interlocked.CompareExchange(ref _identity, next, current), current)) return;
        }
    }
}
