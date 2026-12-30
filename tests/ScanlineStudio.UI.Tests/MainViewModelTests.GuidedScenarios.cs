using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using ScanlineStudio.Abstractions.Cw;
using ScanlineStudio.Abstractions.Imaging;
using ScanlineStudio.Core.Imaging;
using ScanlineStudio.Application;

namespace ScanlineStudio.UI.Tests;

public sealed partial class MainViewModelTests
{
    [AvaloniaFact]
    public async Task GuidedScenarios_TwoCqsStaySeparateUntilOperatorSwitches()
    {
        var (main, session, _, history, _, _) = CreateMainViewModel(loader: GuidedLoader(), guidedCall: "PA1ABC");
        var pane = main.TxControls.GuidedQso;
        await pane.StartLiveCommand.ExecuteAsync("Responder");
        Arrive(session, history, 1, "W1AW");
        Arrive(session, history, 2, "DL2XYZ");
        Assert.Equal("W1AW", pane.SenderCall);
        Assert.True(pane.ShowPictureGuidance);
        Assert.Equal("GuidedQso.NewPicture", pane.RecentLabel);
        pane.IgnorePictureCommand.Execute(null);
        Assert.Equal("DL2XYZ", pane.SenderCall);
        Assert.Equal("GuidedQso.Recent", pane.RecentLabel);
        Assert.Equal(QsoTurn.Cq, pane.Turn);
        Assert.Empty(session.TransmitCalls);
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task GuidedScenarios_ContraryIdAfterReviewRequiresRecheckingPicture(bool dispatchFirst)
    {
        var (main, session, _, history, _, _) = CreateMainViewModel(loader: GuidedLoader(), guidedCall: "PA1ABC");
        var pane = main.TxControls.GuidedQso;
        await pane.StartLiveCommand.ExecuteAsync("Responder");
        PictureOnly(session, history, 1);
        pane.SenderCall = "DL2XYZ";
        await pane.AcceptPictureCommand.ExecuteAsync(null);
        pane.Report = "574";
        await pane.ReviewCommand.ExecuteAsync(null);
        Assert.True(pane.CanSend);
        session.RaiseStationIdDecoded(new("W1AW", ReceptionSequence: 1));
        if (dispatchFirst)
        {
            Dispatcher.UIThread.RunJobs();
            Assert.False(pane.CanSend);
        }
        await pane.SendCommand.ExecuteAsync(null);
        Assert.Empty(session.TransmitCalls);
        pane.Report = "585";
        await pane.ReviewCommand.ExecuteAsync(null);
        Assert.False(pane.CanReview);
        Assert.False(pane.CanSend);
        Assert.True(pane.CanChangePicture);
        await pane.ChangePictureCommand.ExecuteAsync(null);
        await pane.LoadPictureCommand.ExecuteAsync(null);
        Assert.Equal("W1AW", pane.SenderCall);
    }

    [AvaloniaFact]
    public async Task GuidedScenarios_CorrectingSenderCannotCarryOverOcrReport()
    {
        var ocr = new PictureReader();
        var header = new GuidedReading("DL2XYZ", "574", "PA1ABC");
        ocr.Result.SetResult(new(header, header, Identified: true));
        var (main, session, _, history, _, _) = CreateMainViewModel(loader: GuidedLoader(), guidedCall: "PA1ABC", guidedOcr: ocr);
        var pane = main.TxControls.GuidedQso;
        await pane.StartLiveCommand.ExecuteAsync("Caller");
        await SendLiveAsync(pane);
        PictureOnly(session, history, 1);
        Assert.Equal("574", pane.TheirReport);
        pane.SenderCall = "dl2xyz ";
        pane.SenderCall = "W1AW";
        Assert.Empty(pane.TheirReport);
        Assert.NotEqual("GuidedQso.OcrMatch", pane.PicturePrompt);
        await pane.AcceptPictureCommand.ExecuteAsync(null);
        Assert.True(pane.Listening);
    }

    [AvaloniaFact]
    public async Task GuidedScenarios_SilenceBeforeAcknowledgementDoesNotFinishOrRetry()
    {
        var (main, session, _, history, _, _) = CreateMainViewModel(loader: GuidedLoader(), guidedCall: "PA1ABC");
        var pane = main.TxControls.GuidedQso;
        await pane.StartLiveCommand.ExecuteAsync("Caller");
        await SendLiveAsync(pane);
        Arrive(session, history, 1, "DL2XYZ");
        pane.TheirReport = "574";
        await pane.AcceptPictureCommand.ExecuteAsync(null);
        pane.Report = "585";
        await SendLiveAsync(pane);
        Arrive(session, history, 2, "W1AW");
        Assert.False(pane.Reading);
        pane.FinishCommand.Execute(null);
        await pane.ReviewLogCommand.ExecuteAsync(null);
        Assert.False(pane.CanLog);
        Assert.False(pane.Completed);
        Assert.Equal(QsoTurn.ConfirmAndClose, pane.Turn);
        pane.ResetCommand.Execute(null);
        Assert.True(pane.Idle);
        Assert.False(pane.CanLog);
        Assert.Equal(2, session.TransmitCalls.Count);
        await pane.StartLiveCommand.ExecuteAsync("Responder");
        Assert.Empty(pane.Report);
        Assert.Empty(pane.TheirReport);
        Assert.Empty(pane.SenderCall);
        Assert.False(pane.Automatic);
    }

    [AvaloniaTheory]
    [InlineData("NR")]
    [InlineData("partial")]
    [InlineData("empty")]
    public async Task GuidedScenarios_MissingCallOrNrNeverSuppliesAReport(string input)
    {
        var (main, session, _, history, _, _) = CreateMainViewModel(loader: GuidedLoader(), guidedCall: "PA1ABC");
        var pane = main.TxControls.GuidedQso;
        await pane.StartLiveCommand.ExecuteAsync("Caller");
        await SendLiveAsync(pane);
        PictureOnly(session, history, 1);
        session.RaiseStationIdDecoded(new(input == "partial" ? "W2" : null, NrText: input == "NR" ? "595" : null, ReceptionSequence: 1));
        Dispatcher.UIThread.RunJobs();
        Assert.Empty(pane.TheirReport);
        Assert.Empty(pane.SenderCall);
        pane.SenderCall = "W1AW";
        await pane.AcceptPictureCommand.ExecuteAsync(null);
        Assert.True(pane.ReadReport);
        pane.TheirReport = "574";
        await pane.AcceptPictureCommand.ExecuteAsync(null);
        Assert.True(pane.NeedsReport);
        Assert.Empty(pane.Report);
        Assert.Single(session.TransmitCalls);
    }

    [AvaloniaFact]
    public async Task GuidedScenarios_AnotherStationsDirectedCwCannotQueueAutomaticCqReply()
    {
        var radio = AutoRadio();
        var (main, session, _, history, _, _) = CreateMainViewModel(loader: GuidedLoader(), guidedCall: "PA1ABC", guidedRadio: radio);
        session.IsReceiving = true;
        session.GuidedRigToReturn = GuidedRig.Capture(radio);
        var pane = main.TxControls.GuidedQso;
        await pane.PreviewAutoCommand.ExecuteAsync(null);
        await pane.StartLiveCommand.ExecuteAsync("Responder");
        Arrive(session, history, 1, "W1AW");
        session.RaiseCwIdDecoded(new(1, "DE W1AW K9XYZ UR 574 K", "W1AW", .9, 800, 28, CwDecoderBackend.Classical));
        Dispatcher.UIThread.RunJobs();
        Assert.False(pane.Automatic);
        Assert.True(pane.ShowPictureGuidance);
        Assert.Equal("GuidedQso.OtherContact", pane.PicturePrompt);
        Assert.Empty(session.GuidedReviews);
        Assert.Empty(session.TransmitCalls);
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task GuidedScenarios_FskCannotOverrideWrongRecipientWhenScanFinishes(bool idFirst)
    {
        var radio = AutoRadio();
        var reader = new PictureReader();
        var (main, session, _, history, _, _) = CreateMainViewModel(loader: GuidedLoader(), guidedCall: "PA1ABC",
            guidedRadio: radio, guidedOcr: reader);
        session.IsReceiving = true;
        session.GuidedRigToReturn = GuidedRig.Capture(radio);
        var pane = main.TxControls.GuidedQso;
        await pane.PreviewAutoCommand.ExecuteAsync(null);
        await pane.StartLiveCommand.ExecuteAsync("Responder");
        if (idFirst) Arrive(session, history, 1, "W1AW");
        else PictureOnly(session, history, 1);
        Assert.False(pane.CanAcceptPicture);
        await pane.AcceptPictureCommand.ExecuteAsync(null);
        if (!idFirst) session.RaiseStationIdDecoded(new("W1AW", ReceptionSequence: 1));
        var header = new GuidedReading("W1AW", null, "K9XYZ");
        reader.Result.SetResult(new(header, header, OtherContact: true));
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("W1AW", pane.SenderCall);
        Assert.False(pane.Automatic);
        Assert.Equal("GuidedQso.OtherContact", pane.PicturePrompt);
        Assert.Contains("K9XYZ", pane.OcrComparison);
        Assert.Empty(session.GuidedReviews);
        Assert.Empty(session.TransmitCalls);
    }

    [AvaloniaTheory]
    [InlineData("PA1ABC", true)]
    [InlineData("K9XYZ", false)]
    public async Task GuidedScenarios_ConflictingCwWithdrawsOnlyTheUnconfirmedOcrReport(string recipient, bool offer)
    {
        var reader = new PictureReader();
        var header = new GuidedReading("DL2XYZ", "574", "PA1ABC");
        reader.Result.SetResult(new(header, header, Identified: true));
        var (main, session, _, history, _, _) = CreateMainViewModel(loader: GuidedLoader(), guidedCall: "PA1ABC", guidedOcr: reader);
        var pane = main.TxControls.GuidedQso;
        await pane.StartLiveCommand.ExecuteAsync("Caller");
        await SendLiveAsync(pane);
        PictureOnly(session, history, 1);
        Assert.Equal("574", pane.TheirReport);
        session.RaiseCwIdDecoded(new(1, $"DE DL2XYZ {recipient} UR 585 K", "DL2XYZ", .9, 800, 28, CwDecoderBackend.Classical));
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("DL2XYZ", pane.SenderCall);
        Assert.Empty(pane.TheirReport);
        Assert.Equal(offer, pane.CanUseCw);
        if (offer)
        {
            pane.UseCwCommand.Execute(null);
            Assert.Equal("585", pane.TheirReport);
        }
        else Assert.Equal("GuidedQso.OtherContact", pane.PicturePrompt);
    }

    private sealed class ScriptedPictureText : IGuidedTextReader
    {
        public (string Rapid, string Tesseract) Text { get; set; }
        public Task<(string Rapid, string Tesseract)> ReadAsync(IImageSource image, CancellationToken cancellation)
            => Task.FromResult(Text);
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task GuidedScenarios_PictureOnlyContactSurvivesInterferenceAndMissingFields(bool caller)
    {
        var reader = new ScriptedPictureText();
        var loader = new FakeImageFileLoader { ResultToReturn = new ArrayImageSource(32, 32, new Rgb24[1024]) };
        var (main, session, _, history, _, _) = CreateMainViewModel(loader: loader, guidedCall: "PA1ABC",
            guidedOcr: new GuidedPictureOcr(reader));
        var pane = main.TxControls.GuidedQso;
        async Task ReceiveAsync(int sequence, string first, string? second = null)
        {
            reader.Text = (first, second ?? first);
            PictureOnly(session, history, sequence);
            for (var i = 0; i < 200 && !pane.CanAcceptPicture && !pane.CanCorrectPicture; i++) await Task.Delay(10);
            Assert.True(pane.CanAcceptPicture || pane.CanCorrectPicture);
            Assert.True(pane.ManualPicture);
        }
        await pane.StartLiveCommand.ExecuteAsync(caller ? "Caller" : "Responder");
        if (caller) await SendLiveAsync(pane);
        if (caller)
        {
            await ReceiveAsync(1, "PA1ABC DE DL2XYZ UR 574", "PA1ABC DE DL2XYZ UR 584");
            Assert.Equal("GuidedQso.OcrReport", pane.PicturePrompt);
            Assert.Empty(pane.TheirReport);
            pane.TheirReport = "574";
            Assert.NotEqual("GuidedQso.OcrReport", pane.PicturePrompt);
        }
        else
        {
            await ReceiveAsync(1, "CQ DE DL2XYZ");
            Assert.Equal("GuidedQso.OcrMatch", pane.PicturePrompt);
        }
        Assert.Equal("DL2XYZ", pane.SenderCall);
        await pane.AcceptPictureCommand.ExecuteAsync(null);
        pane.Report = "585";
        await SendLiveAsync(pane);
        await ReceiveAsync(2, "K9XYZ DE W1AW UR 595");
        Assert.Equal("GuidedQso.OtherContact", pane.PicturePrompt);
        Assert.Empty(pane.SenderCall);
        Assert.Empty(pane.TheirReport);
        pane.IgnorePictureCommand.Execute(null);
        await ReceiveAsync(3, caller ? "PA1ABC DE DL2XYZ R 585 73" : "PA1ABC DE DL2XYZ R 585 UR 574");
        Assert.False(pane.ConfirmedR);
        Assert.Empty(pane.Echo);
        Assert.Equal(caller ? "" : "574", pane.TheirReport);
        await pane.AcceptPictureCommand.ExecuteAsync(null);
        Assert.True(pane.ReadAck);
        pane.ConfirmedR = true;
        await pane.AcceptPictureCommand.ExecuteAsync(null);
        if (!caller) await SendLiveAsync(pane);
        Assert.True(pane.CanFinish);
        pane.FinishCommand.Execute(null);
        Assert.Equal(2, session.TransmitCalls.Count);
        await pane.ReviewLogCommand.ExecuteAsync(null);
        Assert.Equal("DL2XYZ", main.Logbook.FormCallsign);
        Assert.Equal("574", main.Logbook.FormRstReceived);
        Assert.Equal("585", main.Logbook.FormRstSent);
    }

    [AvaloniaFact]
    public async Task GuidedScenarios_LateContradictionCannotFinishAnUnconfirmedContact()
    {
        var (main, session, _, history, _, _) = CreateMainViewModel(loader: GuidedLoader(), guidedCall: "PA1ABC");
        var pane = main.TxControls.GuidedQso;
        await pane.StartLiveCommand.ExecuteAsync("Caller");
        await SendLiveAsync(pane);
        Arrive(session, history, 1, "DL2XYZ");
        pane.TheirReport = "574";
        await pane.AcceptPictureCommand.ExecuteAsync(null);
        pane.Report = "585";
        await SendLiveAsync(pane);
        PictureOnly(session, history, 2);
        pane.SenderCall = "DL2XYZ";
        pane.ConfirmedR = true;
        await pane.AcceptPictureCommand.ExecuteAsync(null);
        Assert.True(pane.CanFinish);
        session.RaiseStationIdDecoded(new("W1AW", ReceptionSequence: 2));
        pane.FinishCommand.Execute(null);
        Assert.False(pane.CanFinish);
        Assert.False(pane.CanLog);
        Assert.Contains("GuidedQso.RecheckPicture", pane.Problem);
        Assert.Contains("DL2XYZ", pane.Problem);
        Assert.Contains("W1AW", pane.Problem);
        await pane.ChangePictureCommand.ExecuteAsync(null);
        Arrive(session, history, 3, "DL2XYZ");
        Assert.Equal(2, pane.SelectedPicture?.Sequence);
        await pane.LoadPictureCommand.ExecuteAsync(null);
        Assert.Equal("GuidedQso.OtherContact", pane.PicturePrompt);
        pane.IgnorePictureCommand.Execute(null);
        Assert.Equal(3, pane.SelectedPicture?.Sequence);
        pane.ConfirmedR = true;
        await pane.AcceptPictureCommand.ExecuteAsync(null);
        pane.FinishCommand.Execute(null);
        Assert.True(pane.CanLog);
        Assert.Equal(2, session.TransmitCalls.Count);
    }
}
