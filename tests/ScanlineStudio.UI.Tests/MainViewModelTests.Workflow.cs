using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using ScanlineStudio.Abstractions.Imaging;
using ScanlineStudio.Abstractions.Sstv;
using ScanlineStudio.Application;
using ScanlineStudio.UI.ViewModels;

namespace ScanlineStudio.UI.Tests;

public sealed partial class MainViewModelTests
{
    private static void BeginReception(MainViewModel vm, FakeSstvSessionService session, long sequence, string call)
    {
        session.CurrentReceptionSequence = sequence;
        session.RaiseModeDetected(TestMode);
        Dispatcher.UIThread.RunJobs();
        vm.RxImage.OverrideCallsign = call;
    }

    private static ReceiveHistoryEntry Picture(long sequence, ReceiveDecodeState state = ReceiveDecodeState.Completed) =>
        new($"frame{sequence}", DateTimeOffset.UtcNow, TestMode.Id, "test.png", null, state, FrequencyHz: 14_230_000)
        { ReceptionId = sequence };

    private static OverlayElementViewModel MakeCard(TxImageEditorPaneViewModel editor)
    {
        editor.AddOverlayElementCommand.Execute(null);
        var text = Assert.IsType<OverlayElementViewModel>(Assert.Single(editor.OverlayElements));
        text.Text = "{his_call} {rsv} {his_grid}";
        return text;
    }

    private static TemplateVariableRowViewModel Field(TxImageEditorPaneViewModel editor, string key) =>
        Assert.Single(editor.TemplateVariableRows, row => row.Key == key);

    [AvaloniaFact]
    public async Task Workflow_PreservesCard_ProtectsManualCall_AndReplacesOnlyOnConfirmation()
    {
        var (vm, session, _, _, _, _) = CreateMainViewModel();
        var editor = Assert.IsType<TxImageEditorPaneViewModel>(vm.ActiveEditor);
        var source = editor.CurrentSource;
        var crop = editor.CropRect;
        var card = MakeCard(editor);
        BeginReception(vm, session, 1, "PA0ABC");
        session.RaiseStationIdDecoded(new FskStationIdDecodedInfo(Callsign: "PA0ABC/P", ReceptionSequence: 1));
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("PA0ABC", vm.RxImage.OverrideCallsign);
        Assert.Equal("PA0ABC/P", vm.RxImage.SuggestedCallsign);
        await vm.PrepareReplyCommand.ExecuteAsync(null);
        Assert.Equal(MainViewModel.TransmitTabIndex, vm.SelectedTabIndex);
        Assert.Same(source, editor.CurrentSource);
        Assert.Equal(crop, editor.CropRect);
        Assert.Same(card, Assert.Single(editor.OverlayElements));
        Field(editor, "rsv").Value = "575";
        Field(editor, "his_grid").Value = "JO22";
        Assert.Equal("PA0ABC 575 JO22", card.ResolvedText);
        Assert.Null(editor.ReplyWarning);

        BeginReception(vm, session, 2, "DL1XYZ");
        vm.Logbook.ConfirmRequested = _ => Task.FromResult(false);
        await vm.PrepareReplyCommand.ExecuteAsync(null);
        Assert.Equal("PA0ABC 575 JO22", card.ResolvedText);
        vm.Logbook.ConfirmRequested = _ => Task.FromResult(true);
        await vm.PrepareReplyCommand.ExecuteAsync(null);
        Assert.Equal("DL1XYZ 595 {his_grid}", card.ResolvedText);
        Assert.Equal("Workflow.MissingFields", editor.ReplyWarning);
        editor.UndoCommand.Execute(null);
        Assert.Equal("PA0ABC", editor.ReplyCall);
        Assert.Equal("575", Field(editor, "rsv").Value);
        Assert.Equal("JO22", Field(editor, "his_grid").Value);
        await vm.OpenReplyLogCommand.ExecuteAsync(null);
        Assert.Equal("PA0ABC", vm.Logbook.FormCallsign);
        Assert.Empty(session.TransmitCalls);
    }

