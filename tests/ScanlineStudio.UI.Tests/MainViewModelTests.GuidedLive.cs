using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Microsoft.Extensions.Time.Testing;
using ScanlineStudio.Abstractions.Imaging;
using ScanlineStudio.Abstractions.Cw;
using ScanlineStudio.Abstractions.Radio;
using ScanlineStudio.Application;
using ScanlineStudio.Core.Imaging;
using ScanlineStudio.UI.ViewModels;

namespace ScanlineStudio.UI.Tests;

public sealed partial class MainViewModelTests
{
    private static FakeImageFileLoader GuidedLoader() =>
        new() { ResultToReturn = new ArrayImageSource(1, 1, new Rgb24[] { new(18, 30, 42) }) };

    private static void Arrive(FakeSstvSessionService session, FakeReceiveHistoryStore history, long seq, string call)
    {
        session.CurrentReceptionSequence = seq;
        session.IsLiveReceptionStart = true;
        session.RaiseModeDetected(TestMode);
        session.RaiseStationIdDecoded(new(call, ReceptionSequence: seq));
        history.RaiseRecorded(LiveEntry(seq));
        Dispatcher.UIThread.RunJobs();
    }

    private static async Task ReadLiveAsync(GuidedQsoPaneViewModel pane)
    {
        pane.SelectedPicture = Assert.Single(pane.Inbox.Pictures);
        await pane.LoadPictureCommand.ExecuteAsync(null);
        Assert.True(pane.Reading);
        Assert.Empty(pane.TheirReport);
        Assert.False(pane.ConfirmedR);
    }

