using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging.Abstractions;
using ScanlineStudio.Abstractions.Audio;
using ScanlineStudio.Abstractions.Imaging;
using ScanlineStudio.Abstractions.Radio;
using ScanlineStudio.Abstractions.Sstv;
using ScanlineStudio.Core.Audio;
using ScanlineStudio.Core.Imaging;
using ScanlineStudio.Core.Sstv;
using ScanlineStudio.Settings;

namespace ScanlineStudio.Application.Tests;

public sealed class GuidedTransmissionTests
{
    private sealed class Station
    {
        public FakeRadioSessionService Radio { get; } = new();
        public FakeAudioEngine Audio { get; } = new();
        public FakeAudioDeviceEnumerator Devices { get; } = new()
        {
            InputDevices = [new AudioDeviceInfo("in", "Capture", 1, 0, [11025])],
            OutputDevices = [new AudioDeviceInfo("out", "Playback", 0, 1, [11025])],
        };
        public SstvSessionService Session { get; }

        public Station(bool fsk, bool cw, bool realEncoder)
        {
            var settings = new FakeSettingsStore
            {
                Settings = new AppSettings()
                    .WithSection(AudioDeviceSettings.SectionKey, new AudioDeviceSettings
                    {
                        CaptureDeviceId = "in", PlaybackDeviceId = "out", SampleRate = 11025,
                    }, AudioSettingsJsonContext.Default.AudioDeviceSettings)
                    .WithSection(OperatorSettings.SectionKey, new OperatorSettings { Callsign = "PA1ABC" },
                        OperatorSettingsJsonContext.Default.OperatorSettings)
                    .WithSection(StationIdSettings.SectionKey, new StationIdSettings
                    {
                        FskIdTxEnabled = fsk, NrRstEnabled = true, NrRstText = "595123",
                        CwIdMode = cw ? CwIdMode.Cw : CwIdMode.Off, CwText = "DE %m",
                    }, StationIdSettingsJsonContext.Default.StationIdSettings),
            };
            Session = new SstvSessionService(Audio, Devices, new FakeAudioDeviceMuteQuery(), settings,
                new FakeSstvDecoder { SampleRate = 11025 },
                realEncoder ? new AnalogFmSstvEncoder(11025) : new FakeSstvEncoder(),
                new MacroTextResolver(), new FakeWaterfallSource(), new FakeReceivedImageBuffer(), Radio,
                new FakeCwIdDecoder(), NullLogger<SstvSessionService>.Instance);
        }
    }

    private static ArrayImageSource Image(int width, int height) =>
        new(width, height, Enumerable.Range(0, width * height)
            .Select(i => new Rgb24((byte)i, (byte)(i / width), (byte)(255 - i % 256))).ToArray());

    [Theory]
    [InlineData(GuidedIdentification.Fsk, true, false)]
    [InlineData(GuidedIdentification.Cw, false, true)]
    [InlineData(GuidedIdentification.Both, true, true)]
    public async Task GuidedPlaybackMatchesOrdinaryEncoderSampleForSample(GuidedIdentification choice, bool fsk, bool cw)
    {
        var mode = SstvModeRegistry.Rm12;
        var image = Image(mode.ImageWidth, mode.ImageHeight);
        var normal = new Station(fsk, cw, realEncoder: true);
        var guided = new Station(true, true, realEncoder: true);
        await using var a = normal.Session;
        await using var b = guided.Session;
        var review = Assert.IsAssignableFrom<IGuidedTransmission>(await b.ReviewGuidedAsync(mode, image, "PA1ABC", choice));
        Assert.Empty(guided.Radio.PttCalls);
        await a.TransmitAsync(mode, image);
        await b.TransmitGuidedAsync(review);
        Assert.Equal([true, false], guided.Radio.PttCalls);
        Assert.NotEmpty(normal.Audio.PlaybackSamples);
        Assert.Equal(normal.Audio.PlaybackSamples.Count, guided.Audio.PlaybackSamples.Count);
        Assert.True(Identical(normal.Audio.PlaybackSamples.ToArray(), guided.Audio.PlaybackSamples.ToArray()));
        Assert.Equal(TimeSpan.FromSeconds(guided.Audio.PlaybackSamples.Count / 11025d), review.Duration);
    }

