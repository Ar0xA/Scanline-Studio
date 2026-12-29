namespace ScanlineStudio.Abstractions.Radio;

/// <summary>See spec/02-radio-layer.md. The single facade <c>ScanlineStudio.Application</c> talks to regardless
/// of which backend (spec/03-cat-layer.md) is active — including "no radio" (<see cref="NoneConnectionSpec"/>),
/// a first-class, fully supported case.
///
/// <b>Concurrency/scheduler contract</b> (CLAUDE.md requires every cross-thread stream state its
/// scheduler and slow-subscriber behavior; settled after an auditor design-review pass — see
/// spec/14-roadmap.md's "rigctld client" entry):
/// <list type="bullet">
/// <item><see cref="LastKnownState"/> and <see cref="StateChanges"/> never race: the reference
/// implementation backs both with the same <c>BehaviorSubject&lt;RadioState?&gt;</c> — its current
/// value *is* <see cref="LastKnownState"/> — rather than a plain field updated separately from a
/// <c>Subject</c>, which would otherwise let a subscriber that reads the property then subscribes see a
/// duplicate, or the reverse ordering miss one.</item>
/// <item>Both streams push synchronously to subscribers from whichever thread produced the value — no
/// buffering, no scheduler marshaling. <see cref="StateChanges"/> always fires from the internal poll
/// loop's background thread. <see cref="ConnectionEvents"/> fires from <em>either</em> the caller's own
/// thread (<see cref="ConnectAsync"/>/<see cref="DisconnectAsync"/> emit <c>Connecting</c>/
/// <c>Connected</c>/<c>Disconnected</c> synchronously) or the poll loop's background thread
/// (<c>Reconnecting</c>/<c>Failed</c>, emitted when a transport-level failure trips backoff — see
/// <see cref="IRadioProtocol"/>/spec/04-rigctld.md's error taxonomy: a protocol-level error alone never
/// produces one of these). <c>Connected</c> specifically can fire from EITHER thread: once,
/// synchronously, from <see cref="ConnectAsync"/> itself the instant a backend resolves (before any
/// real I/O — see <see cref="RigId"/>'s own doc comment on why resolution alone proves nothing about
/// reachability), and again, from the poll loop's background thread, the first time a poll genuinely
/// confirms the connection (see <see cref="IsGenuinelyConnected"/>) — including after a real recovery
/// from <c>Reconnecting</c>/<c>Failed</c>, which otherwise publishes nothing on its own. A slow
/// subscriber on either stream stalls the poll loop's own cadence
/// (acceptable at a 250ms default interval — unlike a real-time audio callback, this is low-consequence
/// — see <c>ScanlineStudio.Abstractions.Audio.IAudioEngine</c> for the contrasting case that does need a
/// drop policy) — subscribers doing real work must marshal to their own scheduler
/// (<c>ObserveOn</c>), not block here.</item>
/// <item>An exception thrown by a subscriber's <c>OnNext</c>/<c>OnCompleted</c> handler is caught PER
/// SUBSCRIBER, never allowed to propagate out of the poll loop or a
/// <see cref="ConnectAsync"/>/<see cref="DisconnectAsync"/> call, and polling continues. One
/// subscriber throwing affects no other subscriber, and does not unsubscribe the thrower either — a
/// handler that throws keeps receiving. (Both halves are deliberate. Before they were guaranteed, a
/// single throw from an early <see cref="ConnectionEvents"/> subscriber permanently starved every
/// later-registered one, and a throwing <see cref="StateChanges"/> subscriber silently detached
/// itself. Detaching would turn a transient throw — a UI-thread post during shutdown, say — into
/// permanent blindness for the rest of the process.) It is logged, first occurrence in full and
/// repeats summarised periodically, NOT surfaced as a <see cref="RadioConnectionEvent"/>. An unhandled
/// subscriber exception must never silently kill the loop.
/// <para>This contains THROWS only. It adds no serialization, does not rescue a subscriber that
/// BLOCKS, and does not make the synchronous-reentrant-lifecycle-call rule below any less absolute.
/// It also ends at the subscription boundary: compose ANY Rx operator downstream
/// (<c>StateChanges.Where(...).Subscribe(h)</c>, <c>ObserveOn</c>, anything) and that operator's own
/// auto-detach wrapper sits between the guarantee and your handler, so your handler is unsubscribed
/// again on its first throw. Other subscribers stay protected regardless. Subscribe directly to keep
/// the guarantee.</para></item>
/// <item>Delivery is NOT serialized across threads. The poll loop publishes with no lock held while a
/// caller thread can publish from its own disconnect path, so one subscriber's handler can run
/// concurrently on two threads in the abandoned-poll-loop window. Rx's usual grammar guarantee does
/// not hold here — a handler that touches mutable state needs its own synchronization.</item>
/// <item><see cref="StateChanges"/>'s replayed first value is delivered INLINE ON THE SUBSCRIBING
/// THREAD, before <c>Subscribe</c> returns. So a UI-thread subscriber receives that one value on the
/// UI thread and every later one on a background thread — the "fires from the poll loop's background
/// thread" rule above describes the steady state, not the first value.</item>
/// <item>After a NORMAL disposal, <c>Subscribe</c> on either stream and reading
/// <see cref="LastKnownState"/> both throw <see cref="ObjectDisposedException"/> rather than
/// delivering a courtesy <c>OnCompleted</c> or returning <see langword="null"/>. On the lock-timeout
/// teardown path below, neither does: the controller reports itself disposed while both streams are
/// still live, so <c>Subscribe</c> succeeds and <see cref="LastKnownState"/> returns the last value.
/// Do not use either as a disposal probe. Separately, disposing
/// a subscription does not synchronize with an in-flight publish on another thread: a handler already
/// entered runs to completion, so <c>Dispose()</c> returning is not a guarantee that no further
/// callback will be observed.</item>
/// <item>On the reference implementation's lock-timeout teardown path, <c>DisposeAsync</c> returns
/// WITHOUT completing either stream. A subscriber waiting on <c>OnCompleted</c> to release resources
/// must not rely on it alone. The implementation treats this as an accepted leak.</item>
/// <item>See <see cref="RadioState"/>'s own doc comment for why <see cref="StateChanges"/> is never
/// deduplicated by record equality.</item>
/// </list>
///
/// Backend resolution: <see cref="ConnectAsync"/> resolves the given <see cref="RadioConnectionSpec"/>
/// to a concrete <see cref="IRadioProtocol"/> via the registered <see cref="IRadioProtocolFactory"/>
/// instances, requiring exactly one match — zero or more than one is a configuration error (a typed
/// exception), never a silent first-match-wins.</summary>
public interface IRadioController
{
    RadioState? LastKnownState { get; }
    RadioCapabilities Capabilities { get; }

