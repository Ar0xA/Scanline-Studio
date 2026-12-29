using Microsoft.Extensions.Logging;
using ScanlineStudio.Abstractions.Imaging;
using ScanlineStudio.Abstractions.Radio;
using ScanlineStudio.Abstractions.Sstv;
using ScanlineStudio.Core.Imaging;

namespace ScanlineStudio.Application;

/// <summary>PTT may still be asserted. The image may already have been sent.</summary>
public sealed class PttReleaseUnconfirmedException : InvalidOperationException
{
    public PttReleaseUnconfirmedException() : base("PTT release was not confirmed.") { }
    public PttReleaseUnconfirmedException(string message) : base(message) { }
    public PttReleaseUnconfirmedException(string message, Exception innerException) : base(message, innerException) { }
}

public enum GuidedIdentification { Fsk, Cw, Both, Station }

/// <summary>Last reported CAT state. Meter readings and observation timestamps are
/// intentionally excluded. A backend ID is not a physical radio serial number.</summary>
public readonly record struct GuidedRig(string Backend, bool Connected, long? FrequencyHz, RadioMode? Mode)
{
    public static GuidedRig Capture(IRadioSessionService radio)
    {
        var state = radio.LastKnownState;
        return new(radio.RigId, radio.IsGenuinelyConnected, state?.FrequencyHz, state?.Mode);
    }

    internal bool SameBackend(IRadioSessionService radio) =>
        Backend == radio.RigId && Connected == radio.IsGenuinelyConnected;
}

/// <summary>One reviewed picture. Duration covers the encoded audio including IDs.
/// The current playback device, gain and keying configuration still apply at send time.</summary>
public interface IGuidedTransmission
{
    SstvModeDefinition Mode { get; }
    IImageSource Image { get; }
    StationIdTransmitOptions Identification { get; }
    TimeSpan Duration { get; }
    GuidedRig Rig { get; }
    /// <summary>Last reception already started before RX resumed after this attempt.
    /// Read only after a successful TransmitGuidedAsync.</summary>
    long ReceptionCutoff { get; }
}

public sealed partial class SstvSessionService
{
    private sealed record GuidedAudio(StationIdTransmitOptions Id, int Rate, double Offset,
        bool Bpf, int Taps, bool Lpf, double Cutoff);

    private sealed record ReviewedPicture(SstvSessionService Owner, SstvModeDefinition Mode, IImageSource Image, string Station,
        GuidedIdentification Choice, GuidedAudio Audio, long Samples, GuidedRig Rig, object? Connection, long? ControlRevision,
        GuidedChannelWatch.Permit? Automatic) : IGuidedTransmission
    {
        public long ReceptionCutoff { get; set; }
        public bool ReleaseFailed { get; set; }
        private int _claimed;
        public bool Claim(SstvSessionService session) =>
            ReferenceEquals(Owner, session) && Interlocked.Exchange(ref _claimed, 1) == 0;
        public StationIdTransmitOptions Identification => Audio.Id;
        public TimeSpan Duration => TimeSpan.FromSeconds((double)Samples / Audio.Rate);
    }

    private async Task<GuidedAudio?> ResolveGuidedAsync(string station, GuidedIdentification choice, CancellationToken ct)
    {
        var (id, offset, bpf, taps, lpf, cutoff) = await ResolveTransmitSettingsAsync(false, ct).ConfigureAwait(false);
        if (!GuidedQso.IsCall(station) || !id.Callsign.Trim().Equals(station, StringComparison.OrdinalIgnoreCase) ||
            id.SoundFileIdEnabled || !Enum.IsDefined(choice)) return null;

        var fsk = choice == GuidedIdentification.Station ? id.FskIdEnabled : choice != GuidedIdentification.Cw;
        var cw = choice == GuidedIdentification.Station ? id.CwEnabled : choice != GuidedIdentification.Fsk;
        if (fsk && (!id.FskIdEnabled || StationIdCallsignNormalizer.Normalize(id.Callsign) != station)) return null;
        // A custom message consisting of timing characters can be entirely silent.
        // Require the complete station call as a Morse word in a guided CW identification.
        if (cw && (!id.CwEnabled || !id.CwResolvedText.Split([' ', '@', '\r', '\n', '\t'],
            StringSplitOptions.RemoveEmptyEntries).Contains(station, StringComparer.OrdinalIgnoreCase))) return null;

        // Only suppress unselected channels. The shared encoder still owns the wire format,
        // including legacy NR filtering. Never insert an exchange message into the NR field.
        var effective = id with
        {
            FskIdEnabled = fsk,
            NrRstText = fsk ? id.NrRstText : null,
            CwEnabled = cw,
            CwResolvedText = cw ? id.CwResolvedText : string.Empty,
            CwWpm = cw ? id.CwWpm : StationIdTransmitOptions.None.CwWpm,
            CwToneFrequencyHz = cw ? id.CwToneFrequencyHz : StationIdTransmitOptions.None.CwToneFrequencyHz,
        };
        return new(effective, _encoder.SampleRate, offset, bpf, taps, lpf, cutoff);
    }