    [Theory]
    [InlineData("backend")]
    [InlineData("frequency")]
    [InlineData("mode")]
    [InlineData("disconnect")]
    public async Task DriftDuringDevicePreparationNeverKeysOrUnkeysANewRadio(string change)
    {
        var h = new Station(true, false, false);
        await using var service = h.Session;
        var mode = SstvModeRegistry.Rm12;
        var image = Image(mode.ImageWidth, mode.ImageHeight);
        var original = new RadioState(14230000, RadioMode.Usb, false, null, DateTimeOffset.UtcNow);
        h.Radio.LastKnownState = original;
        h.Radio.IsGenuinelyConnected = true;
        await service.StartReceivingAsync();
        var tx = (await service.ReviewGuidedAsync(mode, image, "PA1ABC", GuidedIdentification.Fsk))!;
        h.Devices.OnRefreshAsync = () =>
        {
            switch (change)
            {
                case "backend": h.Radio.RigId = "replacement"; break;
                case "frequency": h.Radio.LastKnownState = original with { FrequencyHz = 14233000 }; break;
                case "mode": h.Radio.LastKnownState = original with { Mode = RadioMode.Lsb }; break;
                case "disconnect": h.Radio.IsGenuinelyConnected = false; break;
            }
        };
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.TransmitGuidedAsync(tx));
        Assert.Empty(h.Radio.PttCalls);
        Assert.Empty(h.Audio.PlaybackSamples);
        Assert.True(service.IsReceiving);
        Assert.False(service.IsTransmitting);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PriorFailedUnkeySurvivesBackendSwitchAndCanBeRetriedOnOriginal(bool switchBeforeCleanup)
    {
        var h = new Station(true, false, false);
        await using var service = h.Session;
        var mode = SstvModeRegistry.Rm12;
        var image = Image(mode.ImageWidth, mode.ImageHeight);
        h.Radio.BeforeSetPtt = tx =>
        {
            if (!tx) throw new TimeoutException();
        };
        await service.TransmitAsync(mode, image);
        Assert.Equal([true], h.Radio.PttCalls);
        var reviewed = (await service.ReviewGuidedAsync(mode, image, "PA1ABC", GuidedIdentification.Fsk))!;
        var unkeys = 0;
        h.Devices.OnRefreshAsync = () =>
        {
            h.Radio.LastKnownState = new(14230000, RadioMode.Usb, false, null, DateTimeOffset.UtcNow);
            if (switchBeforeCleanup) h.Radio.RigId = "replacement";
        };
        h.Radio.BeforeSetPtt = tx =>
        {
            Assert.False(tx);
            unkeys++;
            h.Radio.RigId = "replacement";
            throw new TimeoutException();
        };
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.TransmitGuidedAsync(reviewed));
        Assert.Equal(switchBeforeCleanup ? 0 : 1, unkeys);
        Assert.Equal([true], h.Radio.PttCalls);

        // A second cancelled preparation on the original backend must still recover
        // the outstanding failure. A false confirmation on the replacement would skip it.
        h.Radio.RigId = "fake-radio";
        h.Radio.BeforeSetPtt = null;
        h.Radio.LastKnownState = null;
        reviewed = (await service.ReviewGuidedAsync(mode, image, "PA1ABC", GuidedIdentification.Fsk))!;
        h.Devices.OnRefreshAsync = () => h.Radio.LastKnownState = new(14230000, RadioMode.Usb, false, null, DateTimeOffset.UtcNow);
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.TransmitGuidedAsync(reviewed));
        Assert.Equal([true, false], h.Radio.PttCalls);
    }

    // Exact 32-bit sample identity. This compares routing, not independent decoder parity.
    private static bool Identical(float[] first, float[] second) =>
        MemoryMarshal.AsBytes(first.AsSpan()).SequenceEqual(MemoryMarshal.AsBytes(second.AsSpan()));
}
