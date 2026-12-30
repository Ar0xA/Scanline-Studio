using Microsoft.Extensions.Logging;
using SixLabors.ImageSharp;
using ScanlineStudio.Abstractions.Imaging;
using ScanlineStudio.Abstractions.Sstv;

namespace ScanlineStudio.Core.Imaging;

/// <summary>The "application-layer adapter" spec/07-image-pipeline.md describes — subscribes to
/// <see cref="ISstvDecoder.LineDecoded"/> itself, rather than something in <c>ScanlineStudio.Application</c>
/// doing the wiring. Layering-legal despite living in <c>ScanlineStudio.Core.Imaging</c>: <see cref="ISstvDecoder"/>
/// is in <c>ScanlineStudio.Abstractions.Sstv</c>, below `ScanlineStudio.Application` in spec/01-architecture.md's
/// diagram, same as this project — no Core-to-Core edge is created. <c>ScanlineStudio.Core.Imaging</c> must
/// never gain a reference to <c>ScanlineStudio.Core.Sstv</c> itself; that (not this class) is what would make
/// this placement illegal.
///
/// <b>Whole-image snapshot, not per-line</b> (a real bug caught in plan review before this shipped):
/// <see cref="ISstvDecoder.LineDecoded"/> fires with only the *starting* row of a
/// multi-row transmission unit for the paired-line families (PD/MP, RM8/RM12 —
/// `IScanlineDecoder.RowsPerTransmissionLine` is 2 for those, not exposed on the public
/// <see cref="SstvModeDefinition"/>). <see cref="DecodedImageUpdate.Image"/> is always the *whole*
/// live canvas (`AnalogFmSstvDecoder`'s private `MutableImageSource` wraps the full
/// mode-sized pixel array), so copying the entire image on every event — not just the reported
/// row — is both simplest and correct.
///
/// <b>Snapshot contract</b> (Phase-3 plan decision #5, unchanged by T0-10 below):
/// <see cref="Current"/> always returns a defensive, independently-owned copy, never a view into
/// the decoder's own live/mutable buffer, and never an array this class writes into again after
/// handing it out — safe to retain indefinitely (confirmed real consumer:
/// <c>TxImageEditorPaneViewModel.AddLastRxImage</c> inserts it into TX editor template state kept
/// until the user removes/undoes it, no bound).
///
/// <b>T0-10 (production_audit.md): allocation is now bounded by READS, not writes.</b> The naive
/// "allocate a fresh <c>Rgb24[]</c> on every <see cref="LineDecoded"/>" design this class shipped
/// with cost ~256 Large-Object-Heap allocations per reception, most of them garbage before any
/// reader ever observed them (a live UI pane only reads <see cref="Current"/> roughly once per
/// coalesced paint, and in bulk/headless decode nothing reads it until the very end at all).
/// <see cref="OnLineDecoded"/> now writes into a private, NEVER-exposed, reused <c>_scratch</c>
/// buffer instead (cheap once sized, no LOH pressure) and marks it un-materialized; a genuinely
/// independent, owned array is allocated only the first time something actually needs one since
/// the last write (<see cref="Current"/>'s getter, or <see cref="SaveAsync"/>) — see
/// <c>MaterializeCurrent</c>. Pooling/recycling the array actually EXPOSED via
/// <see cref="Current"/> was considered and rejected: nothing in this codebase tracks when a
/// long-lived consumer like the TX editor is done with a retained reference, so there is no safe
/// return point for it. Only the private scratch buffer is ever reused; a materialized array is
/// allocated once and never touched again.</summary>
public sealed partial class ReceivedImageBuffer : IReceivedImageBuffer
{
    private static readonly IImageSource EmptyImage = new ArrayImageSource(1, 1, [new Rgb24(0, 0, 0)]);

    private readonly object _gate = new();
    private readonly ILogger<ReceivedImageBuffer> _logger;
    private IImageSource _current = EmptyImage;
    private double? _progress;

    // T0-10: private, never exposed outside this class -- OnLineDecoded writes the full canvas
    // into this on every line (cheap once sized correctly, no allocation), instead of allocating a
    // fresh Rgb24[] every time. _scratchMaterialized tracks whether _current already reflects
    // _scratch's current contents; MaterializeCurrent() does the one actual allocation, lazily, the
    // first time something needs an owned copy since the last write. Sized to exactly
    // _scratchWidth * _scratchHeight -- never larger -- because ArrayImageSource's own constructor
    // requires pixels.Length == width * height exactly.
    private Rgb24[]? _scratch;
    private int _scratchWidth;
    private int _scratchHeight;
    private bool _scratchMaterialized = true;

