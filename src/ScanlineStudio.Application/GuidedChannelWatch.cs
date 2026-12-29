using ScanlineStudio.Abstractions.Radio;

namespace ScanlineStudio.Application;

public enum GuidedChannelState { Unknown, Busy, Listening, Ready, Invalid }

/// <summary>One operator-armed contact. The S-meter is a conservative activity veto, never proof
/// that a frequency is vacant. CAT callbacks run synchronously on the publisher thread and only
/// update a bounded snapshot under the gate. No dispatch, I/O or callbacks into the radio there.
/// The UI samples the latest status. A missed busy indication still resets the quiet interval.</summary>
public sealed class GuidedChannelWatch : IDisposable
{
    internal static readonly TimeSpan Gap = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan Quiet = TimeSpan.FromSeconds(5);
    private readonly object _gate = new();
    private readonly IRadioSessionService _radio;
    private readonly ISstvSessionService _session;
    private readonly TimeProvider _clock;
    private readonly IDisposable _states;
    private readonly IDisposable _connections;
    private readonly long _epoch;
    private readonly long _started;
    private long _sequence;
    private GuidedIdentity? _approvedSender;
    private long _turn;
    private long _turnStarted;
    private static readonly TimeSpan TurnLimit = TimeSpan.FromMinutes(2);
    private long _lastInput;
    private long? _interruptions;
    private long? Interruptions => _session is SstvSessionService service ? service.InputInterruptions : 0;
    private long? _inputAt;
    private long Input => (_session as SstvSessionService)?.LiveInputTimestamp ?? 0;
    // A delayed CAT callback must not make old decoder input appear fresh.
    private bool FreshInput(long now) => _session is not SstvSessionService service ||
        (_inputAt is { } at && _clock.GetElapsedTime(at, now) <= Gap &&
         service.InputClock.GetElapsedTime(_lastInput) <= Gap);
    private long _capture;
    private long? _controlRevision;
    private RadioState? _accepted;
    private long _receipt;
    private long? _quietSince;
    private DateTimeOffset _after;
    private DateTimeOffset _observed;
    private DateTimeOffset _first;
    private long? _sealed;
    private bool _invalid;
    private bool _busy;
    private bool _waiting;
    private bool _disposed;

    internal object? Connection { get; }
    public GuidedRig Rig { get; }
    public CancellationToken Cancellation { get; }

    public GuidedChannelWatch(IRadioSessionService radio, ISstvSessionService session, CancellationToken cancellation)
        : this(radio, session, TimeProvider.System, cancellation) { }

    internal GuidedChannelWatch(IRadioSessionService radio, ISstvSessionService session, TimeProvider clock, CancellationToken cancellation)
    {
        _radio = radio;
        _session = session;
        _clock = clock;
        _started = clock.GetTimestamp();
        Cancellation = cancellation;
        Connection = radio.ConnectionIdentity;
        Rig = GuidedRig.Capture(radio);
        _epoch = session.ReceptionSourceEpoch;
        _connections = radio.ConnectionEvents.Subscribe(_ => Invalidate(), _ => Invalidate(), Invalidate);
        _states = radio.StateChanges.Subscribe(Observe, _ => Invalidate(), Invalidate);
    }

    private long Capture => (_session as SstvSessionService)?.CaptureGeneration ?? 0;

    private void Invalidate()
    {
        lock (_gate) _invalid = true;
    }

    public bool CanContinue
    {
        get
        {
            if (Cancellation.IsCancellationRequested || Connection == null || Connection != _radio.ConnectionIdentity ||
                Rig is not { Connected: true, FrequencyHz: > 0, Mode: not null and not RadioMode.Unknown }
                || Rig.Backend == "none" || Rig != GuidedRig.Capture(_radio) || _session.ReceptionSourceEpoch != _epoch ||
                !_radio.Capabilities.HasFlag(RadioCapabilities.PttControl | RadioCapabilities.SignalMeter) ||
                _clock.GetElapsedTime(_started) > TimeSpan.FromMinutes(30)) return false;
            lock (_gate) return !_invalid;
        }
    }

    public void BeginTurn(GuidedIdentity? approvedSender = null)
    {
        var sequence = _session.CurrentReceptionSequence;
        var capture = Capture;
        lock (_gate)
        {
            if (_waiting || _invalid) throw new InvalidOperationException("Automatic transmission is unavailable.");
            _turn++;
            _turnStarted = _clock.GetTimestamp();
            _lastInput = Input;
            _interruptions = Interruptions;
            _inputAt = null;
            _sequence = sequence;
            _approvedSender = approvedSender;
            _capture = capture;
            _controlRevision = _radio.LastKnownState?.ControlRevision;
            _accepted = null;
            _after = _clock.GetUtcNow();
            _observed = default;
            _quietSince = _sealed = null;
            _busy = false;
            _waiting = true;
        }
    }

