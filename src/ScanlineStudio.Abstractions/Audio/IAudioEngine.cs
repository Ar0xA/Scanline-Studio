namespace ScanlineStudio.Abstractions.Audio;

/// <summary>
/// See spec/05-audio-engine.md. Samples are always mono <see cref="float"/> in [-1, 1].
///
/// <see cref="SamplesCaptured"/> fires on a normal-priority drain thread, NOT the audio backend's
/// own real-time callback thread (corrected from an earlier revision of this doc comment, per
/// piece Audio 2's contract review) — the real-time callback itself runs entirely inside the
/// native `miniaudio` shim (see `ScanlineStudio.Core.Audio.MiniAudio`'s own doc comments), writing into a
/// lock-free ring buffer there; a separate managed thread drains that ring and raises this event.
/// This still satisfies "handlers must not allocate or call into async machinery" as a matter of
/// good practice (a slow handler here still delays RX processing), but the hard real-time
/// constraint (no GC transitions, no blocking) applies to the native callback, which no managed
/// code — including this event's handlers — ever runs on.
///
/// Overrun policy (stated per CLAUDE.md's concurrency/scheduler rule: every cross-thread stream
/// must say what happens under a slow consumer): if the drain thread falls behind and the
/// underlying ring buffer fills, the real-time capture callback drops the newest incoming frames
/// (never blocks, never overwrites older undrained data) — RX samples are lost, not corrupted or
/// reordered. Counted as an overrun for diagnostics (piece Engine 0/5a), now on this interface as
/// <see cref="CaptureOverrunCount"/> (spec/17-rx-telemetry-feasibility.md's status-bar "Buffer ·
/// XRUN" readout) — originally kept implementation-specific pending a second backend to confirm the
/// same shape generalizes; still only one backend exists, but the shape (a plain non-negative count,
/// reset only by a fresh <see cref="StartCaptureAsync"/>) is simple enough not to block a real UI
/// need on that.
///
/// Memory lifetime: the <see cref="ReadOnlyMemory{T}"/> handed to each invocation is a fresh,
/// independently-owned array, safe to store or process asynchronously — never a view into a
/// buffer a future invocation might overwrite. `FakeAudioEngine` already satisfies this trivially
/// (it hands out caller-owned memory), and the real `ScanlineStudio.Core.Audio.MiniAudio` implementation's
/// drain thread makes a fresh copy per callback specifically to match this contract (an
/// opus-review fix — its first cut handed out a view into a reused scratch buffer instead).
///
/// Lifecycle-error contract (round-1-engine-review addition, since a prior revision left this
/// entirely to each implementation to decide, and the real and fake implementations disagreed):
/// <list type="bullet">
/// <item>Calling <see cref="StartCaptureAsync"/>/<see cref="StartPlaybackAsync"/> while that same
/// lifecycle is already started throws <see cref="InvalidOperationException"/> — silently ignoring
/// the second call (or the second device) would be the exact silent-failure spec/01-architecture.md's
/// Error Handling rule forbids.</item>
/// <item>Calling <see cref="StopCaptureAsync"/>/<see cref="StopPlaybackAsync"/> when that lifecycle
/// was never started (or already stopped) is an idempotent no-op -- including after
/// <see cref="IAsyncDisposable.DisposeAsync"/> has completed (round-2-engine-review correction: an
/// earlier revision of this doc comment claimed every member throws post-dispose, which was never
/// actually true of <c>Stop*Async</c> and was corrected here rather than tightening the real
/// implementation to match an overly-broad claim -- an idempotent no-op is the more useful
/// behavior for a caller doing teardown, matching every session type's own Dispose convention).</item>
/// <item>Calling <see cref="EnqueuePlaybackSamples"/> before <see cref="StartPlaybackAsync"/> (or
/// after <see cref="StopPlaybackAsync"/> or <see cref="IAsyncDisposable.DisposeAsync"/>) throws
/// <see cref="InvalidOperationException"/> or <see cref="ObjectDisposedException"/> respectively —
/// returning 0 would make a caller's contract-compliant partial-acceptance retry loop (see below)
/// spin forever instead of surfacing the real problem.</item>
/// <item>Calling <see cref="StartCaptureAsync"/>/<see cref="StartPlaybackAsync"/> after
/// <see cref="IAsyncDisposable.DisposeAsync"/> has completed throws
/// <see cref="ObjectDisposedException"/>.</item>
/// </list>
/// </summary>
public interface IAudioEngine : IAsyncDisposable
{
    /// <param name="drainThreadPriority">OS scheduling priority for the capture drain thread that
    /// raises <see cref="SamplesCaptured"/> -- null leaves it at the runtime's normal default. Does
    /// NOT affect the real-time native audio callback thread, which has no managed-settable
    /// priority (see <c>ScanlineStudio.Core.Audio.MiniAudio.MiniAudioCaptureSession</c>'s own doc
    /// comment).</param>
    /// <param name="periodSizeInFrames">Requested native hardware/backend buffer period size (0 =
    /// backend default, unchanged from before this parameter existed).</param>
    /// <param name="periods">Requested native period count (0 = backend default).</param>
    /// <param name="channelSource"><b>Not a confirmed legacy port</b> -- stereo-capture-source
    /// backlog item, see <see cref="AudioChannelSource"/>'s own doc comment. Default
    /// <see cref="AudioChannelSource.Mono"/> reproduces today's exact pre-existing behavior.
    /// <see cref="SamplesCaptured"/> is unaffected either way -- always mono.</param>
    Task StartCaptureAsync(
        AudioDeviceInfo device, int sampleRate, ThreadPriority? drainThreadPriority = null,
        int periodSizeInFrames = 0, int periods = 0, AudioChannelSource channelSource = AudioChannelSource.Mono,
        CancellationToken ct = default);

