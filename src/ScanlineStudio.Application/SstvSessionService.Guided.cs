using Microsoft.Extensions.Logging;
using ScanlineStudio.Abstractions.Imaging;
using ScanlineStudio.Abstractions.Sstv;
using ScanlineStudio.Core.Imaging;

namespace ScanlineStudio.Application;

public enum GuidedIdentification { Fsk, Cw, Both, Station }

/// <summary>One reviewed picture. Duration covers the encoded audio including IDs.
/// The current playback device, gain and keying configuration still apply at send time.</summary>
public interface IGuidedTransmission
{
    SstvModeDefinition Mode { get; }
    IImageSource Image { get; }
    StationIdTransmitOptions Identification { get; }
    TimeSpan Duration { get; }
}

public sealed partial class SstvSessionService
{
    private sealed record GuidedAudio(StationIdTransmitOptions Id, int Rate, double Offset,
        bool Bpf, int Taps, bool Lpf, double Cutoff);

    private sealed record ReviewedPicture(SstvSessionService Owner, SstvModeDefinition Mode, IImageSource Image, string Station,
        GuidedIdentification Choice, GuidedAudio Audio, long Samples) : IGuidedTransmission
    {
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
        string station, GuidedIdentification choice, CancellationToken ct = default)
    {
        ReviewingGuided(_logger, mode.Id, choice);
        ct.ThrowIfCancellationRequested();
        // Keep the registry instance. AVT and RM12 have identity-sensitive encoder paths.
        if (!AvailableModes.Any(m => ReferenceEquals(m, mode)))
            throw new ArgumentException("Select a registered SSTV mode.", nameof(mode));
        if (image.Width != mode.ImageWidth || image.Height != mode.ImageHeight)
            throw new ArgumentException("Image dimensions must match the selected mode.", nameof(image));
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
            return new ReviewedPicture(this, mode, pixels, station, choice, audio, count);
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

        var mode = picture.Mode;
        var image = picture.Image;
        Log.TxStarting(_logger, mode.Id, image.Width, image.Height);
        ct.ThrowIfCancellationRequested();
        var lease = _encoder as ISstvEncoderReconfiguration;
        lease?.BeginTransmission();
        try
        {
            var audio = picture.Audio;
            if (await ResolveGuidedAsync(picture.Station, picture.Choice, ct).ConfigureAwait(false) != audio)
                throw new InvalidOperationException("Transmission settings changed. Review the picture again.");

            ct.ThrowIfCancellationRequested();
            await PlaySstvAsync(mode, image, audio.Id, audio.Offset, audio.Bpf, audio.Taps, audio.Lpf, audio.Cutoff,
                picture.Samples, ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
        }
        finally
        {
            lease?.EndTransmission();
        }
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "Reviewing guided picture for mode {ModeId}, ID selection {Choice}")]
    private static partial void ReviewingGuided(ILogger logger, string modeId, GuidedIdentification choice);
}