    private void Observe(RadioState state)
    {
        lock (_gate)
        {
            if (state.FrequencyHz != Rig.FrequencyHz || state.Mode != Rig.Mode) _invalid = true;
            if (!_waiting || _invalid) return;
            if (state.ControlRevision != _controlRevision)
            {
                _invalid = true;
                return;
            }
            var at = state.ObservedAt;
            var now = _clock.GetTimestamp();
            var age = _clock.GetUtcNow() - at;
            var gap = at - _observed;
            if (at <= _after || gap <= TimeSpan.Zero || age < TimeSpan.Zero || age > Gap ||
                gap > Gap || _clock.GetElapsedTime(_receipt, now) > Gap)
            {
                _quietSince = null;
                if (_sealed != null) _invalid = true;
                if (at <= _after || gap <= TimeSpan.Zero || age < TimeSpan.Zero || age > Gap) return;
            }
            var input = Input;
            var interruptions = Interruptions;
            if (_interruptions != interruptions)
            {
                _quietSince = null;
                _inputAt = null;
                if (_sealed != null) _invalid = true;
                _interruptions = interruptions;
            }
            if (input != _lastInput)
            {
                _lastInput = input;
                _inputAt = now;
            }
            _accepted = state;
            _observed = at;
            _receipt = now;
            _busy = state.IsTransmitting || state.SignalStrengthDb > -42;
            if (_busy || state.SignalStrengthDb is null or < -60 ||
                (_sealed == null && !FreshInput(now)))
            {
                _quietSince = null;
                if (_sealed != null) _invalid = true;
            }
            else if (_quietSince == null)
            {
                _quietSince = now;
                _first = at;
            }
        }
    }

    public GuidedChannelState Status => Check(paused: false, seal: false, generation: null);

    private GuidedChannelState Check(bool paused, bool seal, long? generation)
    {
        if (!CanContinue || _session.IsReceiving == paused || _session.IsAutoDetectPaused ||
            Capture != _capture || _session.CurrentReceptionSequence != _sequence) return GuidedChannelState.Invalid;
        var decoding = _session.ActiveReceiveMode != null;
        var latest = _radio.LastKnownState;
        lock (_gate)
        {
            if (_approvedSender != null && !ReferenceEquals(_approvedSender, _session.CurrentGuidedIdentity))
                return GuidedChannelState.Invalid;
            if (_invalid || _interruptions == null || !_waiting || (generation != null && generation != _turn) ||
                _clock.GetElapsedTime(_turnStarted) >= TurnLimit) return GuidedChannelState.Invalid;
            if (_interruptions != Interruptions)
            {
                _quietSince = null;
                return paused ? GuidedChannelState.Invalid : GuidedChannelState.Unknown;
            }
            if (decoding)
            {
                _quietSince = null;
                return GuidedChannelState.Busy;
            }
            var age = _clock.GetUtcNow() - _observed;
            if (age < TimeSpan.Zero || age > Gap || _clock.GetElapsedTime(_receipt) > Gap ||
                latest?.ObservedAt != _observed) return GuidedChannelState.Unknown;
            if (_busy || latest.Value.IsTransmitting || latest.Value.SignalStrengthDb > -42)
            {
                _quietSince = null;
                return GuidedChannelState.Busy;
            }
            if (latest != _accepted || latest.Value.SignalStrengthDb is null or < -60 ||
                (!paused && !FreshInput(_clock.GetTimestamp())))
            {
                _quietSince = null;
                return GuidedChannelState.Unknown;
            }
            if (_quietSince is not { } since) return GuidedChannelState.Unknown;
            if (_observed - _first < Quiet || _clock.GetElapsedTime(since) < Quiet) return GuidedChannelState.Listening;
            if (seal)
            {
                if (_sealed != null) return GuidedChannelState.Invalid;
                _sealed = _clock.GetTimestamp();
            }
            if (paused)
            {
                if (_sealed is not { } stamp || _clock.GetElapsedTime(stamp) > Gap) return GuidedChannelState.Invalid;
                _waiting = false;
            }
            return GuidedChannelState.Ready;
        }
    }

    internal Permit? CurrentPermit()
    {
        lock (_gate) return _waiting && !_invalid ? new Permit(this, _turn) : null;
    }

    internal sealed class Permit(GuidedChannelWatch owner, long generation)
    {
        public CancellationToken Cancellation => owner.Cancellation;
        public object? Connection => owner.Connection;

        public void RequireClear(SstvSessionService session, IRadioSessionService radio, bool paused)
        {
            if (session != owner._session || radio != owner._radio ||
                owner.Check(paused, seal: !paused, generation) != GuidedChannelState.Ready)
                throw new InvalidOperationException("Automatic TX lost its quiet channel or live capture.");
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = _invalid = true;
        }
        _states.Dispose();
        _connections.Dispose();
    }
}
