using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using ScanlineStudio.Abstractions.Radio;
using ScanlineStudio.Application;
using ScanlineStudio.UI.ViewModels;

namespace ScanlineStudio.UI.Tests;

public sealed partial class MainViewModelTests
{
    private static FakeRadioSessionService AutoRadio() => new()
    {
        Capabilities = RadioCapabilities.PttControl | RadioCapabilities.SignalMeter,
        IsGenuinelyConnected = true,
        LastKnownState = new RadioState(14230000, RadioMode.Usb, false, -20, DateTimeOffset.UtcNow),
    };

    [AvaloniaTheory]
    [InlineData("stop")]
    [InlineData("leave")]
    [InlineData("cancel")]
    [InlineData("station")]
    [InlineData("tune")]
    public async Task AutomaticCq_WaitsForMeterAndCancelsWithoutSending(string action)
    {
        var radio = AutoRadio();
        var (main, session, _, _, _, _) = CreateMainViewModel(loader: GuidedLoader(), guidedCall: "PA1ABC", guidedRadio: radio);
        main.SelectedTabIndex = MainViewModel.GuidedQsoTabIndex;
        await main.Tour.EndCommand.ExecuteAsync(null);
        session.IsReceiving = true;
        session.GuidedRigToReturn = GuidedRig.Capture(radio);
        var pane = main.TxControls.GuidedQso;
        await pane.PreviewAutoCommand.ExecuteAsync(null);
        Assert.True(pane.PreviewAutomatic);
        Assert.Empty(session.GuidedReviews);
        var start = pane.StartLiveCommand.ExecuteAsync("Caller");
        Assert.True(pane.Automatic);
        Assert.True(pane.Busy);
        Assert.True(main.TxControls.StopTransmitCommand.CanExecute(null));
        Assert.Contains("AutoUnknown", pane.AutoNotice, StringComparison.Ordinal);
        radio.LastKnownState = radio.LastKnownState!.Value with { ObservedAt = DateTimeOffset.UtcNow };
        radio.Push(radio.LastKnownState.Value);
        await Task.Delay(250);
        Assert.Contains("AutoBusy", pane.AutoNotice, StringComparison.Ordinal);
        switch (action)
        {
            case "stop": main.TxControls.StopTransmitCommand.Execute(null); break;
            case "leave": main.SelectedTabIndex = 0; break;
            case "cancel": pane.DisarmCommand.Execute(null); break;
            case "station": await main.LoadOperatorSettingsAsync(); break;
            case "tune": radio.Push(radio.LastKnownState.Value with { FrequencyHz = 14233000 }); break;
        }
        Dispatcher.UIThread.RunJobs();
        await start.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.False(pane.Automatic);
        Assert.False(pane.CanSend);
        Assert.Empty(session.TransmitCalls);
    }

    [AvaloniaFact]
    public async Task AutomaticReply_RejectsEarlierCqWithNoRecordedFrequencyOrMode()
    {
        var radio = AutoRadio();
        var (main, session, _, history, _, _) = CreateMainViewModel(loader: GuidedLoader(), guidedCall: "PA1ABC",
            guidedRadio: radio);
        main.SelectedTabIndex = MainViewModel.GuidedQsoTabIndex;
        await main.Tour.EndCommand.ExecuteAsync(null);
        session.IsReceiving = true;
        session.GuidedRigToReturn = GuidedRig.Capture(radio);
        var pane = main.TxControls.GuidedQso;
        Arrive(session, history, 1, "DL2XYZ");
        await pane.PreviewAutoCommand.ExecuteAsync(null);
        await pane.StartLiveCommand.ExecuteAsync("Responder");
        await ReadLiveAsync(pane);
        await pane.AcceptPictureCommand.ExecuteAsync(null).WaitAsync(TimeSpan.FromSeconds(2));
        Assert.False(pane.Automatic);
        Assert.Empty(session.GuidedReviews);
        Assert.Empty(session.TransmitCalls);
    }

    [AvaloniaFact]
    public async Task AutomaticReply_UsesStationRsvAndFskOnlyAfterOperatorIdentifiesCqAndFrequencyGoesQuiet()
    {
        var radio = AutoRadio();
        var (main, session, _, history, _, _) = CreateMainViewModel(loader: GuidedLoader(), guidedCall: "PA1ABC",
            guidedRadio: radio, guidedDefault: "574");
        main.SelectedTabIndex = MainViewModel.GuidedQsoTabIndex;
        await main.Tour.EndCommand.ExecuteAsync(null);
        session.IsReceiving = true;
        session.GuidedRigToReturn = GuidedRig.Capture(radio);
        var pane = main.TxControls.GuidedQso;
        await pane.PreviewAutoCommand.ExecuteAsync(null);
        await pane.StartLiveCommand.ExecuteAsync("Responder");
        Arrive(session, history, 1, "DL2XYZ");
        await ReadLiveAsync(pane);
        Assert.Empty(session.GuidedReviews);
        var accepting = pane.AcceptPictureCommand.ExecuteAsync(null);
        Assert.Equal("574", pane.Report);
        Assert.Equal(GuidedIdentification.Fsk, Assert.Single(session.GuidedReviews));
        async Task WaitForQuietAsync(Task accepting)
        {
            for (var i = 0; i < 32 && !accepting.IsCompleted; i++)
            {
                await Task.Delay(200);
                var quiet = radio.LastKnownState!.Value with { ObservedAt = DateTimeOffset.UtcNow, SignalStrengthDb = -50 };
                radio.LastKnownState = quiet;
                radio.Push(quiet);
            }
            await accepting.WaitAsync(TimeSpan.FromSeconds(2));
        }
        await WaitForQuietAsync(accepting);
        Assert.Single(session.TransmitCalls);
        Assert.Equal(QsoTurn.ConfirmAndReport, pane.Turn);
        Assert.True(pane.Automatic);
        Arrive(session, history, 2, "DL2XYZ");
        await ReadLiveAsync(pane);
        await pane.AcceptPictureCommand.ExecuteAsync(null);
        Assert.Equal(QsoTurn.ConfirmAndReport, pane.Turn);
        Assert.Single(session.TransmitCalls);
        pane.TheirReport = "585";
        pane.ConfirmedR = true;
        pane.Echo = "574";
        await WaitForQuietAsync(pane.AcceptPictureCommand.ExecuteAsync(null));
        Assert.Equal(2, session.TransmitCalls.Count);
        Assert.False(pane.Automatic);
        Assert.True(pane.CanFinish);
        pane.FinishCommand.Execute(null);
        Assert.True(pane.CanLog);
    }
}