    // Auditor-caught, round 2: bumped on every OnModeDetected/OnDecodeRestarted -- both are the
    // events that change what Current's IDENTITY means (a fresh image starting, or the current one
    // being blanked on a restart), as opposed to OnLineDecoded, which only updates the SAME image's
    // pixels. SaveAsync captures this alongside its own snapshot (both under the SAME lock read,
    // right below) and hands it to Saved -- a subscriber compares that captured value against
    // Generation's THEN-current value at whatever later point it actually applies the save's result,
    // to detect a newer image having superseded the one that was actually saved. A first attempt at
    // this (round 1) instead had the UI-side subscriber capture its OWN separately-incremented
    // counter at Saved's callback-entry time -- too late: it missed the SAME-ORDER race during the
    // encode+write+recorder's own directory-resolve window BEFORE Saved ever fires, which is the
    // LIKELY interleaving for back-to-back bulk-WAV-decode restarts, not an unlikely edge case.
    // Owning the counter here, captured at the true start of the save, closes that window instead of
    // narrowing it.
    private int _generation;
    // Mode detection can precede the first new line. During that gap the picture
    // still belongs to the previous reception, even across repeated detections.
    private int _pixelGeneration;

    // Completion-detection state -- same technique, same field shapes as
    // ReceiveHistoryRecorder.cs's own (independently-solved) version of this exact problem: the
    // scanline-group step size (1 row per event for most families, 2 for PD/MP/RM8/RM12 per
    // IScanlineDecoder.RowsPerTransmissionLine, not exposed on the public SstvModeDefinition) isn't
    // known up front, so it's learned from the first two DecodedImageUpdate.Line deltas rather than
    // guessed.
    private int? _previousLine;
    private int? _observedStep;

    public ReceivedImageBuffer(ISstvDecoder decoder, ILogger<ReceivedImageBuffer> logger)
    {
        _logger = logger;
        decoder.ModeDetected += OnModeDetected;
        decoder.LineDecoded += OnLineDecoded;
        decoder.DecodeRestarted += OnDecodeRestarted;
    }

    public IImageSource Current
    {
        get
        {
            lock (_gate)
            {
                return MaterializeCurrent();
            }
        }
    }

    public double? Progress
    {
        get
        {
            lock (_gate)
            {
                return _progress;
            }
        }
    }

    public int Generation
    {
        get
        {
            lock (_gate)
            {
                return _generation;
            }
        }
    }

    public event Action? Updated;

    public event Action<string, int>? Saved;

    public Func<string, CancellationToken, Task>? CaptureForExport()
    {
        lock (_gate)
        {
            var snapshot = MaterializeCurrent();
            if (ReferenceEquals(snapshot, EmptyImage)) return null;
            var generation = _pixelGeneration;
            return (path, ct) => WriteSnapshotAsync(snapshot, generation, path, ct);
        }
    }

    public Task SaveAsync(string path, CancellationToken ct = default)
    {
        IImageSource snapshot;
        int generation;
        lock (_gate)
        {
            // T0-10: must route through MaterializeCurrent(), not read _current directly -- a
            // manual save after N un-materialized lines would otherwise write a stale prior frame
            // (or the 1x1 EmptyImage) instead of what was actually just decoded.
            snapshot = MaterializeCurrent();
            generation = _generation;
        }

        return WriteSnapshotAsync(snapshot, generation, path, ct);
    }

    private Task WriteSnapshotAsync(IImageSource snapshot, int generation, string path, CancellationToken ct)
    {
        Log.WritingSnapshot(_logger, generation);
        return Task.Run(
            () =>
            {
                // T1-15 (production_audit.md): shared with ImageSourceWriter via ImageSharpPixelConversion.
                using var image = ImageSharpPixelConversion.FromImageSource(snapshot);
                image.Save(path);

                // Isolated deliberately: this Task is the one this class's own callers await -- an
                // uncaught exception from a Saved subscriber (e.g. a live UI pane reacting to the
                // path) would fault THIS task, incorrectly reporting the save itself as failed even
                // though it fully succeeded. Same reasoning as ReceiveHistoryRecorder's own fan-out
                // handlers: a subscriber's own failure must never surface into/interrupt the
                // operation it's just reacting to.
                RaiseSaved(path, generation);
            },
            ct);
    }

    // Shared by SaveAsync above and NotifySaved below -- ReceiveHistoryRecorder's completed-image
    // path calls NotifySaved directly (it writes its own already-captured pixel snapshot rather
    // than going through SaveAsync, see IReceivedImageBuffer.NotifySaved's own doc comment for
    // why), but both call sites need the identical isolation-and-log contract for a throwing
    // subscriber.
    public void NotifySaved(string path, int generation) => RaiseSaved(path, generation);

    private void RaiseSaved(string path, int generation)
    {
        try
        {
            Saved?.Invoke(path, generation);
        }
        catch (Exception ex)
        {
            Log.SavedSubscriberFailed(_logger, path, ex);
        }
    }

