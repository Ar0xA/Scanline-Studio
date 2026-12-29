using Microsoft.Extensions.Logging;
using ScanlineStudio.Abstractions.Imaging;
using ScanlineStudio.Abstractions.Sstv;
using ScanlineStudio.Application;
using ScanlineStudio.Core.Audio;
using ScanlineStudio.Core.Imaging;
using ScanlineStudio.Core.Sstv;

namespace ScanlineStudio.GuidedFsk;

/// <summary>Developer reference for a file-only experiment. Never opens a device,
/// connects to a rig or loads a station profile. See Help → Guided QSO wire format.</summary>
internal static partial class Program
{
    private const int Rate = 11025;
    private const string Caller = "PA1ABC";
    private const string Responder = "DL2XYZ";
    private const int Token = 0x23456;

    public static async Task<int> Main(string[] args)
    {
        using var factory = LoggerFactory.Create(b => b.AddSimpleConsole(o => o.SingleLine = true));
        var logger = factory.CreateLogger("GuidedFSK");
        try
        {
            if (args is ["samples", var root])
            {
                var folder = Directory.CreateDirectory(Path.Combine(root, $"guided-{Guid.NewGuid():N}"));
                Creating(logger, folder.FullName);
                await SamplesAsync(folder.FullName, logger);
                return 0;
            }
            if (args is ["read", var file])
            {
                Reading(logger, file);
                if (new FileInfo(file).Length > 64 * 1024 * 1024)
                    throw new InvalidDataException("WAV exceeds the 64 MiB input limit.");
                var (samples, rate) = WavFile.Read(file);
                if (rate is < 8000 or > 96000) throw new InvalidDataException("Expected 8000–96000 Hz.");
                var start = Math.Max(0, samples.Length - 30 * rate);
                var packet = GuidedFskPacket.DecodeWave(samples.AsSpan(start), rate);
                if (packet == null)
                {
                    NoPacket(logger);
                    return 1;
                }
                ShowPacket(logger, packet);
                return 0;
            }
            Usage(logger);
            return 2;
        }
        catch (Exception ex)
        {
            Failed(logger, ex);
            return 2;
        }
    }

    private static async Task SamplesAsync(string folder, ILogger logger)
    {
        QsoCard[] turns =
        [
            new(QsoTurn.Cq, Caller, null),
            new(QsoTurn.Report, Responder, Caller, "574"),
            new(QsoTurn.ConfirmAndReport, Caller, Responder, "585", true, "574"),
            new(QsoTurn.ConfirmAndClose, Responder, Caller, null, true, "585"),
            new(QsoTurn.Final73, Caller, Responder),
        ];
        var mode = SstvModeRegistry.Robot36;
        var preparer = new TransmitImagePreparer();
        var macros = new MacroTextResolver();
        var blank = new ArrayImageSource(mode.ImageWidth, mode.ImageHeight, new Rgb24[mode.ImageWidth * mode.ImageHeight]);
        var caller = GuidedQso.Start(Caller, true);
        var responder = GuidedQso.Start(Responder, false);
        foreach (var card in turns)
        {
            var stem = Path.Combine(folder, $"{(int)card.Turn + 1}-{card.Turn}");
            var layout = QsoCardLayout.Fill(QsoCardLayout.BuiltIn(card.Turn), card, macros, new OperatorSettings())
                ?? throw new InvalidOperationException("The example card could not be filled.");
            var image = preparer.ApplyTemplate(blank, layout);
            var id = new StationIdTransmitOptions { Callsign = card.From, FskIdEnabled = true };
            var standard = new List<float>();
            await foreach (var chunk in new AnalogFmSstvEncoder(Rate).EncodeBatchedAsync(mode, image, id))
                standard.AddRange(chunk.ToArray());

            var packet = new GuidedFskPacket(Token, card);
            var wave = packet.EncodeWave(Rate);
            WavFile.Write(stem + "-standard.wav", standard.ToArray(), Rate);
            WavFile.Write(stem + "-tail.wav", wave, Rate);
            WavFile.Write(stem + "-combined.wav", [.. standard, .. wave], Rate);

            var baseline = WavFile.Read(stem + "-standard.wav").Samples;
            var tail = WavFile.Read(stem + "-tail.wav").Samples;
            var combined = WavFile.Read(stem + "-combined.wav").Samples;
            if (!combined.AsSpan(0, baseline.Length).SequenceEqual(baseline) ||
                !combined.AsSpan(baseline.Length).SequenceEqual(tail) ||
                GuidedFskPacket.DecodeWave(tail, Rate) != packet ||
                GuidedFskPacket.DecodeWave(baseline.AsSpan(baseline.Length - 10 * Rate), Rate) != null ||
                GuidedFskPacket.DecodeWave(combined.AsSpan(combined.Length - 10 * Rate), Rate) != packet)
                throw new InvalidDataException("PCM comparison or companion readback failed.");
            var sender = ReadOrdinaryId(combined);
            if (sender != card.From || sender != ReadOrdinaryId(baseline))
                throw new InvalidDataException("Robot 36 or ordinary FSK-ID readback failed.");
            var receiver = card.From == Caller ? responder : caller;
            var accepted = packet.Offer(receiver, sender, card.Turn == QsoTurn.Cq ? null : Token)
                ?? throw new InvalidDataException("Ordinary ID or exchange state does not match.");
            if (card.From == Caller)
                (caller, responder) = (caller.AfterSuccessfulSend(card), accepted);
            else
                (caller, responder) = (accepted, responder.AfterSuccessfulSend(card));
            ShowPacket(logger, packet);
        }
    }