    private static async Task SendLiveAsync(GuidedQsoPaneViewModel pane)
    {
        Assert.False(pane.CanSend);
        Assert.True(pane.CanReview);
        await pane.ReviewCommand.ExecuteAsync(null);
        Assert.True(pane.CanSend);
        await pane.SendCommand.ExecuteAsync(null);
        Assert.False(pane.CanSend);
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task GuidedLive_BothRolesRequireApprovalAndKeepOneAccurateDraft(bool caller)
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 31, 23, 59, 58, TimeSpan.Zero));
        var (main, session, _, history, _, _) = CreateMainViewModel(loader: GuidedLoader(), guidedCall: "PA1ABC", clock: clock);
        var pane = main.TxControls.GuidedQso;
        var editor = main.ActiveEditor;
        main.SelectedTabIndex = MainViewModel.GuidedQsoTabIndex;
        await main.Tour.EndCommand.ExecuteAsync(null);
        await pane.StartLiveCommand.ExecuteAsync(caller ? "Caller" : "Responder");
        Assert.True(pane.Live);
        await pane.AdvanceCommand.ExecuteAsync(null);
        await pane.SendCommand.ExecuteAsync(null);
        Assert.Equal(QsoTurn.Cq, pane.Turn);
        Assert.Empty(session.TransmitCalls);
        if (caller)
        {
            await pane.ReviewCommand.ExecuteAsync(null);
            session.TransmitGate = new();
            var interrupted = pane.SendCommand.ExecuteAsync(null);
            main.TxControls.StopTransmitCommand.Execute(null);
            session.TransmitGate.SetResult();
            await interrupted;
            Assert.Equal("GuidedQso.Unsent", pane.Problem);
            session.TransmitGate = null;
            clock.Advance(TimeSpan.FromSeconds(4));
            await SendLiveAsync(pane);
            clock.Advance(TimeSpan.FromMinutes(2));
        }
        Arrive(session, history, 1, "DL2XYZ");
        await ReadLiveAsync(pane);
        Assert.Equal("DL2XYZ", pane.SenderCall);
        if (caller)
        {
            await pane.AcceptPictureCommand.ExecuteAsync(null);
            Assert.Equal(QsoTurn.Report, pane.Turn);
            pane.TheirReport = "574";
        }
        await pane.AcceptPictureCommand.ExecuteAsync(null);
        Assert.True(pane.NeedsReport);
        Assert.Empty(pane.Report);
        Assert.False(pane.CanReview);
        pane.Report = "564";
        await pane.ReviewCommand.ExecuteAsync(null);
        Assert.True(pane.CanSend);
        pane.Report = "585";
        Assert.False(pane.CanSend);
        await SendLiveAsync(pane);
        Assert.Equal(caller ? GuidedIdentification.Station : GuidedIdentification.Fsk, session.GuidedReviews.Last());
        Assert.Empty(pane.Inbox.Pictures);
        Arrive(session, history, 2, "DL2XYZ");
        await ReadLiveAsync(pane);
        if (!caller) pane.TheirReport = "574";
        await pane.AcceptPictureCommand.ExecuteAsync(null);
        Assert.True(pane.ReadAck);
        pane.ConfirmedR = true;
        pane.Echo = "595";
        await pane.AcceptPictureCommand.ExecuteAsync(null);
        Assert.Equal("GuidedQso.CheckAck", pane.Problem);
        pane.Echo = "585";
        await pane.AcceptPictureCommand.ExecuteAsync(null);
        if (!caller) await SendLiveAsync(pane);
        Assert.True(pane.CanFinish);
        if (caller) await SendLiveAsync(pane);
        else pane.FinishCommand.Execute(null);
        Assert.True(pane.CanLog);
        Assert.Equal(caller ? 4 : 2, session.TransmitCalls.Count);
        Assert.Same(editor, main.ActiveEditor);
        main.Logbook.FormCallsign = "UNSAVED";
        main.Logbook.ConfirmRequested = _ => Task.FromResult(false);
        await pane.ReviewLogCommand.ExecuteAsync(null);
        Assert.True(pane.CanLog);
        Assert.Equal("UNSAVED", main.Logbook.FormCallsign);
        main.Logbook.ConfirmRequested = _ => Task.FromResult(true);
        await pane.ReviewLogCommand.ExecuteAsync(null);
        Assert.False(pane.CanLog);
        Assert.Equal(MainViewModel.LogbookTabIndex, main.SelectedTabIndex);
        Assert.Equal("DL2XYZ", main.Logbook.FormCallsign);
        if (caller) Assert.Equal(new DateTimeOffset(2027, 1, 1, 0, 0, 2, TimeSpan.Zero), main.Logbook.FormStartUtc);
        Assert.Equal("574", main.Logbook.FormRstReceived);
        Assert.Equal("585", main.Logbook.FormRstSent);
        main.Logbook.FormRstReceived = "584";
        await pane.ReviewLogCommand.ExecuteAsync(null);
        Assert.Equal("584", main.Logbook.FormRstReceived);
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GuidedLive_CanReplaceAnUnsentReplyAndRevokeItsApproval(bool stop)
    {
        var (main, session, _, history, _, _) = CreateMainViewModel(loader: GuidedLoader(), guidedCall: "PA1ABC");
        var pane = main.TxControls.GuidedQso;
        await pane.StartLiveCommand.ExecuteAsync("Responder");
        Arrive(session, history, 1, "DL2XYZ");
        await ReadLiveAsync(pane);
        await pane.AcceptPictureCommand.ExecuteAsync(null);
        pane.Report = "564";
        await pane.ReviewCommand.ExecuteAsync(null);
        if (stop)
        {
            session.TransmitGate = new();
            var attempt = pane.SendCommand.ExecuteAsync(null);
            await pane.ChangePictureCommand.ExecuteAsync(null);
            Assert.Equal(QsoTurn.Report, pane.Turn);
            main.TxControls.StopTransmitCommand.Execute(null);
            session.TransmitGate.SetResult();
            await attempt;
            session.TransmitGate = null;
        }
        Assert.True(pane.CanChangePicture);
        Arrive(session, history, 2, "G3TEST");
        await pane.ChangePictureCommand.ExecuteAsync(null);
        Assert.False(pane.CanSend);
        Assert.False(pane.Reading);
        Assert.Equal(1, pane.SelectedPicture?.Sequence);
        Assert.Null(pane.Incoming);
        Assert.Null(pane.Outgoing);
        Assert.Empty(pane.Report);
        pane.SelectedPicture = pane.Inbox.Pictures.Single(p => p.Sequence == 2);
        await pane.LoadPictureCommand.ExecuteAsync(null);
        await pane.AcceptPictureCommand.ExecuteAsync(null);
        pane.Report = "585";
        Assert.Contains("G3TEST DE PA1ABC", pane.OutgoingText);
        await SendLiveAsync(pane);
        Assert.False(pane.CanChangePicture);
        await pane.ChangePictureCommand.ExecuteAsync(null);
        Assert.Equal(QsoTurn.ConfirmAndReport, pane.Turn);
        Assert.Empty(pane.Inbox.Pictures);
    }

    [AvaloniaFact]
    public async Task GuidedLive_ChangingClosingPicturePreservesReportsAndLeavesNextCallerAvailable()
    {
        var (main, session, _, history, _, _) = CreateMainViewModel(loader: GuidedLoader(), guidedCall: "PA1ABC");
        var pane = main.TxControls.GuidedQso;
        await pane.StartLiveCommand.ExecuteAsync("Caller");
        await SendLiveAsync(pane);
        Arrive(session, history, 1, "DL2XYZ");
        await ReadLiveAsync(pane);
        pane.TheirReport = "573";
        await pane.AcceptPictureCommand.ExecuteAsync(null);
        pane.Report = "585";
        await SendLiveAsync(pane);
        Arrive(session, history, 2, "DL2XYZ");
        await ReadLiveAsync(pane);
        pane.ConfirmedR = true;
        await pane.AcceptPictureCommand.ExecuteAsync(null);
        await pane.ChangePictureCommand.ExecuteAsync(null);
        Assert.Equal(QsoTurn.ConfirmAndClose, pane.Turn);
        Assert.Contains("R 573", pane.PreviewText);
        await ReadLiveAsync(pane);
        pane.ConfirmedR = true;
        pane.Echo = "585";
        await pane.AcceptPictureCommand.ExecuteAsync(null);
        Arrive(session, history, 3, "G3TEST");
        pane.FinishCommand.Execute(null);
        Assert.Equal(3, Assert.Single(pane.Inbox.Pictures).Sequence);
        Assert.False(pane.CanChangePicture);
        Assert.True(pane.CanLog);
        await pane.ReviewLogCommand.ExecuteAsync(null);
        Assert.Equal("DL2XYZ", main.Logbook.FormCallsign);
        Assert.Equal("573", main.Logbook.FormRstReceived);
        Assert.Equal("585", main.Logbook.FormRstSent);
    }

    [AvaloniaTheory]
    [InlineData(true, "584", "584")]
    [InlineData(false, null, "595")]
    [InlineData(false, "", "")]
    [InlineData(true, "599", "")]
    public async Task GuidedLive_OptionalDefaultSeedsOnlyOurReportOnce(bool caller, string? configured, string expected)
    {
        var (main, session, _, history, _, _) = CreateMainViewModel(
            loader: GuidedLoader(), guidedCall: "PA1ABC", guidedDefault: configured);
        var pane = main.TxControls.GuidedQso;
        await pane.SetupCommand.ExecuteAsync(null);
        Assert.False(pane.PrefillReport);
        pane.PrefillReport = true;
        await pane.SaveSetupCommand.ExecuteAsync(null);
        pane.PrefillReport = false;
        await pane.StartLiveCommand.ExecuteAsync(caller ? "Caller" : "Responder");
        Assert.True(pane.PrefillReport);
        if (caller) await SendLiveAsync(pane);
        Arrive(session, history, 1, "DL2XYZ");
        await ReadLiveAsync(pane);
        if (caller) pane.TheirReport = "573";
        await pane.AcceptPictureCommand.ExecuteAsync(null);
        Assert.True(pane.NeedsReport);
        Assert.Equal(expected, pane.Report);
        Assert.Equal(expected.Length != 0, pane.MatchesDefault);
        Assert.Equal(expected.Length != 0, pane.CanReview);
        pane.Report = "564";
        await pane.ReviewCommand.ExecuteAsync(null);
        Assert.False(pane.MatchesDefault);
        Assert.Contains("UR RSV 564", pane.OutgoingText);
        if (caller) Assert.Contains("R 573", pane.OutgoingText);
        pane.Report = "";
        Assert.False(pane.CanSend);
        Assert.False(pane.CanReview);
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task GuidedLive_LateConflictRequiresACallFromTheOperator(bool edited)
    {
        var (main, session, _, history, _, _) = CreateMainViewModel(loader: GuidedLoader(), guidedCall: "PA1ABC");
        var pane = main.TxControls.GuidedQso;
        await pane.StartLiveCommand.ExecuteAsync("Responder");
        Arrive(session, history, 1, "DL2XYZ");
        await ReadLiveAsync(pane);
        if (edited) pane.SenderCall = "G3TEST";
        session.RaiseCwIdDecoded(new(1, "DE G3TEST", "G3TEST", .9, 800, 28, CwDecoderBackend.Classical));
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(edited ? "G3TEST" : "", pane.SenderCall);
        await pane.AcceptPictureCommand.ExecuteAsync(null);
        if (!edited)
        {
            Assert.True(pane.Reading);
            pane.SenderCall = "G3TEST";
            await pane.AcceptPictureCommand.ExecuteAsync(null);
        }
        Assert.Equal(QsoTurn.Report, pane.Turn);
        Assert.True(pane.CanUseDefault);
        pane.UseDefaultCommand.Execute(null);
        Assert.Equal("595", pane.Report);
        Assert.Contains("G3TEST DE PA1ABC", pane.OutgoingText);
        await pane.ReviewCommand.ExecuteAsync(null);
        Assert.True(pane.CanSend);
        await main.LoadOperatorSettingsAsync();
        Assert.False(pane.CanSend);
        await pane.SendCommand.ExecuteAsync(null);
        Assert.Empty(session.TransmitCalls);
    }

    [AvaloniaFact]
    public async Task GuidedLive_RigDriftRevokesReviewEvenBeforeQueuedPollIsProcessed()
    {
        using var radio = new FakeRadioSessionService();
        var original = new RadioState(14230000, RadioMode.Usb, false, -20, DateTimeOffset.UtcNow);
        radio.LastKnownState = original;
        var (main, session, _, _, _, _) = CreateMainViewModel(guidedCall: "PA1ABC", guidedRadio: radio);
        session.GuidedRigToReturn = GuidedRig.Capture(radio);
        var pane = main.TxControls.GuidedQso;
        await pane.StartLiveCommand.ExecuteAsync("Caller");
        await pane.ReviewCommand.ExecuteAsync(null);
        radio.Push(original with { SignalStrengthDb = -3 });
        Dispatcher.UIThread.RunJobs();
        Assert.True(pane.CanSend);
        radio.PushConnectionEvent(new(RadioConnectionState.Disconnected, null, null, DateTimeOffset.UtcNow));
        Dispatcher.UIThread.RunJobs();
        Assert.False(pane.CanSend);
        await pane.ReviewCommand.ExecuteAsync(null);
        Assert.True(pane.CanSend);
        radio.Push(original with { Mode = RadioMode.Lsb });
        Dispatcher.UIThread.RunJobs();
        Assert.False(pane.CanSend);
        await pane.ReviewCommand.ExecuteAsync(null);
        Assert.True(pane.CanSend);
        radio.LastKnownState = original with { FrequencyHz = 14233000 };
        await pane.SendCommand.ExecuteAsync(null);
        Assert.False(pane.CanSend);
        Assert.Empty(session.TransmitCalls);
    }

    [AvaloniaFact]
    public async Task GuidedLive_ChangingReplyIdRequiresNewReviewAndStationFallbackIsExplicit()
    {
        var (main, session, _, history, _, _) = CreateMainViewModel(loader: GuidedLoader(), guidedCall: "PA1ABC");
        var pane = main.TxControls.GuidedQso;
        await pane.StartLiveCommand.ExecuteAsync("Responder");
        Arrive(session, history, 1, "DL2XYZ");
        await ReadLiveAsync(pane);
        await pane.AcceptPictureCommand.ExecuteAsync(null);
        pane.Report = "564";
        await pane.ReviewCommand.ExecuteAsync(null);
        pane.ReplyIdIndex = 1;
        Assert.False(pane.CanSend);
        await pane.ReviewCommand.ExecuteAsync(null);
        pane.ReplyIdIndex = 2;
        Assert.False(pane.CanSend);
        await pane.ReviewCommand.ExecuteAsync(null);
        pane.StationIds = true;
        Assert.False(pane.CanSend);
        await pane.ReviewCommand.ExecuteAsync(null);
        Assert.Equal([GuidedIdentification.Fsk, GuidedIdentification.Cw, GuidedIdentification.Both,
            GuidedIdentification.Station], session.GuidedReviews);
        Assert.Empty(session.TransmitCalls);
    }

    [AvaloniaFact]
    public async Task GuidedLive_StopEvenWhenPlaybackReturnsNormallyRequiresNewReview()
    {
        var (main, session, _, history, _, _) = CreateMainViewModel(loader: GuidedLoader(), guidedCall: "PA1ABC");
        var pane = main.TxControls.GuidedQso;
        await pane.StartLiveCommand.ExecuteAsync("Caller");
        session.GuidedUnavailable = true;
        await pane.ReviewCommand.ExecuteAsync(null);
        Assert.False(pane.CanSend);
        session.GuidedUnavailable = false;
        await pane.ReviewCommand.ExecuteAsync(null);
        session.TransmitGate = new();
        var attempt = pane.SendCommand.ExecuteAsync(null);
        Assert.True(main.TxControls.IsTransmitting);
        pane.ResetCommand.Execute(null);
        await pane.SendCommand.ExecuteAsync(null);
        Assert.Single(session.TransmitCalls);
        main.TxControls.StopTransmitCommand.Execute(null);
        session.TransmitGate.SetResult();
        await attempt;
        Assert.False(pane.CanSend);
        Assert.Equal("GuidedQso.Unsent", pane.Problem);
        Assert.Equal(QsoTurn.Cq, pane.Turn);
        session.TransmitGate = null;
        session.CurrentReceptionSequence = 1;
        await SendLiveAsync(pane);
        Arrive(session, history, 1, "OLD1");
        Assert.Empty(pane.Inbox.Pictures);
        Arrive(session, history, 2, "NEW2");
        await ReadLiveAsync(pane);
        Assert.Equal("NEW2", pane.SenderCall);
    }

    [AvaloniaFact]
    public async Task GuidedLive_LoadInterruptedByReplayCannotAdvance()
    {
        var loader = GuidedLoader();
        var (main, session, _, history, _, _) = CreateMainViewModel(loader: loader, guidedCall: "PA1ABC");
        var pane = main.TxControls.GuidedQso;
        await pane.StartLiveCommand.ExecuteAsync("Responder");
        Arrive(session, history, 1, "DL2XYZ");
        pane.IgnorePictureCommand.Execute(null);
        pane.SelectedPicture = Assert.Single(pane.Inbox.Pictures);
        loader.UseManualGating = true;
        var load = pane.LoadPictureCommand.ExecuteAsync(null);
        session.ReceptionSourceEpoch++;
        Assert.Single(loader.PendingLoads).SetResult(loader.ResultToReturn!);
        await load;
        await pane.AcceptPictureCommand.ExecuteAsync(null);
        Assert.False(pane.Reading);
        Assert.Equal(QsoTurn.Cq, pane.Turn);
        Assert.Empty(session.TransmitCalls);
    }

    [AvaloniaFact]
    public async Task GuidedLive_NoPracticeFallbackForUnsetStation()
    {
        var (main, session, _, _, _, _) = CreateMainViewModel();
        var pane = main.TxControls.GuidedQso;
        await pane.StartLiveCommand.ExecuteAsync("Caller");
        Assert.False(pane.Live);
        Assert.Equal("GuidedQso.SetCall", pane.Problem);
        await pane.SendCommand.ExecuteAsync(null);
        Assert.Empty(session.TransmitCalls);
    }

    [AvaloniaFact]
    public async Task GuidedLive_UnconfirmedReleaseBlocksRepeatAndAdvance()
    {
        var (main, session, _, _, _, _) = CreateMainViewModel(loader: GuidedLoader(), guidedCall: "PA1ABC");
        var pane = main.TxControls.GuidedQso;
        await pane.StartLiveCommand.ExecuteAsync("Caller");
        await pane.ReviewCommand.ExecuteAsync(null);
        session.TransmitGate = new();
        var attempt = pane.SendCommand.ExecuteAsync(null);
        session.RaiseTransmitProgress(new(0.9, TimeSpan.FromSeconds(9), TimeSpan.FromSeconds(10)));
        session.RaisePttFailure();
        Dispatcher.UIThread.RunJobs();
        Assert.True(pane.ReleaseUnconfirmed);
        Assert.False(pane.RetryPttReleaseCommand.CanExecute(null));
        session.TransmitGate.SetException(new PttReleaseUnconfirmedException());
        await attempt;
        Assert.True(pane.ReleaseUnconfirmed);
        Assert.Equal(QsoTurn.Cq, pane.Turn);
        Assert.False(pane.CanReview);
        await pane.ReviewCommand.ExecuteAsync(null);
        await pane.SendCommand.ExecuteAsync(null);
        Assert.Single(session.TransmitCalls);
        session.TransmitGate = null;
        var entry = Assert.Single(main.TxControls.SentFrames);
        main.SelectedTabIndex = MainViewModel.TransmitTabIndex;
        Assert.False(main.TxControls.ResendSentFrameCommand.CanExecute(entry));
        await main.TxControls.ResendSentFrameCommand.ExecuteAsync(entry);
        Assert.Single(session.TransmitCalls);
        pane.ResetCommand.Execute(null);
        Assert.True(pane.ReleaseUnconfirmed);
        Assert.True(main.TxControls.StopTransmitCommand.CanExecute(null));
        main.TxControls.StopTransmitCommand.Execute(null);
        Assert.Equal(1, session.RecoveryRequests);
        Assert.True(pane.RecoveryFailed);
        Assert.True(pane.ReleaseUnconfirmed);
        session.CanRecoverPtt = true;
        await pane.RetryPttReleaseCommand.ExecuteAsync(null);
        Assert.Equal(2, session.RecoveryRequests);
        Assert.False(pane.ReleaseUnconfirmed);
        Assert.False(pane.RecoveryFailed);
        Assert.Null(main.TxControls.ErrorMessage);
        Assert.False(pane.Active);
        Assert.True(main.TxControls.ResendSentFrameCommand.CanExecute(entry));
        Assert.Single(session.TransmitCalls);
    }

    [AvaloniaFact]
    public async Task GuidedLive_PromptReplyBeforeDispatcherCleanupSurvives()
    {
        var (main, session, _, history, _, _) = CreateMainViewModel(loader: GuidedLoader(), guidedCall: "PA1ABC");
        var pane = main.TxControls.GuidedQso;
        await pane.StartLiveCommand.ExecuteAsync("Caller");
        await pane.ReviewCommand.ExecuteAsync(null);
        session.CurrentReceptionSequence = 1;
        session.TransmitGate = new();
        var attempt = pane.SendCommand.ExecuteAsync(null);
        Assert.Single(session.TransmitCalls);
        session.CurrentReceptionSequence = 2;
        session.IsLiveReceptionStart = true;
        session.RaiseModeDetected(TestMode);
        session.TransmitGate.SetResult();
        await attempt;
        Assert.True(pane.Listening);
        session.RaiseStationIdDecoded(new("DL2XYZ", ReceptionSequence: 2));
        history.RaiseRecorded(LiveEntry(2));
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(2, Assert.Single(pane.Inbox.Pictures).Sequence);
    }
}