    public async Task<IGuidedTransmission?> ReviewGuidedAsync(SstvModeDefinition mode, IImageSource image,
        string station, GuidedIdentification choice, GuidedChannelWatch? automatic = null, CancellationToken ct = default)
    {
        ReviewingGuided(_logger, mode.Id, choice);
        if (PttReleaseUnconfirmed) throw new PttReleaseUnconfirmedException();
        ct.ThrowIfCancellationRequested();
        // Keep the registry instance. AVT and RM12 have identity-sensitive encoder paths.
        if (!AvailableModes.Any(m => ReferenceEquals(m, mode)))
            throw new ArgumentException("Select a registered SSTV mode.", nameof(mode));
        if (image.Width != mode.ImageWidth || image.Height != mode.ImageHeight)
            throw new ArgumentException("Image dimensions must match the selected mode.", nameof(image));
        var connection = _radioSession.ConnectionIdentity;
        var revision = _radioSession.LastKnownState?.ControlRevision;
        var rig = GuidedRig.Capture(_radioSession);
        var permit = automatic?.CurrentPermit();
        if (automatic != null && (permit == null || choice != GuidedIdentification.Fsk || automatic.Rig != rig || !automatic.CanContinue))
            return null;
        var pixels = ArrayImageSource.CopyFrom(image);
        var lease = _encoder as ISstvEncoderReconfiguration;
        lease?.BeginTransmission();
        try
        {
            var audio = await ResolveGuidedAsync(station, choice, ct).ConfigureAwait(false);
            if (audio == null) return null;
            var count = await Task.Run(() => _encoder.EstimateSampleCount(mode, pixels, audio.Id, audio.Offset), ct)
                .ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            if (GuidedRig.Capture(_radioSession) != rig || connection != _radioSession.ConnectionIdentity ||
                revision != _radioSession.LastKnownState?.ControlRevision)
                throw new InvalidOperationException("The radio changed during review.");
            return new ReviewedPicture(this, mode, pixels, station, choice, audio, count, rig, connection, revision, permit);
        }
        finally
        {
            lease?.EndTransmission();
        }
    }

    public async Task TransmitGuidedAsync(IGuidedTransmission reviewed, CancellationToken ct = default)
    {
        if (reviewed is not ReviewedPicture picture || !picture.Claim(this))
            throw new ArgumentException("A reviewed SSTV picture is required.", nameof(reviewed));

        using var linked = picture.Automatic is { } watch
            ? CancellationTokenSource.CreateLinkedTokenSource(ct, watch.Cancellation) : null;
        if (linked != null) ct = linked.Token;
        var mode = picture.Mode;
        var image = picture.Image;
        Log.TxStarting(_logger, mode.Id, image.Width, image.Height);
        ct.ThrowIfCancellationRequested();
        var lease = _encoder as ISstvEncoderReconfiguration;
        lease?.BeginTransmission();
        try
        {
            var audio = picture.Audio;
            if (picture.Rig != GuidedRig.Capture(_radioSession) ||
                await ResolveGuidedAsync(picture.Station, picture.Choice, ct).ConfigureAwait(false) != audio)
                throw new InvalidOperationException("Transmission settings changed. Review the picture again.");

            ct.ThrowIfCancellationRequested();
            await PlaySstvAsync(mode, image, audio.Id, audio.Offset, audio.Bpf, audio.Taps, audio.Lpf, audio.Cutoff,
                picture.Samples, ct, picture).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
        }
        catch (Exception ex) when (picture.ReleaseFailed)
        {
            throw new PttReleaseUnconfirmedException("PTT release was not confirmed.", ex);
        }
        finally
        {
            lease?.EndTransmission();
        }
        if (picture.ReleaseFailed) throw new PttReleaseUnconfirmedException();
    }

    private string ValidateGuidedRig(GuidedRig reviewed, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var observed = GuidedRig.Capture(_radioSession);
        if (observed != reviewed) throw new InvalidOperationException("The radio changed after review.");
        return observed.Backend;
    }

    // Before publishing a guided key attempt, a backend switch must not issue OFF to
    // the replacement or clear a previous failure. Re-evaluate this for each retry.
    // Once a key may have occurred, preserve the normal emergency cleanup unconditionally.
    private bool ShouldUnkey(GuidedRig? guidedRig) =>
        guidedRig == null ||
        (_pttCoordinator.BelievesKeyed() && guidedRig.Value.SameBackend(_radioSession));

    [LoggerMessage(Level = LogLevel.Debug, Message = "Reviewing guided picture for mode {ModeId}, ID selection {Choice}")]
    private static partial void ReviewingGuided(ILogger logger, string modeId, GuidedIdentification choice);

    private readonly PttInterlock _keyInterlock;
    public bool PttReleaseUnconfirmed => _keyInterlock.UnconfirmedOwner != null;
    public event Action? PttReleaseChanged;

    private void NotifyPttReleaseChanged()
    {
        if (PttReleaseChanged is not { } handlers) return;
        foreach (Action handler in handlers.GetInvocationList())
        {
            try { handler(); }
            catch (Exception ex) { SafeLog(() => Log.CleanupStepFailed(_logger, "PTT warning", ex)); }
        }
    }

    public async Task<bool> RetryPttReleaseAsync()
    {
        SafeLog(() => RetryingRelease(_logger));
        using var cycle = _keyInterlock.TryEnter();
        if (cycle == null || _disposed || _keyInterlock.UnconfirmedOwner is not { } owner ||
            owner != _radioSession.ConnectionIdentity || !_radioSession.IsGenuinelyConnected) return false;

        if (!await UnkeyForCleanupAsync(true, owner).ConfigureAwait(false) ||
            owner != _radioSession.ConnectionIdentity || !_keyInterlock.Confirm(owner)) return false;
        NotifyPttReleaseChanged();
        return true;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Operator requested PTT OFF recovery")]
    private static partial void RetryingRelease(ILogger logger);
}
