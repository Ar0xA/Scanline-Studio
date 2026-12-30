using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using ScanlineStudio.Abstractions.Imaging;
using ScanlineStudio.Application;
using ScanlineStudio.UI.ViewModels;

namespace ScanlineStudio.UI.Tests;

public sealed partial class MainViewModelTests
{
    private sealed class PictureReader : IGuidedPictureOcr
    {
        public TaskCompletionSource<GuidedPictureHint?> Result { get; } = new();
        public CancellationToken Cancellation { get; private set; }
        public int Reads { get; private set; }

        public Task<GuidedPictureHint?> ReadAsync(IImageSource image, GuidedQso exchange, CancellationToken cancellation)
        {
            Reads++;
            Cancellation = cancellation;
            return Result.Task;
        }
    }

    private static void PictureOnly(FakeSstvSessionService session, FakeReceiveHistoryStore history, long sequence)
    {
        session.CurrentReceptionSequence = sequence;
        session.IsLiveReceptionStart = true;
        session.RaiseModeDetected(TestMode);
        history.RaiseRecorded(LiveEntry(sequence));
        Dispatcher.UIThread.RunJobs();
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task GuidedPicture_NoIdOffersManualReplyOrIgnoreEvenWhenOcrFails(bool failed)
    {
        var reader = new PictureReader();
        if (failed) reader.Result.SetException(new IOException());
        else reader.Result.SetResult(null);
        var (main, session, _, history, _, _) = CreateMainViewModel(loader: GuidedLoader(), guidedCall: "PA1ABC", guidedOcr: reader);
        var pane = main.TxControls.GuidedQso;
        PictureOnly(session, history, 1);
        await pane.StartLiveCommand.ExecuteAsync("Responder");
        Assert.False(pane.Reading);
        PictureOnly(session, history, 2);
        Assert.True(pane.ManualPicture);
        Assert.NotNull(pane.Incoming);
        Assert.Equal("GuidedQso.ManualPicture", pane.PicturePrompt);
        Assert.Null(pane.OcrComparison);
        Assert.Empty(pane.SenderCall);
        Assert.Null(pane.Problem);
        Assert.True(main.OutsideGuidedQso);
        main.CheckGuidedPictureCommand.Execute(null);
        Assert.False(main.OutsideGuidedQso);
        pane.IgnorePictureCommand.Execute(null);
        Assert.True(pane.Listening);
        Assert.False(pane.Reading);
        Assert.Empty(session.TransmitCalls);
        PictureOnly(session, history, 3);
        pane.SenderCall = "DL2XYZ";
        PictureOnly(session, history, 4);
        Assert.Equal(3, pane.SelectedPicture?.Sequence);
        Assert.Equal("DL2XYZ", pane.SenderCall);
        Assert.Equal(2, reader.Reads);
        await pane.AcceptPictureCommand.ExecuteAsync(null);
        Assert.Equal(QsoTurn.Report, pane.Turn);
        Assert.False(pane.CanSend);
        Assert.Empty(session.GuidedReviews);
        Assert.Empty(session.TransmitCalls);
    }

    [AvaloniaFact]
    public async Task GuidedPicture_OcrIsEditableAndCannotAcknowledgeOrSend()
    {
        var reader = new PictureReader();
        reader.Result.SetResult(new(new("DL2XYZ", "574"), new("DL2XYZ", "574")));
        var (main, session, _, history, _, _) = CreateMainViewModel(loader: GuidedLoader(), guidedCall: "PA1ABC", guidedOcr: reader);
        var pane = main.TxControls.GuidedQso;
        await pane.StartLiveCommand.ExecuteAsync("Responder");
        PictureOnly(session, history, 1);
        Assert.Equal("DL2XYZ", pane.SenderCall);
        Assert.Empty(pane.TheirReport);
        await pane.AcceptPictureCommand.ExecuteAsync(null);
        pane.Report = "595";
        pane.StationIds = true;
        await SendLiveAsync(pane);
        Assert.Equal(GuidedIdentification.Station, Assert.Single(session.GuidedReviews));
        PictureOnly(session, history, 2);
        Assert.Equal("574", pane.TheirReport);
        Assert.False(pane.ConfirmedR);
        Assert.Empty(pane.Echo);
        await pane.AcceptPictureCommand.ExecuteAsync(null);
        Assert.True(pane.ReadAck);
        pane.TheirReport = "584";
        pane.ConfirmedR = true;
        await pane.AcceptPictureCommand.ExecuteAsync(null);
        Assert.Equal(QsoTurn.ConfirmAndClose, pane.Turn);
        Assert.Contains("R 584", pane.OutgoingText);
        Assert.False(pane.CanSend);
        Assert.Single(session.TransmitCalls);
    }

    [AvaloniaTheory]
    [InlineData("ignore")]
    [InlineData("edit")]
    [InlineData("reset")]
    [InlineData("id")]
    [InlineData("epoch")]
    public async Task GuidedPicture_DelayedOcrNeverOverwritesNewerInput(string action)
    {
        var reader = new PictureReader();
        var (main, session, _, history, _, _) = CreateMainViewModel(loader: GuidedLoader(), guidedCall: "PA1ABC", guidedOcr: reader);
        var pane = main.TxControls.GuidedQso;
        await pane.StartLiveCommand.ExecuteAsync("Responder");
        PictureOnly(session, history, 1);
        Assert.Equal("GuidedQso.Scanning", pane.PicturePrompt);
        switch (action)
        {
            case "ignore": pane.IgnorePictureCommand.Execute(null); break;
            case "edit": pane.SenderCall = "W1AW"; break;
            case "reset": pane.ResetCommand.Execute(null); break;
            case "id": session.RaiseStationIdDecoded(new("W1AW", ReceptionSequence: 1)); break;
            case "epoch": session.ReceptionSourceEpoch++; break;
        }
        reader.Result.SetResult(new(new("DL2XYZ", null), new("DL2XYZ", null)));
        Dispatcher.UIThread.RunJobs();
        if (action is "edit" or "reset" or "ignore") Assert.True(reader.Cancellation.IsCancellationRequested);
        if (action == "id")
        {
            Assert.Equal("GuidedQso.OtherContact", pane.PicturePrompt);
            Assert.Contains("DL2XYZ", pane.OcrComparison);
        }
        else Assert.Null(pane.OcrComparison);
        Assert.Equal(action is "edit" or "id" ? "W1AW" : "", pane.SenderCall);
        Assert.Empty(session.TransmitCalls);
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task GuidedPicture_ManualResponseDisarmsEvenIfMatchingFskArrivesLate(bool useOcr)
    {
        var radio = AutoRadio();
        var reader = new PictureReader();
        reader.Result.SetResult(useOcr ? new(new("DL2XYZ", null), new("DL2XYZ", null)) : null);
        var (main, session, _, history, _, _) = CreateMainViewModel(loader: GuidedLoader(), guidedCall: "PA1ABC",
            guidedRadio: radio, guidedOcr: reader);
        var pane = main.TxControls.GuidedQso;
        session.IsReceiving = true;
        session.GuidedRigToReturn = GuidedRig.Capture(radio);
        await pane.PreviewAutoCommand.ExecuteAsync(null);
        await pane.StartLiveCommand.ExecuteAsync("Responder");
        PictureOnly(session, history, 1);
        Assert.True(pane.Automatic);
        Assert.Equal(useOcr ? "GuidedQso.ConfirmCqFrom" : "GuidedQso.AcceptCq", pane.AcceptLabel);
        if (!useOcr) pane.SenderCall = "DL2XYZ";
        session.RaiseStationIdDecoded(new("DL2XYZ", ReceptionSequence: 1));
        Dispatcher.UIThread.RunJobs();
        await pane.AcceptPictureCommand.ExecuteAsync(null);
        Assert.False(pane.Automatic);
        Assert.True(pane.ManualSendStep);
        Assert.Empty(session.GuidedReviews);
        Assert.Empty(session.TransmitCalls);
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task GuidedPicture_LateDisagreementClearsOnlyUneditedOcrFields(bool edit)
    {
        var reader = new PictureReader();
        reader.Result.SetResult(new(new("DL2XYZ", "574"), new("DL2XYZ", "574")));
        var (main, session, _, history, _, _) = CreateMainViewModel(loader: GuidedLoader(), guidedCall: "PA1ABC", guidedOcr: reader);
        var pane = main.TxControls.GuidedQso;
        await pane.StartLiveCommand.ExecuteAsync("Caller");
        await SendLiveAsync(pane);
        PictureOnly(session, history, 1);
        if (edit) pane.TheirReport = "585";
        session.RaiseStationIdDecoded(new("W1AW", ReceptionSequence: 1));
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("GuidedQso.Conflict", pane.Problem);
        Assert.Empty(pane.SenderCall);
        Assert.Equal(edit ? "585" : "", pane.TheirReport);
        Assert.Equal("GuidedQso.OtherContact", pane.PicturePrompt);
        Assert.Single(session.TransmitCalls);
    }

    [AvaloniaTheory]
    [InlineData(true, "GuidedQso.OcrReport")]
    [InlineData(false, "GuidedQso.OtherContact")]
    public async Task GuidedPicture_AskOnlyAboutUncertainFieldsAndRetainBothReadings(bool sameContact, string prompt)
    {
        var reader = new PictureReader();
        reader.Result.SetResult(new(new("DL2XYZ", "574", "PA1ABC"), new("DL2XYZ", "584", sameContact ? "PA1ABC" : "W1AW"),
            OtherContact: !sameContact, Identified: sameContact));
        var (main, session, _, history, _, _) = CreateMainViewModel(loader: GuidedLoader(), guidedCall: "PA1ABC", guidedOcr: reader);
        var pane = main.TxControls.GuidedQso;
        await pane.StartLiveCommand.ExecuteAsync("Caller");
        await SendLiveAsync(pane);
        PictureOnly(session, history, 1);
        Assert.Equal(prompt, pane.PicturePrompt);
        Assert.Equal(sameContact ? "DL2XYZ" : "", pane.SenderCall);
        Assert.Empty(pane.TheirReport);
        pane.TheirReport = "5";
        Assert.Contains("574", pane.OcrComparison);
        Assert.Contains("584", pane.OcrComparison);
        Assert.Equal(prompt, pane.PicturePrompt);
        pane.IgnorePictureCommand.Execute(null);
        Assert.Equal(QsoTurn.Report, pane.Turn);
        Assert.Single(session.TransmitCalls);
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task GuidedPicture_FskBeforeNextArrivalPreservesOperatorSelection(bool edit)
    {
        var (main, session, _, history, _, _) = CreateMainViewModel(loader: GuidedLoader(), guidedCall: "PA1ABC");
        var pane = main.TxControls.GuidedQso;
        await pane.StartLiveCommand.ExecuteAsync("Caller");
        await SendLiveAsync(pane);
        PictureOnly(session, history, 1);
        session.RaiseStationIdDecoded(new("W1AW", ReceptionSequence: 1));
        Dispatcher.UIThread.RunJobs();
        Assert.False(pane.ManualPicture);
        if (edit) pane.TheirReport = "574";
        PictureOnly(session, history, 2);
        Assert.Equal(1, pane.SelectedPicture?.Sequence);
        if (edit)
        {
            Assert.Equal("574", pane.TheirReport);
            pane.SelectedPicture = pane.Inbox.Pictures.First();
            await pane.LoadPictureCommand.ExecuteAsync(null);
        }
        else pane.IgnorePictureCommand.Execute(null);
        Assert.Equal(2, pane.SelectedPicture?.Sequence);
        pane.IgnorePictureCommand.Execute(null);
        Assert.False(pane.Reading);
    }

    [AvaloniaTheory]
    [InlineData("DL2XYZ", "574", "GuidedQso.OcrMatch")]
    [InlineData("W1AW", "", "GuidedQso.OtherContact")]
    public async Task GuidedPicture_ExistingFskKeepsSenderAndOnlyNeedsReport(string read, string report, string prompt)
    {
        var reader = new PictureReader();
        reader.Result.SetResult(new(new(read, "574"), new(read, "574")));
        var (main, session, _, history, _, _) = CreateMainViewModel(loader: GuidedLoader(), guidedCall: "PA1ABC", guidedOcr: reader);
        var pane = main.TxControls.GuidedQso;
        await pane.StartLiveCommand.ExecuteAsync("Caller");
        await SendLiveAsync(pane);
        Arrive(session, history, 1, "DL2XYZ");
        Assert.Equal("DL2XYZ", pane.SenderCall);
        Assert.Equal(report, pane.TheirReport);
        Assert.Equal(prompt, pane.PicturePrompt);
        Assert.True(pane.ShowPictureGuidance);
        Assert.Single(session.TransmitCalls);
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task GuidedPicture_AcceptCannotApproveAnIdAheadOfItsDispatcherPost(bool conflict)
    {
        var reader = new PictureReader();
        reader.Result.SetResult(new(new(conflict ? "W1AW" : null, "574"), new(null, "574")));
        var (main, session, _, history, _, _) = CreateMainViewModel(loader: GuidedLoader(), guidedCall: "PA1ABC", guidedOcr: reader);
        var pane = main.TxControls.GuidedQso;
        await pane.StartLiveCommand.ExecuteAsync("Caller");
        await SendLiveAsync(pane);
        PictureOnly(session, history, 1);
        Assert.Empty(pane.SenderCall);
        Assert.Equal("574", pane.TheirReport);
        session.RaiseStationIdDecoded(new("DL2XYZ", ReceptionSequence: 1));
        await pane.AcceptPictureCommand.ExecuteAsync(null);
        Dispatcher.UIThread.RunJobs();
        Assert.True(pane.Reading);
        Assert.Equal(conflict ? "" : "574", pane.TheirReport);
        Assert.Equal(conflict ? "GuidedQso.Conflict" : null, pane.Problem);
        Assert.Single(session.TransmitCalls);
    }

    [AvaloniaFact]
    public async Task GuidedPicture_LateFskCannotEraseWrongAddresseeAndArmAReply()
    {
        var radio = AutoRadio();
        var reader = new PictureReader();
        var header = new GuidedReading("W1AW", null, "K9XYZ");
        reader.Result.SetResult(new(header, header, OtherContact: true));
        var (main, session, _, history, _, _) = CreateMainViewModel(loader: GuidedLoader(), guidedCall: "PA1ABC",
            guidedRadio: radio, guidedOcr: reader);
        session.IsReceiving = true;
        session.GuidedRigToReturn = GuidedRig.Capture(radio);
        var pane = main.TxControls.GuidedQso;
        await pane.PreviewAutoCommand.ExecuteAsync(null);
        await pane.StartLiveCommand.ExecuteAsync("Responder");
        PictureOnly(session, history, 1);
        session.RaiseStationIdDecoded(new("W1AW", ReceptionSequence: 1));
        Dispatcher.UIThread.RunJobs();
        Assert.False(pane.Automatic);
        Assert.True(pane.ShowPictureGuidance);
        Assert.Equal("GuidedQso.OtherContact", pane.PicturePrompt);
        Assert.Contains("K9XYZ", pane.OcrComparison);
        Assert.Empty(session.GuidedReviews);
        Assert.Empty(session.TransmitCalls);
    }
}
