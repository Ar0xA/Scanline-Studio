using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using ScanlineStudio.Abstractions.Imaging;
using ScanlineStudio.Abstractions.Sstv;
using ScanlineStudio.Application;
using ScanlineStudio.Settings;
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

    [AvaloniaFact]
    public void EmptyCardCannotStartManualTransmission()
    {
        var (vm, session, _, _, _, _) = CreateMainViewModel();
        var editor = Assert.IsType<TxImageEditorPaneViewModel>(vm.ActiveEditor);
        void CheckBlocked()
        {
            Assert.True(editor.NeedsCardContent);
            Assert.False(editor.ApplyAndTransmitCommand.CanExecute(null));
            editor.ApplyAndTransmitCommand.Execute(null);
            Assert.Empty(session.TransmitCalls);
            Assert.Empty(session.TransmitDrmCalls);
        }

        CheckBlocked();
        var text = MakeCard(editor);
        text.Text = "CQ";
        Assert.True(editor.ApplyAndTransmitCommand.CanExecute(null));
        text.Text = "  ";
        CheckBlocked();
        editor.AddReplyFrameCommand.Execute(null);
        CheckBlocked();
        editor.AddBoxElementCommand.Execute(null);
        Assert.True(editor.ApplyAndTransmitCommand.CanExecute(null));
        editor.UndoCommand.Execute(null);
        CheckBlocked();
    }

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
        Assert.Equal("Workflow.TheirGrid", editor.MissingFieldNames);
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
    [InlineData("Picture", "ReplyPicture")]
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
        Assert.False(vm.ActiveEditor!.ApplyAndTransmitCommand.CanExecute(null));
        Assert.True(vm.RadioStatus.TuneCommand.CanExecute(null));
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

    [AvaloniaFact]
    public async Task Workflow_PictureFrameSavesGeometryOnlyAndIgnoresUnrelatedReceives()
    {
        var templates = new FakeTemplateStore();
        var writer = new FakeImageSourceWriter();
        var source = new FakeReceivedImageBuffer().Current;
        var loader = new FakeImageFileLoader { ResultToReturn = source };
        var (vm, session, _, history, _, _) = CreateMainViewModel(templates: templates, loader: loader, writer: writer);
        var editor = vm.ActiveEditor!;
        editor.AddReplyFrameCommand.Execute(null);
        var frame = Assert.IsType<ImageElementViewModel>(Assert.Single(editor.OverlayElements));
        frame.X = 0.72;
        frame.RotationDegrees = 15;
        Assert.Empty(editor.Document.Elements);
        BeginReception(vm, session, 1, "PA0ABC");
        Assert.False(vm.InsertReceptionCommand.CanExecute(null));
        await vm.PrepareReplyCommand.ExecuteAsync(null);
        Assert.Equal("Workflow.PicturePending", editor.ReplyPictureStatus);
        BeginReception(vm, session, 2, "DL1XYZ");
        history.RaiseRecorded(Picture(2) with { FilePath = "other.png" });
        Dispatcher.UIThread.RunJobs();
        Assert.Empty(loader.RequestedPaths);
        history.RaiseRecorded(Picture(1));
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(["test.png"], loader.RequestedPaths);
        Assert.Same(source, Assert.IsType<TemplateImageElement>(Assert.Single(editor.Document.Elements)).Source);
        await editor.SaveTemplateWithAutoNameAsync();
        var saved = Assert.IsType<PersistedImageElement>(Assert.Single(Assert.Single(templates.Templates).Value.Document.Elements));
        Assert.Equal(PersistedImageSourceKind.ReplyPicture, saved.OriginKind);
        Assert.Empty(saved.AssetFileName);
        Assert.Null(saved.OriginPayload);
        Assert.Empty(writer.Calls);
        Assert.Equal(0.72, saved.X);
        Assert.Equal(15, saved.RotationDegrees);
        await editor.ReadyRack.RefreshAsync();
        editor.ReadyRack.LoadCommand.Execute(Assert.Single(editor.ReadyRack.AllTemplates));
        Dispatcher.UIThread.RunJobs();
        var recalled = Assert.IsType<ImageElementViewModel>(Assert.Single(editor.OverlayElements));
        Assert.NotSame(frame, recalled);
        Assert.Same(source, recalled.Source);
        Assert.Equal(frame.X, recalled.X);
        Assert.Equal(frame.RotationDegrees, recalled.RotationDegrees);
        Assert.False(editor.IsDirtySinceLastCheckpoint);
        await editor.ExportOutgoingCommand.ExecuteAsync(null);
        Assert.EndsWith(".png", Assert.Single(writer.Calls).Path, StringComparison.Ordinal);
        Assert.Single(templates.Templates);
    }

    [AvaloniaFact]
    public async Task Workflow_ManualPictureSurvivesLateCompletionAndUndoesInOneStep()
    {
        var loader = new FakeImageFileLoader { ResultToReturn = new FakeReceivedImageBuffer().Current };
        var (vm, session, _, history, _, _) = CreateMainViewModel(loader: loader);
        var editor = vm.ActiveEditor!;
        MakeCard(editor);
        BeginReception(vm, session, 1, "PA0ABC");
        await vm.PrepareReplyCommand.ExecuteAsync(null);
        editor.AddReplyFrameCommand.Execute(null);
        Assert.False(vm.UseGalleryPictureCommand.CanExecute(null));
        vm.RxHistory.SelectedEntry = new RxHistoryEntryViewModel(Picture(2) with
            { FilePath = "manual.png", DecodedCallsign = "DL1XYZ" }, null);
        Assert.True(vm.UseGalleryPictureCommand.CanExecute(null));
        vm.UseGalleryPictureCommand.Execute(null);
        history.RaiseRecorded(Picture(1));
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(["manual.png"], loader.RequestedPaths);
        Assert.Equal("PA0ABC", editor.ReplyCall);
        Assert.Equal("Workflow.PictureMismatch", editor.ReplyPictureStatus);
        Assert.Single(editor.OverlayElements.OfType<ImageElementViewModel>());
        editor.UndoCommand.Execute(null);
        Assert.Equal(["manual.png", "test.png"], loader.RequestedPaths);
        editor.RedoCommand.Execute(null);
        Assert.Equal("manual.png", loader.RequestedPaths.Last());
        Field(editor, "his_call").Value = "NEW";
        Assert.Empty(editor.Document.Elements.OfType<TemplateImageElement>());
    }

    [AvaloniaFact]
    public async Task Workflow_StalePictureLoadCannotReplaceNewChoice()
    {
        var loader = new FakeImageFileLoader { UseManualGating = true };
        var (vm, session, _, history, _, _) = CreateMainViewModel(loader: loader);
        var editor = vm.ActiveEditor!;
        BeginReception(vm, session, 1, "PA0ABC");
        history.RaiseRecorded(Picture(1));
        Dispatcher.UIThread.RunJobs();
        await vm.PrepareReplyCommand.ExecuteAsync(null);
        editor.AddReplyFrameCommand.Execute(null);
        Assert.False(editor.ApplyAndTransmitCommand.CanExecute(null));
        Assert.False(editor.ExportOutgoingCommand.CanExecute(null));
        vm.RxHistory.SelectedEntry = new RxHistoryEntryViewModel(Picture(2) with { FilePath = "manual.png" }, null);
        vm.UseGalleryPictureCommand.Execute(null);
        Assert.Equal(2, loader.PendingLoads.Count);
        var chosen = new FakeReceivedImageBuffer().Current;
        loader.PendingLoads[1].SetResult(chosen);
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
        loader.PendingLoads[0].SetResult(new FakeReceivedImageBuffer().Current);
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
        Assert.True(editor.ApplyAndTransmitCommand.CanExecute(null));
        Assert.Same(chosen, Assert.IsType<TemplateImageElement>(Assert.Single(editor.Document.Elements)).Source);
    }

    [AvaloniaFact]
    public async Task Workflow_NewAndEditRequireConfirmationOnlyForDirtyForms()
    {
        var (vm, _, _, _, _, _) = CreateMainViewModel();
        var log = vm.Logbook;
        log.FormCallsign = "PA0ABC";
        await log.LogCommand.ExecuteAsync(null);
        var entry = Assert.Single(log.Entries);
        log.FormCallsign = "DL1XYZ";
        log.FormNotes = "keep";
        log.FormFrequencyMhzText = "invalid";
        log.SelectedEntry = entry;
        var prompts = 0;
        log.ConfirmRequested = _ => Task.FromResult(++prompts == 3);
        await log.NewCommand.ExecuteAsync(null);
        await log.EditSelectedCommand.ExecuteAsync(null);
        Assert.Equal("DL1XYZ", log.FormCallsign);
        Assert.Equal("keep", log.FormNotes);
        await log.EditSelectedCommand.ExecuteAsync(null);
        Assert.Equal("PA0ABC", log.FormCallsign);
        Assert.Empty(log.FormFrequencyMhzText);
        await log.NewCommand.ExecuteAsync(null);
        Assert.Null(log.FormCallsign);
        Assert.Equal(3, prompts);
    }

    [AvaloniaFact]
    public async Task Workflow_LatestAndPictureActionsFollowGalleryFilter()
    {
        var (vm, _, _, _, _, _) = CreateMainViewModel();
        var gallery = vm.RxHistory;
        gallery.Entries.Add(new RxHistoryEntryViewModel(Picture(1) with { DecodedCallsign = "DL1XYZ" }, null));
        gallery.Entries.Add(new RxHistoryEntryViewModel(Picture(2) with { DecodedCallsign = "PA0ABC" }, null));
        gallery.SearchText = "pa0";
        await PaneViewModelTests.SettleGallerySearchAsync(gallery);
        gallery.SelectLatestCommand.Execute(null);
        Assert.Equal("frame2", gallery.SelectedEntry?.Entry.Id);
        gallery.FilterFlaggedOnly = true;
        Assert.Null(gallery.SelectedEntry);
        Assert.False(gallery.SelectLatestCommand.CanExecute(null));
        Assert.False(vm.InsertGalleryImageCommand.CanExecute(null));
        Assert.False(gallery.ExportFrameCommand.CanExecute(null));
    }

    [AvaloniaFact]
    public async Task Workflow_InsetStaysFixedUntilConvertedAndUndoRestoresIt()
    {
        var original = new FakeReceivedImageBuffer().Current;
        var loader = new FakeImageFileLoader { ResultToReturn = original };
        var (vm, session, _, history, _, _) = CreateMainViewModel(loader: loader);
        var editor = vm.ActiveEditor!;
        BeginReception(vm, session, 1, "PA0ABC");
        history.RaiseRecorded(Picture(1));
        Dispatcher.UIThread.RunJobs();
        Assert.True(vm.InsertReceptionCommand.CanExecute(null));
        await vm.InsertReceptionCommand.ExecuteAsync(null);
        var inset = Assert.IsType<ImageElementViewModel>(Assert.Single(editor.OverlayElements));
        inset.X = 0.21;
        inset.RotationDegrees = 12;
        var next = new FakeReceivedImageBuffer().Current;
        loader.ResultToReturn = next;
        BeginReception(vm, session, 2, "DL1XYZ");
        history.RaiseRecorded(Picture(2));
        Dispatcher.UIThread.RunJobs();
        await vm.PrepareReplyCommand.ExecuteAsync(null);
        Assert.Same(original, inset.Source);
        editor.MakeReplyFrameCommand.Execute(null);
        var frame = Assert.IsType<ImageElementViewModel>(Assert.Single(editor.OverlayElements));
        Assert.True(frame.IsReplyPicture);
        Assert.Same(next, frame.Source);
        Assert.Equal(0.21, frame.X);
        Assert.Equal(12, frame.RotationDegrees);
        Assert.False(editor.FlattenElementCommand.CanExecute(frame));
        editor.UndoCommand.Execute(null);
        Assert.Same(original, Assert.IsType<ImageElementViewModel>(Assert.Single(editor.OverlayElements)).Source);
    }

    [AvaloniaFact]
    public async Task Workflow_ShortcutNeverSavesRxOutsideReceive()
    {
        var (vm, session, buffer, _, picker, _) = CreateMainViewModel();
        picker.SaveImagePathToReturn = ("/tmp/chosen.png", ScanlineStudio.UI.Services.ImageExportFormat.Png);
        BeginReception(vm, session, 1, "PA0ABC");
        vm.SelectedTabIndex = MainViewModel.GalleryTabIndex;
        await vm.SaveOrApplyCommand.ExecuteAsync(null);
        vm.SelectedTabIndex = MainViewModel.LogbookTabIndex;
        vm.Logbook.FormCallsign = "DL1XYZ";
        await vm.SaveOrApplyCommand.ExecuteAsync(null);
        Assert.Equal("DL1XYZ", Assert.Single(vm.Logbook.Entries).Callsign);
        Assert.Empty(buffer.SavedPaths);
    }

    [AvaloniaFact]
    public async Task Workflow_ModeChangeDuringLoadUsesOnlyReplacementEditorsPicture()
    {
        var loader = new FakeImageFileLoader { UseManualGating = true };
        var (vm, session, _, history, _, _) = CreateMainViewModel(loader: loader);
        var original = vm.ActiveEditor!;
        BeginReception(vm, session, 1, "PA0ABC");
        history.RaiseRecorded(Picture(1));
        Dispatcher.UIThread.RunJobs();
        await vm.PrepareReplyCommand.ExecuteAsync(null);
        original.AddReplyFrameCommand.Execute(null);
        vm.TxControls.SelectedMode = TestMode with { Id = "second", ImageWidth = 2, ImageHeight = 2 };
        var editor = vm.ActiveEditor!;
        Assert.NotSame(original, editor);
        Assert.Equal("PA0ABC", editor.ReplyCall);
        Assert.Equal(2, loader.PendingLoads.Count);
        loader.PendingLoads[0].SetResult(new FakeReceivedImageBuffer().Current);
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
        Assert.Empty(editor.Document.Elements);
        Assert.False(editor.ApplyCommand.CanExecute(null));
        var selected = new FakeReceivedImageBuffer().Current;
        loader.PendingLoads[1].SetResult(selected);
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
        Assert.Same(selected, Assert.IsType<TemplateImageElement>(Assert.Single(editor.Document.Elements)).Source);
    }

    [AvaloniaTheory]
    [InlineData("Antwort + Bild")]
    [InlineData("画像付き返信")]
    public async Task Workflow_StarterUsesExistingIdAcrossLanguagesAndHonorsRenameAndDeletion(string title)
    {
        var templates = new FakeTemplateStore();
        await templates.SaveAsync("original", title, new([]));
        var strings = new FakeLocalizationService();
        strings.Translations["Templates.Default.ReplyPicture"] = ["Reply + picture", "Antwort + Bild", "画像付き返信"];
        var (vm, session, _, _, _, _) = CreateMainViewModel(templates: templates, editorStrings: strings);
        var editor = Assert.IsType<TxImageEditorPaneViewModel>(vm.ActiveEditor);
        await editor.ReadyRack.RefreshAsync();
        var loads = new List<string>();
        editor.ReadyRack.TemplateSelected += loads.Add;
        await editor.RecallStarterCommand.ExecuteAsync("Picture");
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("original", Assert.Single(loads));
        await templates.RenameAsync("original", "My card");
        await editor.ReadyRack.RefreshAsync();
        await editor.RecallStarterCommand.ExecuteAsync("Picture");
        Assert.Equal("My card", Assert.Single(await templates.ListAsync()).Name);
        await templates.DeleteAsync("original");
        await editor.ReadyRack.RefreshAsync();
        await editor.RecallStarterCommand.ExecuteAsync("Picture");
        Assert.Empty(await templates.ListAsync());
        Assert.Single(loads);
        Assert.Empty(session.TransmitCalls);
    }

    [AvaloniaFact]
    public async Task Workflow_StarterUsesSeededIdAndWillNotRecallAnImpostorAfterDeletion()
    {
        using var store = new FakeSettingsStore();
        var templates = new FakeTemplateStore();
        await templates.SaveAsync("custom", "Templates.Default.ReplyPicture", new([]));
        await templates.SaveAsync("seeded", "Original title", new([]));
        store.Settings = store.Settings.WithSection(DefaultTemplatesSettings.SectionKey,
            new DefaultTemplatesSettings { Starters = new() { ["Templates.Default.ReplyPicture"] = new("seeded", "Original title") } },
            DefaultTemplatesSettingsJsonContext.Default.DefaultTemplatesSettings);
        var (vm, _, _, _, _, _) = CreateMainViewModel(templates: templates, store: store);
        var editor = Assert.IsType<TxImageEditorPaneViewModel>(vm.ActiveEditor);
        await editor.ReadyRack.RefreshAsync();
        var loads = new List<string>();
        editor.ReadyRack.TemplateSelected += loads.Add;
        await editor.RecallStarterCommand.ExecuteAsync("Picture");
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("seeded", Assert.Single(loads));
        await templates.DeleteAsync("seeded");
        await editor.ReadyRack.RefreshAsync();
        await editor.RecallStarterCommand.ExecuteAsync("Picture");
        Assert.Single(loads);
    }
}