    /// <summary>Which backend is currently connected — <c>"none"</c> for the null-object "no radio"
    /// backend (<see cref="NoneConnectionSpec"/>) or before any <see cref="ConnectAsync"/> call,
    /// matching <see cref="IRadioProtocol.RigId"/>'s own <c>"none"</c> sentinel for that case.
    /// Deliberately NOT the same signal as <see cref="Capabilities"/>: real backends (rigctld/
    /// Hamlib) connect lazily, so <see cref="Capabilities"/> reads <see cref="RadioCapabilities.None"/>
    /// for a real window during startup (before the first successful poll) and during reconnect
    /// backoff — a capability-flag check can't distinguish "genuinely no radio" from "a real,
    /// PTT-capable rig that just hasn't finished negotiating yet." This is a stable identity
    /// instead, known immediately at connect time (no negotiation required) and never flapping —
    /// an implementation must cache the resolved id separately from its live protocol handle and
    /// only clear it back to <c>"none"</c> on an explicit disconnect, NOT on a transient
    /// reconnect-backoff disposal (the reference implementation does this) — otherwise this
    /// property would flap to <c>"none"</c> during every backoff window even for a genuinely
    /// configured, momentarily unreachable rig, defeating the whole point. See
    /// <c>SstvSessionService.PlayWithPttAsync</c>'s own PTT-capability guard for why that
    /// distinction is safety-relevant, not cosmetic.</summary>
    string RigId { get; }

    /// <summary>Distinct from <see cref="RigId"/>: <see cref="RigId"/> goes non-<c>"none"</c> the
    /// instant a backend resolves (before any real I/O), so it answers "is there a session that
    /// <see cref="DisconnectAsync"/> would tear down." This answers a different question — "has this
    /// exact session actually been verified reachable" — <see langword="false"/> for a fresh
    /// <see cref="ConnectAsync"/> and for the whole duration of any reconnect-backoff episode, flipping
    /// <see langword="true"/> only once a poll genuinely returns a <see cref="RadioState"/> (not merely
    /// on a command-level <see cref="RadioConnectionState.CommandFailed"/> — that only proves the
    /// session is intact, not that a radio is actually attached). Use this for presentation/status
    /// (e.g. "not yet confirmed reachable"), never as a substitute for <see cref="RigId"/>'s own
    /// "is there a session" contract — the two answer genuinely different questions and callers that
    /// need the disconnect-gating answer must keep using <see cref="RigId"/>.</summary>
    bool IsGenuinelyConnected { get; }

