using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using ScanlineStudio.Abstractions.Radio;
using ScanlineStudio.Application;
using ScanlineStudio.Settings;

namespace ScanlineStudio.UI.Tests;

public sealed partial class MainViewModelTests
{
    [AvaloniaFact]
    public async Task GuidedUsability_ReopeningCurrentPicturePreservesEditsAndShowsFieldAdvice()
    {
        var reader = new PictureReader();
        reader.Result.SetResult(new(new("DL2XYZ", "585"), new("DL2XYZ", "575"), Identified: true));
        var (main, session, _, history, _, _) = CreateMainViewModel(loader: GuidedLoader(), guidedCall: "PA1ABC", guidedOcr: reader);
        var pane = main.TxControls.GuidedQso;
        await pane.StartLiveCommand.ExecuteAsync("Responder");
        Arrive(session, history, 1, "DL2XYZ");
        Assert.Equal("GuidedQso.ConfirmCqFrom", pane.AcceptLabel);
        await pane.AcceptPictureCommand.ExecuteAsync(null);
        pane.Report = "574";
        await SendLiveAsync(pane);
        PictureOnly(session, history, 2);
        Assert.Equal("GuidedQso.ReportSplit", pane.ReportAdvice);
        pane.TheirReport = "585";
        Assert.Null(pane.ReportAdvice);
        pane.ConfirmedR = true;
        pane.Echo = "595";
        await pane.AcceptPictureCommand.ExecuteAsync(null);
        Assert.False(pane.CanLoadPicture);
        await pane.LoadPictureCommand.ExecuteAsync(null);
        Assert.Equal(2, reader.Reads);
        Assert.True(pane.ConfirmedR);
        Assert.Equal("585", pane.TheirReport);
        Assert.Equal("595", pane.Echo);
        Assert.Equal("GuidedQso.EchoMismatch", pane.EchoAdvice);
        Assert.Null(pane.FooterProblem);
        pane.Echo = "574";
        Assert.Null(pane.EchoAdvice);
        await pane.AcceptPictureCommand.ExecuteAsync(null);
        await SendLiveAsync(pane);
        Assert.Equal("GuidedQso.NextLog", pane.LogHint);
        pane.FinishCommand.Execute(null);
        Assert.Equal("GuidedQso.Unsaved", pane.LogHint);
        await pane.ReviewLogCommand.ExecuteAsync(null);
        Assert.Null(pane.LogHint);
    }

    [AvaloniaFact]
    public async Task GuidedUsability_DisputedPictureRequiresDeliberateCorrectionForThatPictureOnly()
    {
        var radio = AutoRadio();
        var reader = new PictureReader();
        var header = new GuidedReading("DL2XYZ", null, "W1AW");
        reader.Result.SetResult(new(header, header, OtherContact: true));
        var (main, session, _, history, _, _) = CreateMainViewModel(loader: GuidedLoader(), guidedCall: "PA1ABC",
            guidedRadio: radio, guidedOcr: reader);
        session.IsReceiving = true;
        session.GuidedRigToReturn = GuidedRig.Capture(radio);
        var pane = main.TxControls.GuidedQso;
        await pane.PreviewAutoCommand.ExecuteAsync(null);
        await pane.StartLiveCommand.ExecuteAsync("Responder");
        Assert.True(pane.Automatic);
        Arrive(session, history, 1, "DL2XYZ");
        Assert.False(pane.Automatic);
        Assert.False(pane.ShowPictureFields);
        Assert.Equal("GuidedQso.IgnoreWait", pane.IgnoreLabel);
        await pane.AcceptPictureCommand.ExecuteAsync(null);
        Assert.True(pane.NeedsCorrection);
        pane.CorrectPictureCommand.Execute(null);
        Assert.True(pane.ShowPictureFields);
        Assert.Equal("GuidedQso.OtherContact", pane.PicturePrompt);
        Assert.True(pane.CanAcceptPicture);
        pane.IgnorePictureCommand.Execute(null);
        Arrive(session, history, 2, "DL2XYZ");
        Assert.False(pane.CanAcceptPicture);
        pane.CorrectPictureCommand.Execute(null);
        await pane.AcceptPictureCommand.ExecuteAsync(null);
        Assert.True(pane.ManualSendStep);
        Assert.Empty(session.GuidedReviews);
        Assert.Empty(session.TransmitCalls);
    }

