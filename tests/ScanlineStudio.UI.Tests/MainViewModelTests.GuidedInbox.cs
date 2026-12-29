using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using ScanlineStudio.Abstractions.Cw;
using ScanlineStudio.Abstractions.Imaging;

namespace ScanlineStudio.UI.Tests;

public sealed partial class MainViewModelTests
{
    private static ReceiveHistoryEntry LiveEntry(long sequence) => new($"rx-{sequence}",
        DateTimeOffset.UtcNow, TestMode.Id, $"rx-{sequence}.png", null, ReceiveDecodeState.Completed,
        DecodedCallsign: "WR0NG", DecodedNrRst: "595123") { ReceptionId = sequence };

    [AvaloniaFact]
    public void GuidedInbox_OnlyLiveCompletePicturesAndMatchingIdEventsAreEligible()
    {
        var (main, session, _, history, _, _) = CreateMainViewModel();
        var inbox = main.TxControls.GuidedQso.Inbox;
        for (var i = 1; i <= 4; i++)
        {
            session.IsLiveReceptionStart = i != 1;
            session.CurrentReceptionSequence = i;
            session.RaiseModeDetected(TestMode);
        }
        session.RaiseStationIdDecoded(new("PA1ABC", ReceptionSequence: 3));
        history.RaiseRecorded(LiveEntry(0));
        history.RaiseRecorded(LiveEntry(1));
        history.RaiseRecorded(LiveEntry(2) with { DecodeState = ReceiveDecodeState.Abandoned });
        history.RaiseRecorded(LiveEntry(4));
        history.RaiseRecorded(LiveEntry(3));
        history.RaiseRecorded(LiveEntry(3));
        Dispatcher.UIThread.RunJobs();
        Assert.Equal([4L, 3L], inbox.Pictures.Select(p => p.Sequence));
        Assert.Null(inbox.Pictures[0].Suggested);
        Assert.Equal("PA1ABC", inbox.Pictures[1].Suggested);
        session.RaiseCwIdDecoded(new(3, "DE DL2XYZ", "DL2XYZ", .9, 800, 28, CwDecoderBackend.Classical));
        Assert.True(session.CurrentGuidedIdentity?.Conflict == true, $"source = {session.CurrentGuidedIdentity}, starts {session.StartReceivingCallCount}");
        Dispatcher.UIThread.RunJobs();
        Assert.True(inbox.Pictures[1].Conflict, $"target = {inbox.Pictures[1].Label}");
        Assert.Null(inbox.Pictures[1].Suggested);
        session.RaiseStationIdDecoded(new("W1AW", ReceptionSequence: 4));
        session.ReceptionSourceEpoch++;
        Dispatcher.UIThread.RunJobs();
        Assert.Null(inbox.Pictures[0].Suggested);
        Assert.False(inbox.Eligible(inbox.Pictures[0]));
        Assert.Empty(session.TransmitCalls);
    }

    [AvaloniaFact]
    public void GuidedInbox_IgnoresDelayedPostsAcrossFile()
    {
        var (main, session, _, history, _, _) = CreateMainViewModel();
        var inbox = main.TxControls.GuidedQso.Inbox;
        session.IsLiveReceptionStart = true;
        session.CurrentReceptionSequence = 1;
        session.RaiseModeDetected(TestMode);
        history.RaiseRecorded(LiveEntry(1));
        session.ReceptionSourceEpoch++;
        Dispatcher.UIThread.RunJobs();
        Assert.Empty(inbox.Pictures);
    }

    [AvaloniaFact]
    public async Task GuidedInbox_RestartCannotRelabelPreviousPicture()
    {
        var (main, session, _, history, _, _) = CreateMainViewModel();
        var inbox = main.TxControls.GuidedQso.Inbox;
        await session.StartReceivingAsync();
        session.IsLiveReceptionStart = true;
        session.CurrentReceptionSequence = 1;
        session.RaiseModeDetected(TestMode);
        history.RaiseRecorded(LiveEntry(1));
        Dispatcher.UIThread.RunJobs();
        Assert.Null(Assert.Single(inbox.Pictures).Suggested);
        await session.StopReceivingAsync();
        await session.StartReceivingAsync();
        session.RaiseStationIdDecoded(new("PA1ABC", ReceptionSequence: 1));
        Dispatcher.UIThread.RunJobs();
        Assert.DoesNotContain(inbox.Pictures, p => p.Suggested == "PA1ABC" && inbox.Eligible(p));
    }
}