    Task StopCaptureAsync();

    /// <summary>Cumulative count of dropped-frame overrun events since the current capture session
    /// started (see the class doc comment's "Overrun policy" for exactly what counts as one) — reset
    /// only by a fresh <see cref="StartCaptureAsync"/>, never decremented mid-session, back to
    /// <c>0</c> once capture is stopped. <b>Diagnostic-only, not guaranteed exception-free</b>
    /// (auditor round 1, batch-5 wiring): a concurrent <see cref="StopCaptureAsync"/> racing this
    /// read can surface <see cref="ObjectDisposedException"/> in at least one implementation
    /// (<c>MiniAudioEngine</c>'s own doc comment documents the exact window) -- a caller that
    /// polls this on a timer, as <c>ScanlineStudio.Application.ISstvSessionService.CaptureOverrunCount</c>'s
    /// own implementation does, must not assume this member alone is safe to read unguarded from any
    /// thread the way the class doc comment's general "Memory lifetime"/"Lifecycle-error contract"
    /// sections promise for the rest of this interface. <b>Also not guaranteed non-blocking</b>
    /// (Tier A Batch 1 re-audit round 5): the same race window can make an implementation's read
    /// BLOCK rather than throw -- see <c>MiniAudioEngine.CaptureOverrunCount</c>'s own doc comment
    /// for the mechanism (a non-atomic null-conditional read against a session mid-`Dispose()`,
    /// which holds a write lock across a drain-thread join). A caller that catches
    /// <see cref="ObjectDisposedException"/> around this read (as
    /// <c>ScanlineStudio.Application.ISstvSessionService.CaptureOverrunCount</c>'s own
    /// implementation does) is NOT thereby protected from stalling on this call for as long as that
    /// Dispose takes.</summary>
    int CaptureOverrunCount { get; }

    /// <summary>Nonblocking loss notification. Advances when the capture producer detects
    /// missing audio and survives StopCaptureAsync, including loss during the final drain.
    /// Engines without this signal cannot support attended automatic TX.</summary>
    long? CaptureLossRevision => null;

    /// <param name="periodSizeInFrames">Requested native hardware/backend buffer period size (0 =
    /// backend default, unchanged from before this parameter existed).</param>
    /// <param name="periods">Requested native period count (0 = backend default).</param>
    /// <param name="stereoTx"><b>Not a confirmed legacy port</b> -- stereo-TX-toggle backlog item.
    /// Default <see langword="false"/> reproduces today's exact pre-existing behavior. When
    /// <see langword="true"/>, the same mono signal <see cref="EnqueuePlaybackSamples"/> accepts is
    /// duplicated to both output channels -- that method's own mono contract is unaffected.</param>
    Task StartPlaybackAsync(
        AudioDeviceInfo device, int sampleRate, int periodSizeInFrames = 0, int periods = 0,
        bool stereoTx = false, CancellationToken ct = default);

    /// <summary>Stops playback only once every previously-enqueued sample has actually been played
    /// out — not immediately. An SSTV transmission is real audio a rig's PTT stays keyed for; a
    /// caller that could stop while samples are still buffered would truncate the last scanlines
    /// on air. Real backends must block (asynchronously) until their playback ring genuinely
    /// drains before completing this task.</summary>
    Task StopPlaybackAsync();

    event Action<ReadOnlyMemory<float>>? SamplesCaptured;

    /// <summary>Enqueues samples for playback and returns how many of them were actually accepted
    /// (0..<c>samples.Length</c>) — a simple, synchronous back-pressure signal (the same shape as
    /// <see cref="System.IO.Stream.Write"/> returning bytes written), not a void fire-and-forget
    /// call. A ~114-second SSTV transmission is on the order of megabytes of samples; a caller
    /// (the TX pump) that ignored a partial-acceptance return would silently drop the tail of a
    /// real transmission into an already-full buffer. Callers must check the return value and
    /// retry/wait for the remainder rather than assuming everything was accepted. See the class doc
    /// comment's Lifecycle-error contract for what happens before <see cref="StartPlaybackAsync"/>
    /// has been called.
    ///
    /// <b>Single-producer only</b> (round-1 functional-audit addition): the underlying playback
    /// ring is single-producer/single-consumer by construction (`ma_pcm_rb`) -- this method must
    /// only ever be called from one logical caller at a time (today's one sequential TX pump
    /// satisfies this; thread hops across an `await` are fine, that's still serialized, not
    /// concurrent). Two genuinely concurrent callers race the same write region and corrupt the
    /// ring -- there is no internal lock enforcing single-writer, by design, since that lock would
    /// sit on this method's hot path for no benefit to the one real caller.</summary>
    int EnqueuePlaybackSamples(ReadOnlyMemory<float> samples);
}
