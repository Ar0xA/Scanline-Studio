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
    private sealed class MeterClock : TimeProvider
    {
        private long _milliseconds;
        public override long TimestampFrequency => 1000;
        public override long GetTimestamp() => _milliseconds;
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.UnixEpoch.AddMilliseconds(_milliseconds);
        public void Advance(int milliseconds = 250) => _milliseconds += milliseconds;
    }

    [Theory]
    [InlineData("overrun")]
    [InlineData("overrun-at-stop")]
    [InlineData("standalone-id")]
    [InlineData("standalone-nr")]
    [InlineData("queued-busy")]
    [InlineData("off-failed")]
    [InlineData("off-replaced")]
    [InlineData("off-timeout")]
    [InlineData("turn-expired")]
    [InlineData("queued-deadline")]
    [InlineData("queued-timeout")]
    [InlineData("queued-stale")]
    [InlineData("queued-retune")]
    [InlineData("queued-cancel")]
    [InlineData("ready")]
    [InlineData("same-time-busy")]
    [InlineData("missing")]
    [InlineData("stale")]
    [InlineData("busy")]
    [InlineData("cancel")]
    [InlineData("during-stop")]
    [InlineData("late-id")]
    [InlineData("after-tail")]
    [InlineData("after-stop")]
    [InlineData("reconnect")]
    [InlineData("stopped")]
    [InlineData("failed-stop")]
    [InlineData("expired")]
    [InlineData("tuned-away")]
    [InlineData("rx-restart")]
    [InlineData("input-gap")]
    [InlineData("decoder-active")]
    [InlineData("paused-between-polls")]
    [InlineData("stalled")]
    public async Task AutomaticRequiresFreshContinuousQuietThroughPtt(string scenario)
    {
        var clock = new MeterClock();
        var h = new Station(true, false, false, scenario is "queued-timeout" or "off-timeout" ? TimeSpan.FromMilliseconds(350) : null, clock);
        await using var service = h.Session;
        using var cts = new CancellationTokenSource();
        using var states = new System.Reactive.Subjects.Subject<RadioState>();
        using var connections = new System.Reactive.Subjects.Subject<RadioConnectionEvent>();
        h.Radio.StateChanges = states;
        h.Radio.ConnectionEvents = connections;
        h.Radio.Capabilities = RadioCapabilities.PttControl | RadioCapabilities.SignalMeter;
        h.Radio.IsGenuinelyConnected = true;
        void Observe(int? strength = -50, long frequency = 14230000)
        {
            clock.Advance();
            var state = new RadioState(frequency, RadioMode.Usb, false, strength, clock.GetUtcNow());
            h.Radio.LastKnownState = state;
            h.Audio.PushCapturedSamples(new float[scenario == "after-tail" ? 2800 : 64]);
            states.OnNext(state);
        }
        Observe();
        await service.StartReceivingAsync();
        using var watch = new GuidedChannelWatch(h.Radio, service, clock, cts.Token);
        var mode = SstvModeRegistry.Rm12;
        if (scenario is "late-id" or "after-tail")
        {
            h.Decoder.OnPushSamples = _ =>
            {
                h.Decoder.RaiseModeDetected(mode);
                h.Decoder.RaiseLineDecoded(new(mode.ImageHeight - 2, Image(1, 1)));
                h.Decoder.RaiseStationIdDecoded(new("DL2XYZ"));
            };
            h.Audio.PushCapturedSamples(new float[64]);
            h.Decoder.OnPushSamples = null;
            Assert.Equal("DL2XYZ", service.CurrentGuidedIdentity?.Fsk);
        }
        watch.BeginTurn(service.CurrentGuidedIdentity);
        var tx = Assert.IsAssignableFrom<IGuidedTransmission>(await service.ReviewGuidedAsync(mode,
            Image(mode.ImageWidth, mode.ImageHeight), "PA1ABC", GuidedIdentification.Fsk, automatic: watch));
        Assert.True(tx.Identification.FskIdEnabled);
        Assert.False(tx.Identification.CwEnabled);
        Assert.Equal("595123", tx.Identification.NrRstText);
        for (var i = 0; i < 20; i++) Observe();
        Assert.Equal(GuidedChannelState.Listening, watch.Status);
        Observe(-20);
        Assert.Equal(GuidedChannelState.Busy, watch.Status);
        Observe(null);
        Assert.Equal(GuidedChannelState.Unknown, watch.Status);
        for (var i = 0; i < 20; i++) Observe();
        Assert.Equal(GuidedChannelState.Listening, watch.Status);
        Observe();
        Assert.Equal(GuidedChannelState.Ready, watch.Status);

        if (scenario is "overrun" or "standalone-id" or "standalone-nr")
        {
            var ids = 0;
            service.StationIdDecoded += _ => ids++;
            if (scenario == "overrun") h.Audio.CaptureOverrunCount++;
            else h.Decoder.OnPushSamples = _ => h.Decoder.RaiseStationIdDecoded(
                scenario == "standalone-nr" ? new(NrText: "595123") : new("DL2XYZ"));
            Observe();
            h.Decoder.OnPushSamples = null;
            Assert.Equal(scenario == "overrun" ? 0 : 1, ids);
            for (int i = 0; i < 20; i++)
            {
                Assert.Equal(GuidedChannelState.Listening, watch.Status);
                Observe();
            }
            Assert.Equal(GuidedChannelState.Ready, watch.Status);
            return;
        }
        if (scenario == "overrun-at-stop")
        {
            h.Audio.OnStopCaptureAsync = () => { h.Audio.CaptureOverrunCount++; return Task.CompletedTask; };
            await Assert.ThrowsAsync<InvalidOperationException>(() => service.TransmitGuidedAsync(tx));
            Assert.Empty(h.Radio.PttCalls);
            Assert.Empty(h.Audio.PlaybackSamples);
            return;
        }
        if (scenario.StartsWith("off-", StringComparison.Ordinal))
        {
            if (scenario == "off-timeout") h.Radio.HangOnCallNumber = 2;
            h.Radio.BeforeSetPtt = on =>
            {
                if (on) return;
                if (scenario == "off-replaced") h.Radio.ConnectionIdentity = new object();
                else throw new TimeoutException();
            };
            await Assert.ThrowsAsync<PttReleaseUnconfirmedException>(() => service.TransmitGuidedAsync(tx));
            Assert.NotEmpty(h.Audio.PlaybackSamples);
            Assert.Single(h.Radio.PttCalls, on => on);
            h.Radio.BeforeSetPtt = null;
            await Assert.ThrowsAsync<ArgumentException>(() => service.TransmitGuidedAsync(tx));
            return;
        }
        if (scenario == "queued-deadline")
        {
            // The lead-in above is 43 quarter seconds. Hold the authorisation
            // until the final quarter second, then expire it in the radio queue.
            for (var i = 43; i < 479; i++) Observe();
            Assert.Equal(GuidedChannelState.Ready, watch.Status);
        }
        if (scenario.StartsWith("queued-", StringComparison.Ordinal))
        {
            var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var queued = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            h.Radio.Gate = gate.Task;
            h.Radio.GateOnCallNumber = 1;
            h.Radio.OnCallStarted = n => { if (n == 1) queued.TrySetResult(); };
            var send = service.TransmitGuidedAsync(tx);
            await queued.Task.WaitAsync(TimeSpan.FromSeconds(4));
            switch (scenario)
            {
                case "queued-timeout":
                    await Assert.ThrowsAsync<TimeoutException>(() => send);
                    gate.SetResult();
                    await Assert.ThrowsAsync<InvalidOperationException>(() => h.Radio.GuardedKey!);
                    Assert.Empty(h.Radio.PttCalls);
                    Assert.Empty(h.Audio.PlaybackSamples);
                    return;
                case "queued-busy": Observe(-10); break;
                case "queued-deadline": Observe(); break;
                case "queued-stale": clock.Advance(1001); break;
                case "queued-retune": Observe(frequency: 14233000); break;
                case "queued-cancel": cts.Cancel(); break;
            }
            gate.SetResult();
            var error = await Record.ExceptionAsync(() => send);
            Assert.True(error is InvalidOperationException or OperationCanceledException);
            Assert.Empty(h.Radio.PttCalls);
            Assert.Empty(h.Audio.PlaybackSamples);
            return;
        }

        switch (scenario)
        {
            case "same-time-busy":
                h.Radio.LastKnownState = h.Radio.LastKnownState!.Value with { SignalStrengthDb = -10 };
                Assert.Equal(GuidedChannelState.Busy, watch.Status);
                Observe();
                Assert.Equal(GuidedChannelState.Listening, watch.Status);
                break;
            case "missing": Observe(null); break;
            case "busy": Observe(-10); Observe(); break;
            case "stale": clock.Advance(1001); break;
            case "cancel": cts.Cancel(); break;
            case "late-id":
            case "after-tail":
                var original = Assert.IsType<GuidedIdentity>(service.CurrentGuidedIdentity);
                var ordinary = 0;
                service.StationIdDecoded += _ => ordinary++;
                var inside = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                using (var drain = new ManualResetEventSlim())
                {
                    h.Decoder.OnPushSamples = _ =>
                    {
                        inside.SetResult();
                        if (drain.Wait(TimeSpan.FromSeconds(4)))
                            h.Decoder.RaiseStationIdDecoded(new("G3TEST"));
                    };
                    var finalChunk = Task.Run(() => h.Audio.PushCapturedSamples(new float[64]));
                    await inside.Task.WaitAsync(TimeSpan.FromSeconds(4));
                    GuidedIdentity? drained = null;
                    h.Audio.OnStopCaptureAsync = async () =>
                    {
                        drain.Set();
                        await finalChunk;
                        drained = service.CurrentGuidedIdentity;
                    };
                    await Assert.ThrowsAsync<InvalidOperationException>(() => service.TransmitGuidedAsync(tx));
                    var changed = Assert.IsType<GuidedIdentity>(drained);
                    Assert.True(changed.Conflict);
                    Assert.Equal(original.Revision + 1, changed.Revision);
                    if (scenario == "after-tail") Assert.Equal(original.Fsk, changed.Fsk);
                    Assert.Equal(1, ordinary);
                    Assert.Empty(h.Radio.PttCalls);
                    Assert.Empty(h.Audio.PlaybackSamples);
                    h.Audio.OnStopCaptureAsync = null;
                }
                return;
            case "during-stop": h.Audio.OnStopCaptureAsync = () => { cts.Cancel(); return Task.CompletedTask; }; break;
            case "failed-stop": h.Audio.OnStopCaptureAsync = () => Task.FromException(new IOException("Failed stop")); break;
            case "after-stop": h.Devices.OnRefreshAsync = () => { Observe(-20); Observe(); }; break;
            case "expired": h.Devices.OnRefreshAsync = () => { for (var i = 0; i < 5; i++) Observe(); }; break;
            case "reconnect": connections.OnCompleted(); break;
            case "tuned-away": Observe(frequency: 14233000); Observe(); break;
            case "input-gap":
                for (var i = 0; i < 3; i++)
                {
                    clock.Advance(300);
                    var state = h.Radio.LastKnownState!.Value with { ObservedAt = clock.GetUtcNow() };
                    h.Radio.LastKnownState = state;
                    states.OnNext(state);
                }
                Observe();
                Assert.Equal(GuidedChannelState.Listening, watch.Status);
                break;
            case "decoder-active":
                h.Decoder.ActiveReceiveMode = mode;
                Observe();
                h.Decoder.ActiveReceiveMode = null;
                Observe();
                Assert.Equal(GuidedChannelState.Listening, watch.Status);
                break;
            case "paused-between-polls":
                service.SetAutoDetectPaused(true);
                service.SetAutoDetectPaused(false);
                clock.Advance();
                var silent = h.Radio.LastKnownState!.Value with { ObservedAt = clock.GetUtcNow() };
                h.Radio.LastKnownState = silent;
                states.OnNext(silent);
                Assert.Equal(GuidedChannelState.Unknown, watch.Status);
                Observe();
                Assert.Equal(GuidedChannelState.Listening, watch.Status);
                break;
            case "turn-expired":
                for (var i = 0; i < 490; i++) Observe();
                Assert.Equal(GuidedChannelState.Invalid, watch.Status);
                break;
            case "stalled":
                for (var i = 0; i < 6; i++)
                {
                    clock.Advance();
                    h.Audio.PushCapturedSamples(ReadOnlyMemory<float>.Empty);
                    var sample = h.Radio.LastKnownState!.Value with { ObservedAt = clock.GetUtcNow() };
                    h.Radio.LastKnownState = sample;
                    states.OnNext(sample);
                }
                Assert.Equal(GuidedChannelState.Unknown, watch.Status);
                break;
            case "stopped": await service.StopReceivingAsync(); break;
            case "rx-restart": await service.StopReceivingAsync(); await service.StartReceivingAsync(); break;
        }
        if (scenario == "ready")
        {
            var previous = Assert.IsAssignableFrom<IGuidedTransmission>(await service.ReviewGuidedAsync(mode,
                Image(mode.ImageWidth, mode.ImageHeight), "PA1ABC", GuidedIdentification.Fsk, automatic: watch));
            await service.TransmitGuidedAsync(tx);
            watch.BeginTurn();
            for (var i = 0; i < 21; i++) Observe();
            Assert.Equal(GuidedChannelState.Ready, watch.Status);
            await Assert.ThrowsAsync<InvalidOperationException>(() => service.TransmitGuidedAsync(previous));
            Assert.Collection(h.Radio.PttCalls, value => Assert.True(value), value => Assert.False(value));
        }
        else
        {
            var error = await Record.ExceptionAsync(() => service.TransmitGuidedAsync(tx));
            Assert.True(error is InvalidOperationException or OperationCanceledException, error?.ToString());
            Assert.Empty(h.Radio.PttCalls);
            Assert.Empty(h.Audio.PlaybackSamples);
        }
        Assert.Equal(scenario != "stopped", service.IsReceiving);
        Assert.False(service.IsTransmitting);
        await Assert.ThrowsAsync<ArgumentException>(() => service.TransmitGuidedAsync(tx));
    }

    private sealed class Station
    {
        public FakeRadioSessionService Radio { get; } = new();
        public FakeAudioEngine Audio { get; } = new();
        public FakeAudioDeviceEnumerator Devices { get; } = new()
        {
            InputDevices = [new AudioDeviceInfo("in", "Capture", 1, 0, [11025])],
            OutputDevices = [new AudioDeviceInfo("out", "Playback", 0, 1, [11025])],
        };
        public FakeSstvDecoder Decoder { get; } = new() { SampleRate = 11025 };
        public SstvSessionService Session { get; }

        public Station(bool fsk, bool cw, bool realEncoder, TimeSpan? timeout = null, TimeProvider? clock = null, ISstvDecoder? live = null)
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
                live ?? Decoder,
                realEncoder ? new AnalogFmSstvEncoder(11025) : new FakeSstvEncoder(),
                new MacroTextResolver(), new FakeWaterfallSource(), new FakeReceivedImageBuffer(), Radio,
                new FakeCwIdDecoder(), NullLogger<SstvSessionService>.Instance, timeout, null, null, null)
                { InputClock = clock ?? TimeProvider.System };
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
        guided.Radio.IsGenuinelyConnected = true;
        guided.Radio.LastKnownState = new(14230000, RadioMode.Usb, false, null, DateTimeOffset.UtcNow);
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

    [Fact]
    public async Task ManualGuidedRejectsDisconnectInProgress()
    {
        var h = new Station(true, false, false);
        await using var service = h.Session;
        var mode = SstvModeRegistry.Rm12;
        var tx = await service.ReviewGuidedAsync(mode, Image(mode.ImageWidth, mode.ImageHeight),
            "PA1ABC", GuidedIdentification.Fsk);
        h.Radio.ConnectionIdentity = null;
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.TransmitGuidedAsync(tx!));
        Assert.Empty(h.Radio.PttCalls);
        Assert.Empty(h.Audio.PlaybackSamples);
    }

    [Theory]
    [InlineData("pause")]
    [InlineData("gap")]
    [InlineData("early")]
    [InlineData("tail")]
    [InlineData("late")]
    [InlineData("restart")]
    public async Task GuidedIdentity_BoundsFskToLiveTailWithoutFilteringOrdinaryIds(string scenario)
    {
        var clock = new MeterClock();
        var h = new Station(true, false, false, clock: clock);
        await using var service = h.Session;
        await service.StartReceivingAsync();
        var mode = SstvModeRegistry.Rm12;
        var ordinary = 0;
        service.StationIdDecoded += _ => ordinary++;
        h.Decoder.OnPushSamples = _ =>
        {
            h.Decoder.RaiseModeDetected(mode);
            if (scenario != "early")
                h.Decoder.RaiseLineDecoded(new(mode.ImageHeight - 2, Image(1, 1)));
        };
        h.Audio.PushCapturedSamples(new float[64]);
        var before = Assert.IsType<GuidedIdentity>(service.CurrentGuidedIdentity);
        if (scenario == "pause")
        {
            service.SetAutoDetectPaused(true);
            service.SetAutoDetectPaused(false);
        }
        if (scenario == "gap") clock.Advance(1001);
        if (scenario == "restart")
        {
            await service.StopReceivingAsync();
            await service.StartReceivingAsync();
        }
        h.Decoder.OnPushSamples = _ => h.Decoder.RaiseStationIdDecoded(new("PA1ABC"));
        h.Audio.PushCapturedSamples(new float[scenario == "late" ? 6 * 11025 : 64]);
        Assert.Equal(1, ordinary);
        Assert.Equal(scenario == "tail" ? "PA1ABC" : null, service.CurrentGuidedIdentity?.Fsk);
        if (scenario is "gap" or "late") Assert.Same(before, service.CurrentGuidedIdentity);
        if (scenario == "tail")
        {
            var known = service.CurrentGuidedIdentity;
            clock.Advance(1001);
            h.Audio.PushCapturedSamples(new float[64]);
            Assert.Same(known, service.CurrentGuidedIdentity);
            h.Decoder.OnPushSamples = _ => h.Decoder.RaiseStationIdDecoded(new("G3TEST"));
            h.Audio.PushCapturedSamples(new float[64]);
            Assert.True(service.CurrentGuidedIdentity?.Conflict);
            Assert.Equal("PA1ABC", service.CurrentGuidedIdentity?.Fsk);
        }
    }

    [Fact]
    public async Task AutomaticCqWaitsAfterStandaloneFskDecodedFromAudio()
    {
        const int rate = 11025;
        var segments = FskStationIdEncoder.Generate("W1AW", null);
        var signal = AnalogFmSstvEncoder.RenderSegments(segments, rate).ToArray();
        using var decoder = new RestartableSstvDecoder(new SstvDecoderSettings().Resolve(), rate);
        var clock = new MeterClock();
        var h = new Station(true, false, false, clock: clock, live: decoder);
        await using var service = h.Session;
        using var states = new System.Reactive.Subjects.Subject<RadioState>();
        using var connections = new System.Reactive.Subjects.Subject<RadioConnectionEvent>();
        h.Radio.StateChanges = states;
        h.Radio.ConnectionEvents = connections;
        h.Radio.Capabilities = RadioCapabilities.PttControl | RadioCapabilities.SignalMeter;
        h.Radio.IsGenuinelyConnected = true;
        h.Radio.LastKnownState = new RadioState(14230000, RadioMode.Usb, false, -50, clock.GetUtcNow());
        await service.StartReceivingAsync();
        var mode = SstvModeRegistry.Rm12;
        using var watch = new GuidedChannelWatch(h.Radio, service, clock, CancellationToken.None);
        watch.BeginTurn();
        var tx = Assert.IsAssignableFrom<IGuidedTransmission>(await service.ReviewGuidedAsync(mode,
            Image(mode.ImageWidth, mode.ImageHeight), "PA1ABC", GuidedIdentification.Fsk, automatic: watch));
        var chunk = 0;
        var heard = -1;
        service.StationIdDecoded += info => { if (info.Callsign == "W1AW") heard = chunk; };
        var audio = new float[32 * 2756];
        signal.CopyTo(audio, 15 * 2756);
        for (;chunk<32;chunk++)
        {
            clock.Advance();
            var state = new RadioState(14230000, RadioMode.Usb, false, -50, clock.GetUtcNow());
            h.Radio.LastKnownState = state;
            h.Audio.PushCapturedSamples(audio.AsMemory(chunk * 2756, 2756));
            states.OnNext(state);
            if (heard >= 0 && chunk >= 20) break;
        }
        Assert.True(heard >= 0, "Decoder did not hear W1AW");
        Assert.Equal(GuidedChannelState.Listening, watch.Status);
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.TransmitGuidedAsync(tx));
        Assert.Empty(h.Radio.PttCalls);
        Assert.Empty(h.Audio.PlaybackSamples);
    }

    [Theory]
    [InlineData("cancel")]
    [InlineData("retune")]
    [InlineData("revision")]
    [InlineData("reconnect")]
    [InlineData("disconnect")]
    [InlineData("timeout")]
    [InlineData("success")]
    public async Task ManualGuidedRequiresSameReviewThroughKeyDispatch(string scenario)
    {
        var h = new Station(true, false, false, scenario == "timeout" ? TimeSpan.FromMilliseconds(350) : null);
        await using var service = h.Session;
        var mode = SstvModeRegistry.Rm12;
        var initial = new RadioState(14230000, RadioMode.Usb, false, -50, DateTimeOffset.UtcNow);
        h.Radio.LastKnownState = initial;
        h.Radio.IsGenuinelyConnected = true;
        await service.StartReceivingAsync();
        var tx = (await service.ReviewGuidedAsync(mode, Image(mode.ImageWidth, mode.ImageHeight), "PA1ABC", GuidedIdentification.Fsk))!;
        var queued = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        h.Radio.Gate = gate.Task;
        h.Radio.GateOnCallNumber = 1;
        h.Radio.OnCallStarted = n => { if (n == 1) queued.TrySetResult(); };
        using var cancel = new CancellationTokenSource();
        var send = service.TransmitGuidedAsync(tx, cancel.Token);
        await queued.Task.WaitAsync(TimeSpan.FromSeconds(4));
        switch (scenario)
        {
            case "cancel": cancel.Cancel(); break;
            case "timeout": await Assert.ThrowsAsync<TimeoutException>(() => send); break;
            case "retune": h.Radio.LastKnownState = initial with { FrequencyHz = 14233000 }; break;
            case "revision": h.Radio.LastKnownState = initial with { ControlRevision = 2 }; break;
            case "reconnect": h.Radio.ConnectionIdentity = new object(); break;
            case "disconnect": h.Radio.IsGenuinelyConnected = false; break;
            case "success": h.Radio.LastKnownState = initial with { ObservedAt = DateTimeOffset.UtcNow }; break;
        }
        gate.SetResult();
        if (scenario == "success")
        {
            await send;
            Assert.Equal([true, false], h.Radio.PttCalls);
            Assert.NotEmpty(h.Audio.PlaybackSamples);
            return;
        }
        if (scenario == "cancel") await Assert.ThrowsAnyAsync<OperationCanceledException>(() => send);
        else await Assert.ThrowsAsync<InvalidOperationException>(() => scenario == "timeout" ? h.Radio.GuardedKey! : send);
        Assert.Empty(h.Radio.PttCalls);
        Assert.Empty(h.Audio.PlaybackSamples);
        Assert.True(service.IsReceiving);
    }

    [Fact]
    public async Task UnconfirmedGuidedReleaseBlocksAllPlaybackUntilOriginalRadioConfirmsOff()
    {
        var h = new Station(true, false, false);
        await using var service = h.Session;
        var mode = SstvModeRegistry.Rm12;
        var image = Image(mode.ImageWidth, mode.ImageHeight);
        h.Radio.IsGenuinelyConnected = true;
        h.Radio.LastKnownState = new RadioState(14230000, RadioMode.Usb, false, -50, DateTimeOffset.UtcNow);
        await service.StartReceivingAsync();
        var tx = (await service.ReviewGuidedAsync(mode, image, "PA1ABC", GuidedIdentification.Fsk))!;
        var queued = (await service.ReviewGuidedAsync(mode, image, "PA1ABC", GuidedIdentification.Fsk))!;
        var original = h.Radio.ConnectionIdentity;
        var changes = new List<(bool Warning, bool Receiving)>();
        service.PttReleaseChanged += () => changes.Add((service.PttReleaseUnconfirmed, service.IsReceiving));
        h.Radio.BeforeSetPtt = on => { if (!on) throw new TimeoutException(); };
        await Assert.ThrowsAsync<PttReleaseUnconfirmedException>(() => service.TransmitGuidedAsync(tx));
        Assert.Equal([(true, false)], changes);
        Assert.True(service.IsReceiving);
        Assert.Equal([true], h.Radio.PttCalls);
        Assert.False(await service.RetryPttReleaseAsync());
        h.Radio.BeforeSetPtt = null;
        h.Radio.ConnectionIdentity = new object();
        Assert.False(await service.RetryPttReleaseAsync());
        await Assert.ThrowsAsync<PttReleaseUnconfirmedException>(() => service.ReviewGuidedAsync(mode, image, "PA1ABC", GuidedIdentification.Fsk));
        await Assert.ThrowsAsync<PttReleaseUnconfirmedException>(() => service.TransmitGuidedAsync(queued));
        await Assert.ThrowsAsync<PttReleaseUnconfirmedException>(() => service.TransmitAsync(mode, image));
        await Assert.ThrowsAsync<PttReleaseUnconfirmedException>(() => service.TuneAsync(TxLevelFamily.Sstv, 1200, TimeSpan.FromSeconds(1)));
        Assert.True(service.PttReleaseUnconfirmed);
        Assert.Equal([true], h.Radio.PttCalls);
        h.Radio.ConnectionIdentity = original;
        h.Radio.BeforeSetPtt = _ => h.Radio.ConnectionIdentity = new object();
        Assert.False(await service.RetryPttReleaseAsync());
        Assert.True(service.PttReleaseUnconfirmed);
        h.Radio.BeforeSetPtt = null;
        h.Radio.ConnectionIdentity = original;
        Assert.True(await service.RetryPttReleaseAsync());
        Assert.False(service.PttReleaseUnconfirmed);
        Assert.Equal([(true, false), (false, true)], changes);
        Assert.Equal([true, false, false], h.Radio.PttCalls);
        Assert.False(await service.RetryPttReleaseAsync());
        await service.TransmitAsync(mode, image);
        Assert.Equal([true, false, false, true, false], h.Radio.PttCalls);
    }
}