    [AvaloniaTheory]
    [InlineData("rx")]
    [InlineData("meter")]
    [InlineData("fsk")]
    [InlineData("sound")]
    public async Task GuidedUsability_AutoPreviewExplainsMissingPrerequisitesAndCanBeRefreshed(string missing)
    {
        var radio = AutoRadio();
        var (main, session, _, _, _, _) = CreateMainViewModel(guidedRadio: radio, guidedCall: "PA1ABC");
        var pane = main.TxControls.GuidedQso;
        session.IsReceiving = missing != "rx";
        if (missing == "meter") radio.Capabilities = RadioCapabilities.PttControl;
        var id = session.StationIdTransmitOptionsToReturn;
        session.StationIdTransmitOptionsToReturn = id with { FskIdEnabled = missing != "fsk", SoundFileIdEnabled = missing == "sound" };
        await pane.PreviewAutoCommand.ExecuteAsync(null);
        Assert.True(pane.PreviewAutomatic);
        Assert.False(pane.CanStartLive);
        Assert.Equal("GuidedQso.AutoNeeds", pane.AutoRequirements);
        await pane.StartLiveCommand.ExecuteAsync("Caller");
        Assert.True(pane.Idle);
        Assert.False(pane.Automatic);
        session.IsReceiving = true;
        session.StationIdTransmitOptionsToReturn = id;
        radio.Capabilities |= RadioCapabilities.SignalMeter;
        await pane.RefreshAutoCommand.ExecuteAsync(null);
        Assert.True(pane.CanStartLive);
        Assert.Equal("GuidedQso.AutoReady", pane.AutoRequirements);
        Assert.Empty(session.GuidedReviews);
        Assert.Empty(session.TransmitCalls);
    }

    [AvaloniaFact]
    public async Task GuidedUsability_AutomaticPreviewCannotBeUsedWithAnotherStation()
    {
        using var store = new FakeSettingsStore();
        var (main, session, _, _, _, _) = CreateMainViewModel(store: store, guidedRadio: AutoRadio(), guidedCall: "PA1ABC");
        var pane = main.TxControls.GuidedQso;
        session.IsReceiving = true;
        await pane.PreviewAutoCommand.ExecuteAsync(null);
        Assert.True(pane.CanStartLive);
        store.Settings = store.Settings.WithSection(OperatorSettings.SectionKey, new OperatorSettings { Callsign = "W1AW" },
            OperatorSettingsJsonContext.Default.OperatorSettings);
        await pane.StartLiveCommand.ExecuteAsync("Responder");
        Assert.False(pane.Automatic);
        Assert.True(pane.Idle);
        Assert.Empty(session.TransmitCalls);
    }

    [AvaloniaFact]
    public async Task GuidedUsability_PttWarningTakesPrecedenceOverConflictingId()
    {
        var (main, session, _, history, _, _) = CreateMainViewModel(loader: GuidedLoader(), guidedCall: "PA1ABC");
        var pane = main.TxControls.GuidedQso;
        await pane.StartLiveCommand.ExecuteAsync("Responder");
        PictureOnly(session, history, 1);
        pane.SenderCall = "DL2XYZ";
        await pane.AcceptPictureCommand.ExecuteAsync(null);
        session.RaiseStationIdDecoded(new("W1AW", ReceptionSequence: 1));
        Dispatcher.UIThread.RunJobs();
        Assert.Contains("W1AW", pane.FooterProblem);
        session.RaisePttFailure();
        Dispatcher.UIThread.RunJobs();
        Assert.False(pane.EditorEnabled);
        Assert.Null(pane.FooterProblem);
        Assert.False(pane.CanChangePicture);
        session.CanRecoverPtt = true;
        await pane.RetryPttReleaseCommand.ExecuteAsync(null);
        Assert.True(pane.Idle);
        Assert.True(pane.EditorEnabled);
        Assert.Empty(session.TransmitCalls);
    }

    [AvaloniaFact]
    public async Task GuidedUsability_PttWarningCancelsQueuedTurnBeforeRecovery()
    {
        var radio = AutoRadio();
        var (main, session, _, _, _, _) = CreateMainViewModel(guidedRadio: radio, guidedCall: "PA1ABC");
        session.IsReceiving = true;
        session.GuidedRigToReturn = GuidedRig.Capture(radio);
        var pane = main.TxControls.GuidedQso;
        await pane.PreviewAutoCommand.ExecuteAsync(null);
        var waiting = pane.StartLiveCommand.ExecuteAsync("Caller");
        Assert.True(pane.Automatic);
        session.RaisePttFailure();
        Dispatcher.UIThread.RunJobs();
        await waiting.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.False(pane.Automatic);
        Assert.True(pane.RetryPttReleaseCommand.CanExecute(null));
        Assert.False(pane.CanSend);
        Assert.Empty(session.TransmitCalls);
    }
}
