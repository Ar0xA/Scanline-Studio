using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using ScanlineStudio.Abstractions.Cw;
using ScanlineStudio.Application;

namespace ScanlineStudio.UI.Tests;

public sealed partial class MainViewModelTests
{
    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task GuidedCw_OffersOnlyAddressedWholeReportAndPreservesManualEdits(bool edit)
    {
        var (main, session, _, history, _, _) = CreateMainViewModel(loader: GuidedLoader(), guidedCall: "PA1ABC");
        var pane = main.TxControls.GuidedQso;
        await pane.StartLiveCommand.ExecuteAsync("Caller");
        await SendLiveAsync(pane);
        Arrive(session, history, 1, "DL2XYZ");
        await ReadLiveAsync(pane);
        Assert.False(pane.CanUseCw);
        session.RaiseCwIdDecoded(new(1, "DE DL2XYZ PA1ABC UR 574 K", "DL2XYZ", .9, 800, 28, CwDecoderBackend.Classical));
        Dispatcher.UIThread.RunJobs();
        Assert.True(pane.CanUseCw);
        Assert.Empty(pane.TheirReport);
        pane.UseCwCommand.Execute(null);
        Assert.Equal("574", pane.TheirReport);
        Assert.False(pane.CanUseCw);
        if (edit) pane.TheirReport = "584";
        session.RaiseStationIdDecoded(new("K1ABC", ReceptionSequence: 1));
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(edit ? "584" : "", pane.TheirReport);
        Assert.False(pane.CanUseCw);
        await pane.AcceptPictureCommand.ExecuteAsync(null);
        Assert.Equal(QsoTurn.Report, pane.Turn);
        Assert.Single(session.TransmitCalls);
    }

    [AvaloniaTheory]
    [InlineData("DE DL2XYZ OTHER1 R 574 K")]
    [InlineData("DE DL2XYZ PA1ABC R 574")]
    [InlineData("DE DL2XYZ PA1ABC UR 574 K")]
    [InlineData("DE OTHER1 PA1ABC R 574 K")]
    public async Task GuidedCw_IgnoresWrongPartyStepOrTruncation(string text)
    {
        var (main, session, _, history, _, _) = CreateMainViewModel(loader: GuidedLoader(), guidedCall: "PA1ABC");
        var pane = main.TxControls.GuidedQso;
        await pane.StartLiveCommand.ExecuteAsync("Responder");
        Arrive(session, history, 1, "DL2XYZ");
        await ReadLiveAsync(pane);
        await pane.AcceptPictureCommand.ExecuteAsync(null);
        pane.Report = "564";
        await SendLiveAsync(pane);
        Arrive(session, history, 2, "DL2XYZ");
        session.RaiseCwIdDecoded(new(2, text, "DL2XYZ", .9, 800, 28, CwDecoderBackend.Classical));
        Dispatcher.UIThread.RunJobs();
        await ReadLiveAsync(pane);
        Assert.False(pane.CanUseCw);
        pane.UseCwCommand.Execute(null);
        Assert.Empty(pane.TheirReport);
    }

    [AvaloniaFact]
    public async Task GuidedCw_PrefixFromCompleteMessageNeedsExplicitReportAndAcknowledgement()
    {
        var (main, session, _, history, _, _) = CreateMainViewModel(loader: GuidedLoader(), guidedCall: "PA1ABC");
        var pane = main.TxControls.GuidedQso;
        await pane.StartLiveCommand.ExecuteAsync("Responder");
        Arrive(session, history, 1, "EA8/DL2XYZ");
        await ReadLiveAsync(pane);
        await pane.AcceptPictureCommand.ExecuteAsync(null);
        pane.Report = "564";
        await SendLiveAsync(pane);
        session.CurrentReceptionSequence = 2;
        session.RaiseModeDetected(TestMode);
        session.RaiseCwIdDecoded(new(2, "DE EA8/DL2XYZ PA1ABC R 574 K", null, .9, 800, 28, CwDecoderBackend.Classical));
        history.RaiseRecorded(LiveEntry(2));
        Dispatcher.UIThread.RunJobs();
        await ReadLiveAsync(pane);
        Assert.Equal("EA8/DL2XYZ", pane.SenderCall);
        pane.UseCwCommand.Execute(null);
        Assert.Equal("574", pane.TheirReport);
        pane.SenderCall = "G3TEST";
        Assert.Empty(pane.TheirReport);
        pane.SenderCall = "EA8/DL2XYZ";
        pane.UseCwCommand.Execute(null);
        await pane.AcceptPictureCommand.ExecuteAsync(null);
        Assert.True(pane.ReadAck);
        pane.ConfirmedR = true;
        await pane.AcceptPictureCommand.ExecuteAsync(null);
        Assert.Contains("R 574", pane.OutgoingText);
        Assert.Single(session.TransmitCalls);
    }
}