    private static void ShowPacket(ILogger logger, GuidedFskPacket packet)
    {
        if (!logger.IsEnabled(LogLevel.Information)) return;
        var hex = Convert.ToHexString(packet.Pack());
        Decoded(logger, packet.Card, packet.Token, packet.Length, hex);
    }

    private static string? ReadOrdinaryId(float[] audio)
    {
        using var decoder = new AnalogFmSstvDecoder(Rate) { StationIdDecodeEnabled = true };
        var ids = new List<FskStationIdDecodedInfo>();
        var robot = SstvModeRegistry.Robot36;
        var detected = false;
        var complete = false;
        var restarted = false;
        decoder.ModeDetected += mode => detected = mode.Id == robot.Id;
        decoder.LineDecoded += line => complete |= line.Line == robot.ImageHeight - 1;
        decoder.DecodeRestarted += _ => restarted = true;
        decoder.StationIdDecoded += ids.Add;
        for (var i = 0; i < audio.Length; i += 1024)
            decoder.PushSamples(audio.AsMemory(i, Math.Min(1024, audio.Length - i)));
        decoder.PushSamples(new float[Rate * 2]);
        return detected && complete && !restarted && decoder.ReceptionSequence == 1 &&
            ids is [{ ReceptionSequence: 1 } id] ? id.Callsign : null;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Creating offline WAV files in {Folder}")]
    private static partial void Creating(ILogger logger, string folder);

    [LoggerMessage(Level = LogLevel.Information, Message = "Reading companion data in the last 30 seconds of {File}")]
    private static partial void Reading(ILogger logger, string file);

    [LoggerMessage(Level = LogLevel.Information, Message = "{Card} token={Token} bits={Bits} hex={Hex}")]
    private static partial void Decoded(ILogger logger, QsoCard card, int token, int bits, string hex);

    [LoggerMessage(Level = LogLevel.Warning, Message = "No unambiguous Guided FSK v2 packet.")]
    private static partial void NoPacket(ILogger logger);

    [LoggerMessage(Level = LogLevel.Error, Message = "Use samples <output-directory> or read <input.wav>.")]
    private static partial void Usage(ILogger logger);

    [LoggerMessage(Level = LogLevel.Error, Message = "Offline Guided FSK check failed.")]
    private static partial void Failed(ILogger logger, Exception exception);
}