    IObservable<RadioState> StateChanges { get; }
    IObservable<RadioConnectionEvent> ConnectionEvents { get; }

    /// <summary><b>Lifecycle calls ARE internally serialized</b> (T1-8, production_audit.md — this
    /// used to say the opposite; two real callers, a preset switch and the Options dialog's own
    /// Connect/Disconnect toggle, each only guarded against themselves, never against each other).
    /// <see cref="ConnectAsync"/>, <see cref="DisconnectAsync"/>, and
    /// <see cref="IAsyncDisposable.DisposeAsync"/> (where implemented) queue behind one another instead
    /// of overlapping — a caller no longer needs its own mutual-exclusion around these 3 methods.
    /// <b>Hard rule this depends on:</b> no <see cref="ConnectionEvents"/>/<see cref="StateChanges"/>
    /// subscriber may call back into any of these 3 methods SYNCHRONOUSLY (blocking, not merely
    /// awaiting) from inside its own <c>OnNext</c>/<c>OnCompleted</c> handler. Both streams publish
    /// inline on the calling thread. The <see cref="ConnectionEvents"/> publishes that
    /// <see cref="ConnectAsync"/>/<see cref="DisconnectAsync"/> make themselves, and the single
    /// <see cref="StateChanges"/> publish that <see cref="DisconnectAsync"/>'s own teardown makes,
    /// happen while the internal lock is already held, so a
    /// synchronous reentrant call from one of THOSE deadlocks outright. Publishes driven by the
    /// background poll loop — <see cref="StateChanges"/>'s normal source, and also the
    /// <see cref="ConnectionEvents"/> reconnect/give-up transitions — hold no lock, so a
    /// synchronous reentrant call from one of those instead stalls
    /// <see cref="DisconnectAsync"/> for its own internal bounded wait (currently 10s) before the poll
    /// loop is abandoned and torn down anyway — not a deadlock, but still a multi-second stall and
    /// still never intentional. Treat the rule as absolute regardless of which publish triggered it.
    /// Awaiting (yielding, then calling back in later) is fine. A bounded wait
    /// backs the internal lock too — a caller stuck behind an abnormally slow or wedged concurrent
    /// lifecycle call gets a thrown <see cref="TimeoutException"/> rather than hanging forever (an
    /// already-cancelled <paramref name="ct"/> to <see cref="ConnectAsync"/> fails at this same point,
    /// before <see cref="RadioConnectionState.Connecting"/> is ever published). The <c>Set*Async</c>
    /// members and the two observable streams ARE still safe to call/subscribe concurrently with each
    /// other and with a lifecycle call.</summary>
    Task ConnectAsync(RadioConnectionSpec spec, CancellationToken ct);

    /// <summary>See <see cref="ConnectAsync"/>'s own doc comment for the lifecycle-serialization
    /// guarantee and the synchronous-reentrancy rule this method shares.</summary>
    Task DisconnectAsync();
    Task SetFrequencyAsync(long hz, CancellationToken ct);
    Task SetModeAsync(RadioMode mode, CancellationToken ct);
    /// <summary>Opaque identity of this live backend instance. Never used to issue commands.</summary>
    object? ConnectionIdentity => this;

    /// <summary>Call authorize synchronously under the backend command lock immediately before ON,
    /// with the last completed poll. A throwing guard must not cause any wire command.
    /// Unsupported backends fail closed. The callback must never issue radio commands.</summary>
    Task KeyGuardedAsync(Action<RadioState> authorize, CancellationToken ct) =>
        throw new NotSupportedException("Guarded PTT is unavailable.");

    Task SetPttAsync(bool tx, CancellationToken ct);

    /// <summary>Pass-through of the active protocol's <c>SetBandwidthAsync</c> -- see
    /// <see cref="IRadioProtocol.SetBandwidthAsync"/> for the null/not-supported contract.</summary>
    Task SetBandwidthAsync(int? bandwidthHz, CancellationToken ct);
}