    private void OnModeDetected(SstvModeDefinition mode)
    {
        lock (_gate)
        {
            _previousLine = null;
            _observedStep = null;
            _progress = 0.0;
            _generation++;
        }

        Updated?.Invoke();
    }

    private void OnLineDecoded(DecodedImageUpdate update)
    {
        // T0-10: height read from update.Image directly, never from the cache slot -- ComputeProgress
        // must reflect THIS line's own image, not whatever _current happens to hold (which could
        // still be the 1x1 EmptyImage post-restart if nothing has read Current since).
        var height = update.Image.Height;
        lock (_gate)
        {
            WriteScratch(update.Image);
            _pixelGeneration = _generation;
            _progress = ComputeProgress(update, height);
        }

        Updated?.Invoke();
    }

    // T0-10: must be called under _gate. Copies ALL of source's rows into _scratch, every call --
    // not just the reported starting row -- see this class's own "whole-image snapshot, not
    // per-line" doc comment above for why a partial copy would leak stale/prior-image content.
    // Resizes _scratch only when dimensions actually change (at most once per reception, on a new
    // mode) -- OnModeDetected deliberately does NOT do this itself, so the previous image stays
    // visible via Current until the new mode's first line actually decodes.
    private void WriteScratch(IImageSource source)
    {
        if (_scratch is null || _scratchWidth != source.Width || _scratchHeight != source.Height)
        {
            _scratch = new Rgb24[source.Width * source.Height];
            _scratchWidth = source.Width;
            _scratchHeight = source.Height;
        }

        for (var y = 0; y < source.Height; y++)
        {
            source.GetScanline(y).CopyTo(_scratch.AsSpan(y * source.Width, source.Width));
        }

        _scratchMaterialized = false;
    }

    // T0-10: must be called under _gate. The only place this class allocates a Rgb24[] -- lazily,
    // the first time something needs an owned, independently-retainable copy since the last
    // WriteScratch call. Returns the cached materialized array unchanged if nothing has changed
    // since the last call (handles repeat reads with no intervening LineDecoded, e.g. two UI paint
    // cycles in a row).
    private IImageSource MaterializeCurrent()
    {
        if (_scratchMaterialized || _scratch is null)
        {
            return _current;
        }

        _current = new ArrayImageSource(_scratchWidth, _scratchHeight, (Rgb24[])_scratch.Clone());
        _scratchMaterialized = true;
        return _current;
    }

    // Unlike ReceiveHistoryRecorder's own version of this same step-learning technique (which only
    // needs a boolean "is this complete" and so can safely defer any check until the step is known),
    // a progress FRACTION is read continuously, including before the step is learned -- so the first
    // event of an image (no step yet) falls back to a plain Line/Height estimate rather than
    // returning nothing. That fallback has no false-100% risk the way ReceiveHistoryRecorder's
    // boolean check would (a fraction being slightly off for one frame is harmless), so it doesn't
    // need that class's own extra guard against checking too early.
    private double ComputeProgress(DecodedImageUpdate update, int imageHeight)
    {
        if (_previousLine is int previousLine && _observedStep is null)
        {
            _observedStep = update.Line - previousLine;
        }

        _previousLine = update.Line;

        if (_observedStep is not int step)
        {
            return Math.Clamp((double)update.Line / imageHeight, 0.0, 1.0);
        }

        // Reaches exactly 1.0 on the completing event for both step-1 and step-2 (PD/MP/RM8/RM12)
        // families without a separate snap: the completing event always has Line + step == Height
        // exactly (never overshoots it), so Clamp's own upper bound produces 1.0 naturally --
        // Tier B audit finding, correcting an earlier comment here that wrongly described this as
        // needing a special case.
        return Math.Clamp((double)(update.Line + step) / imageHeight, 0.0, 1.0);
    }

    private void OnDecodeRestarted(SstvModeDefinition abandonedMode)
    {
        lock (_gate)
        {
            _current = EmptyImage;
            // T0-10: EmptyImage IS the authoritative cache slot now -- without this, the next
            // Current read would re-materialize whatever stale content is still sitting in
            // _scratch instead of showing the abandoned/empty state.
            _scratchMaterialized = true;
            _progress = null;
            _generation++;
            _pixelGeneration = _generation;
        }

        Updated?.Invoke();
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Debug, Message = "Saving received image generation {Generation}")]
        public static partial void WritingSnapshot(ILogger logger, int generation);

        [LoggerMessage(Level = LogLevel.Warning, Message = "A Saved event subscriber threw for {FilePath}")]
        public static partial void SavedSubscriberFailed(ILogger logger, string filePath, Exception ex);
    }
}