    [AvaloniaFact]
    public async Task Workflow_SuccessfulTxUsesAppliedReportAndLinksOnlyOriginalPicture()
    {
        var (vm, session, _, history, _, _) = CreateMainViewModel();
        var editor = Assert.IsType<TxImageEditorPaneViewModel>(vm.ActiveEditor);
        var text = MakeCard(editor);
        BeginReception(vm, session, 1, "PA0ABC");
        await vm.PrepareReplyCommand.ExecuteAsync(null);
        await vm.OpenRxLogCommand.ExecuteAsync(null);
        Assert.True(vm.Logbook.SentSuggested);
        Assert.Equal("Workflow.PicturePending", vm.Logbook.PictureStatus);
        session.RaiseStationIdDecoded(new FskStationIdDecodedInfo(NrText: "123", ReceptionSequence: 1));
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("595123", vm.Logbook.FormRstReceived);
        Field(editor, "rsv").Value = "575";
        session.TransmitGate = new TaskCompletionSource();
        editor.ApplyAndTransmitCommand.Execute(null);
        Assert.Single(session.TransmitCalls);
        Field(editor, "rsv").Value = "555";
        session.TransmitGate.SetResult();
        await vm.TxControls.TransmitCommand.ExecutionTask!;
        Assert.Equal("575", vm.Logbook.FormRstSent);
        Assert.False(vm.Logbook.SentSuggested);
        text.Text = "73 {his_call}";
        session.TransmitGate = null;
        editor.ApplyAndTransmitCommand.Execute(null);
        await vm.TxControls.TransmitCommand.ExecutionTask!;
        Assert.Equal("575", vm.Logbook.FormRstSent);

        BeginReception(vm, session, 2, "DL1XYZ");
        history.RaiseRecorded(Picture(2));
        history.RaiseRecorded(Picture(0));
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("Workflow.PicturePending", vm.Logbook.PictureStatus);
        history.RaiseRecorded(Picture(1));
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("Workflow.PictureLinked", vm.Logbook.PictureStatus);
        vm.Logbook.EndNowCommand.Execute(null);
        await vm.Logbook.LogCommand.ExecuteAsync(null);
        var logged = Assert.Single(vm.Logbook.Entries);
        Assert.Equal("frame1", logged.ReceivedImageId);
        Assert.Equal("PA0ABC", logged.Callsign);
        Assert.Equal(14_230_000L, logged.FrequencyHz);
        Assert.NotNull(logged.EndUtc);
        Assert.Equal("575", logged.RstSent);
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Workflow_FailedOrStoppedReplyAndAbandonedPictureDoNotClaimSuccess(bool stopped)
    {
        var (vm, session, _, history, _, _) = CreateMainViewModel();
        var editor = Assert.IsType<TxImageEditorPaneViewModel>(vm.ActiveEditor);
        MakeCard(editor);
        BeginReception(vm, session, 7, "PA0ABC");
        await vm.PrepareReplyCommand.ExecuteAsync(null);
        Field(editor, "rsv").Value = "575";
        session.TransmitGate = new TaskCompletionSource();
        editor.ApplyAndTransmitCommand.Execute(null);
        if (stopped) session.TransmitGate.SetCanceled();
        else session.TransmitGate.SetException(new InvalidOperationException());
        await vm.TxControls.TransmitCommand.ExecutionTask!;
        await vm.OpenReplyLogCommand.ExecuteAsync(null);
        Assert.Equal("595", vm.Logbook.FormRstSent);
        Assert.True(vm.Logbook.SentSuggested);
        history.RaiseRecorded(Picture(7, ReceiveDecodeState.Abandoned));
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("Workflow.PictureAbandoned", vm.Logbook.PictureStatus);
        vm.Logbook.ConfirmRequested = _ => Task.FromResult(false);
        await vm.Logbook.LogCommand.ExecuteAsync(null);
        Assert.Empty(vm.Logbook.Entries);
        vm.Logbook.ConfirmRequested = _ => Task.FromResult(true);
        await vm.Logbook.LogCommand.ExecuteAsync(null);
        Assert.Null(Assert.Single(vm.Logbook.Entries).ReceivedImageId);
    }

    [AvaloniaFact]
    public async Task Workflow_DraftAndManualOverridesSurviveLateUpdates()
    {
        var (vm, session, _, history, _, _) = CreateMainViewModel();
        BeginReception(vm, session, 1, "PA0ABC");
        await vm.OpenRxLogCommand.ExecuteAsync(null);
        vm.Logbook.FormNotes = "keep";
        vm.Logbook.FormFrequencyMhzText = "14.233";
        vm.Logbook.FormRstReceived = "545";
        session.RaiseStationIdDecoded(new FskStationIdDecodedInfo(NrText: "123", ReceptionSequence: 1));
        history.RaiseRecorded(Picture(1));
        Dispatcher.UIThread.RunJobs();
        BeginReception(vm, session, 2, "DL1XYZ");
        vm.Logbook.ConfirmRequested = _ => Task.FromResult(false);
        await vm.OpenRxLogCommand.ExecuteAsync(null);
        Assert.Equal("keep", vm.Logbook.FormNotes);
        Assert.Equal("PA0ABC", vm.Logbook.FormCallsign);
        Assert.Equal("545", vm.Logbook.FormRstReceived);
        Assert.Equal(14_233_000L, vm.Logbook.FormFrequencyHz);
    }

    [AvaloniaFact]
    public void Workflow_ReceiverDistinguishesPauseAndCaptureOff()
    {
        var (vm, session, _, _, _, _) = CreateMainViewModel();
        BeginReception(vm, session, 1, "PA0ABC");
        vm.RxImage.Progress = 0.5;
        vm.RadioStatus.IsDecodingImage = true;
        Assert.Equal("Workflow.RxCountdown", vm.RadioStatus.ReceivingButtonLabel);
        Assert.Equal(vm.RadioStatus.ReceivingButtonLabel, vm.RadioStatus.RxStatusBarText);
        vm.RxImage.IsAutoDetectPaused = true;
        Assert.Null(vm.RadioStatus.RxCountdown);
        Assert.False(vm.RadioStatus.IsReceivingIdle);
        Assert.Equal("Workflow.Paused", vm.RadioStatus.ReceivingButtonLabel);
        Assert.Equal(vm.RadioStatus.ReceivingButtonLabel, vm.RadioStatus.RxStatusBarText);
        vm.RadioStatus.IsReceiving = false;
        Assert.Equal("RadioStatus.ReceivingMuted", vm.RadioStatus.RxStatusBarText);
        vm.RadioStatus.IsReceiving = true;
        Assert.Equal("Workflow.Paused", vm.RadioStatus.RxStatusBarText);
    }

    [AvaloniaFact]
    public async Task Workflow_PictureArrivingDuringUnlinkedConfirmationDoesNotChangeTheChoice()
    {
        var (vm, session, _, history, _, _) = CreateMainViewModel();
        BeginReception(vm, session, 1, "PA0ABC");
        await vm.OpenRxLogCommand.ExecuteAsync(null);
        vm.Logbook.FormFrequencyMhzText = "14.230";
        var confirm = new TaskCompletionSource<bool>();
        vm.Logbook.ConfirmRequested = _ => confirm.Task;
        var save = vm.Logbook.LogCommand.ExecuteAsync(null);
        Assert.False(save.IsCompleted);
        history.RaiseRecorded(Picture(1));
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("Workflow.PictureLinked", vm.Logbook.PictureStatus);
        confirm.SetResult(true);
        await save;
        Assert.Null(Assert.Single(vm.Logbook.Entries).ReceivedImageId);
    }

    [AvaloniaFact]
    public async Task Workflow_PreviousLookupIsLabelledAndExcludedFromOtherContacts()
    {
        var (vm, session, _, _, _, _) = CreateMainViewModel();
        BeginReception(vm, session, 1, "PA0ABC");
        await vm.RxImage.LookupQrzCommand.ExecuteAsync(null);
        Assert.Equal("AA00", vm.RxImage.LookupGrid);
        Assert.Null(vm.RxImage.PreviousLookup);
        vm.RxImage.OverrideCallsign = "DL1XYZ";
        Assert.NotNull(vm.RxImage.PreviousLookup);
        var editor = Assert.IsType<TxImageEditorPaneViewModel>(vm.ActiveEditor);
        MakeCard(editor);
        await vm.PrepareReplyCommand.ExecuteAsync(null);
        Assert.True(Field(editor, "his_grid").IsMissing);
        await vm.OpenReplyLogCommand.ExecuteAsync(null);
        Assert.Null(vm.Logbook.FormName);
        Assert.Null(vm.Logbook.FormGridSquare);
    }

    [AvaloniaTheory]
    [InlineData("CQ", "CqBanner")]
    [InlineData("Reply", "ReplyRstBanner")]
    [InlineData("73", "SeventyThreeBanner")]
    public async Task Workflow_StarterUsesRackWithoutTransmitting(string family, string name)
    {
        var templates = new FakeTemplateStore();
        var seeder = new DefaultTemplateSeeder(templates, new FakeSettingsStore(), new FakeLocalizationService(),
            Microsoft.Extensions.Logging.Abstractions.NullLogger<DefaultTemplateSeeder>.Instance, "missing-backdrops");
        await seeder.SeedIfNeededAsync();
        var (vm, session, _, _, _, _) = CreateMainViewModel(templates: templates);
        var editor = Assert.IsType<TxImageEditorPaneViewModel>(vm.ActiveEditor);
        await editor.ReadyRack.RefreshAsync();
        BeginReception(vm, session, 1, "PA0ABC");
        await vm.PrepareReplyCommand.ExecuteAsync(null);
        Assert.Equal("Workflow.NoCallField", editor.ReplyWarning);
        var metadata = Assert.Single(editor.ReadyRack.AllTemplates, row => row.Name == "Templates.Default." + name);
        string? selected = null;
        editor.ReadyRack.TemplateSelected += id => selected = id;
        editor.RecallStarterCommand.Execute(family);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(metadata.Id, selected);
        Assert.NotEmpty(editor.OverlayElements);
        Assert.Equal("PA0ABC", editor.ReplyCall);
        if (family != "CQ")
        {
            Assert.Null(editor.ReplyWarning);
            Assert.Equal("PA0ABC", Field(editor, "his_call").Value);
        }
        if (family == "Reply") Assert.Equal("595", Field(editor, "rsv").Value);
        Assert.Empty(session.TransmitCalls);
    }

    [AvaloniaFact]
    public async Task Workflow_StopTxEndsTuneAndCaptureFailureHasRecovery()
    {
        var (vm, session, _, _, _, _) = CreateMainViewModel();
        Dispatcher.UIThread.RunJobs();
        session.TuneGate = new TaskCompletionSource();
        var tune = vm.RadioStatus.TuneCommand.ExecuteAsync(null);
        Assert.Equal("Workflow.Tuning", vm.RadioStatus.RxStatusBarText);
        Assert.True(vm.TxControls.StopTransmitCommand.CanExecute(null));
        vm.TxControls.StopTransmitCommand.Execute(null);
        await tune.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.False(vm.RadioStatus.IsTuning);
        vm.RadioStatus.IsReceiving = false;
        session.ThrowOnStartReceiving = true;
        vm.RadioStatus.IsReceiving = true;
        Dispatcher.UIThread.RunJobs();
        Assert.True(vm.RadioStatus.CaptureFailed);
        Assert.Equal("Workflow.AudioFailed", vm.RadioStatus.ReceivingButtonLabel);
        session.ThrowOnStartReceiving = false;
        vm.RadioStatus.IsReceiving = true;
        Dispatcher.UIThread.RunJobs();
        Assert.False(vm.RadioStatus.CaptureFailed);
    }
}
