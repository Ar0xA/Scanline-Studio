using Avalonia.Headless.XUnit;
using ScanlineStudio.Abstractions.Imaging;
using ScanlineStudio.Abstractions.Radio;
using ScanlineStudio.Application;
using ScanlineStudio.UI.ViewModels;

namespace ScanlineStudio.UI.Tests;

public sealed partial class MainViewModelTests
{
    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task GuidedQso_FirstVisitAndReplayNeverArmOrTransmit(bool skip)
    {
        using var store = new FakeSettingsStore();
        var (main, session, _, _, _, _) = CreateMainViewModel(store: store);
        var pane = main.TxControls.GuidedQso;
        Assert.False(pane.Touring);
        main.SelectedTabIndex = MainViewModel.GuidedQsoTabIndex;
        Assert.True(main.Tour.Active);
        Assert.True(main.Tour.First);
        await pane.StartLiveCommand.ExecuteAsync("Caller");
        Assert.True(pane.Touring);
        await pane.PreviewAutoCommand.ExecuteAsync(null);
        await pane.RehearseCommand.ExecuteAsync("Responder");
        await pane.SetupCommand.ExecuteAsync(null);
        Assert.True(pane.Idle);
        Assert.False(pane.ShowAutoNotice);
        await main.Tour.NextCommand.ExecuteAsync(null);
        Assert.Equal("SetTemplates", main.Tour.Target);
        main.SelectedTabIndex = 0;
        main.SelectedTabIndex = MainViewModel.GuidedQsoTabIndex;
        Assert.Equal("SetTemplates", main.Tour.Target);
        main.Tour.PreviousCommand.Execute(null);
        Assert.True(main.Tour.Active);
        Assert.True(main.Tour.First);
        if (skip) await main.Tour.EndCommand.ExecuteAsync(null);
        else
        {
            for (var i = 0; i < 4; i++) await main.Tour.NextCommand.ExecuteAsync(null);
            Assert.True(main.Tour.Last);
            await main.Tour.NextCommand.ExecuteAsync(null);
        }
        Assert.False(pane.Touring);
        Assert.Empty(session.GuidedReviews);
        Assert.Empty(session.TransmitCalls);
        Assert.DoesNotContain("GuidedQso", store.Settings.Sections.Keys);
        var next = CreateMainViewModel(store: store).ViewModel;
        next.SelectedTabIndex = MainViewModel.GuidedQsoTabIndex;
        Assert.False(next.TxControls.GuidedQso.Touring);
        next.Tour.ShowCommand.Execute(null);
        Assert.True(next.Tour.Active);
        Assert.True(next.Tour.First);
    }

    [AvaloniaFact]
    public async Task GuidedQso_SavedSetupSkipsTourAndReplayCannotInterruptSimulation()
    {
        using var store = new FakeSettingsStore();
        var pane = CreateMainViewModel(store: store).ViewModel.TxControls.GuidedQso;
        await pane.SetupCommand.ExecuteAsync(null);
        await pane.SaveSetupCommand.ExecuteAsync(null);
        var (main, session, _, _, _, _) = CreateMainViewModel(store: store);
        main.SelectedTabIndex = MainViewModel.GuidedQsoTabIndex;
        var configured = main.TxControls.GuidedQso;
        Assert.True(configured.CanShowTour);
        main.Tour.ShowCommand.Execute(null);
        Assert.True(configured.Touring);
        await main.Tour.EndCommand.ExecuteAsync(null);
        Assert.DoesNotContain("GuidedQsoTourSeen", store.Settings.Sections.Keys);
        await configured.RehearseCommand.ExecuteAsync("Caller");
        main.Tour.ShowCommand.Execute(null);
        Assert.False(configured.Touring);
        Assert.Empty(session.TransmitCalls);
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task GuidedQso_RehearsalStaysAtOneStationAndNeverKeysOrTouchesTheEditor(bool caller)
    {
        var (main, session, _, _, _, _) = CreateMainViewModel();
        var editor = Assert.IsType<TxImageEditorPaneViewModel>(main.ActiveEditor);
        var text = MakeCard(editor);
        var before = text.Text;
        var pane = main.TxControls.GuidedQso;
        main.SelectedTabIndex = MainViewModel.GuidedQsoTabIndex;
        await main.Tour.EndCommand.ExecuteAsync(null);
        await pane.RehearseCommand.ExecuteAsync(caller ? "Caller" : "Responder");
        Assert.Equal(caller ? QsoTurn.Cq : QsoTurn.Report, pane.Turn);
        if (caller)
        {
            Assert.Contains("CQ SSTV", pane.OutgoingText);
            await pane.AdvanceCommand.ExecuteAsync(null);
            Assert.Null(pane.Outgoing);
            Assert.NotNull(pane.Preview);
            Assert.Contains("CQ SSTV", pane.PreviewText);
            await pane.AdvanceCommand.ExecuteAsync(null);
        }
        Assert.NotNull(pane.Incoming);
        Assert.Equal(!caller, pane.ShowReplyId);
        Assert.True(pane.NeedsReport);
        pane.Report = "599";
        Assert.Null(pane.Outgoing);
        Assert.False(pane.CanAdvance);
        await pane.AdvanceCommand.ExecuteAsync(null);
        Assert.Equal("GuidedQso.InvalidReport", pane.Problem);
        pane.Report = "563";
        Assert.Contains("UR RSV 563", pane.OutgoingText);
        if (caller) Assert.Contains("R 574", pane.OutgoingText);
        await pane.AdvanceCommand.ExecuteAsync(null);
        main.SelectedTabIndex = 0;
        main.SelectedTabIndex = MainViewModel.GuidedQsoTabIndex;
        await pane.AdvanceCommand.ExecuteAsync(null);
        Assert.Equal(caller ? QsoTurn.Final73 : QsoTurn.ConfirmAndClose, pane.Turn);
        if (!caller)
        {
            Assert.Contains("R 585", pane.OutgoingText);
            Assert.Contains("73", pane.OutgoingText);
            await pane.AdvanceCommand.ExecuteAsync(null);
        }
        Assert.True(pane.CanFinish);
        pane.FinishCommand.Execute(null);
        Assert.True(pane.Completed);
        Assert.Contains(caller ? "UR RSV 563" : "73", pane.PreviewText);
        pane.ResetCommand.Execute(null);
        Assert.True(pane.Idle);
        Assert.Null(pane.Incoming);
        Assert.Null(pane.Preview);
        Assert.Null(pane.Outgoing);
        Assert.Empty(session.TransmitCalls);
        Assert.Same(editor, main.ActiveEditor);
        Assert.Equal(before, text.Text);
    }

    [AvaloniaFact]
    public async Task GuidedQso_PreviewsAllAssignmentsWithoutStartingAndClearsStalePictures()
    {
        var templates = new FakeTemplateStore();
        await templates.SaveAsync("cq", "CQ only", new([]));
        templates.Layouts["cq"] = QsoCardLayout.BuiltIn(QsoTurn.Cq);
        var (main, session, _, _, _, _) = CreateMainViewModel(templates: templates);
        var pane = main.TxControls.GuidedQso;
        await pane.SetupCommand.ExecuteAsync(null);
        foreach (var turn in Enum.GetValues<QsoTurn>().Except([QsoTurn.Complete]))
        {
            await pane.PreviewLayoutCommand.ExecuteAsync(turn.ToString());
            Assert.NotNull(pane.Sample);
            Assert.Null(pane.Problem);
            Assert.False(pane.Active);
        }
        pane.ReportLayout = pane.Layouts.Single(t => t.Id == "cq");
        Assert.Null(pane.Sample);
        await pane.PreviewLayoutCommand.ExecuteAsync("Report");
        Assert.Contains("GuidedQso.IncompleteLayout", pane.Problem, StringComparison.Ordinal);
        Assert.Null(pane.Sample);
        pane.ReportLayout = pane.Layouts[0];
        Assert.Null(pane.Problem);
        await pane.PreviewLayoutCommand.ExecuteAsync("Report");
        Assert.NotNull(pane.Sample);
        pane.ResetCommand.Execute(null);
        Assert.Null(pane.Sample);
        Assert.Empty(session.TransmitCalls);
    }

    [AvaloniaTheory]
    [InlineData(QsoTurn.Cq, "CQ")]
    [InlineData(QsoTurn.Report, "{rsv}")]
    [InlineData(QsoTurn.ConfirmAndReport, "R {rsv_received}")]
    [InlineData(QsoTurn.ConfirmAndClose, "73")]
    [InlineData(QsoTurn.Final73, "73")]
    public async Task GuidedQso_SaveChecksEverySlotWithoutPreviewAndPreservesPreviousSettings(QsoTurn turn, string required)
    {
        var templates = new FakeTemplateStore();
        await templates.SaveAsync("wrong", "Wrong card", new([]));
        templates.Layouts["wrong"] = QsoCardLayout.BuiltIn(turn == QsoTurn.Cq ? QsoTurn.Report : QsoTurn.Cq);
        var (main, session, _, _, _, _) = CreateMainViewModel(templates: templates);
        var pane = main.TxControls.GuidedQso;
        await pane.SetupCommand.ExecuteAsync(null);
        var wrong = pane.Layouts.Single(t => t.Id == "wrong");
        switch (turn)
        {
            case QsoTurn.Cq: pane.CqLayout = wrong; break;
            case QsoTurn.Report: pane.ReportLayout = wrong; break;
            case QsoTurn.ConfirmAndReport: pane.ConfirmLayout = wrong; break;
            case QsoTurn.ConfirmAndClose: pane.CloseLayout = wrong; break;
            case QsoTurn.Final73: pane.FinalLayout = wrong; break;
        }
        pane.ReplyIdIndex = 2;
        await pane.SaveSetupCommand.ExecuteAsync(null);
        Assert.True(pane.InSetup);
        Assert.Contains("GuidedQso." + turn, pane.Problem, StringComparison.Ordinal);
        Assert.Contains(required, pane.Problem, StringComparison.Ordinal);
        pane.ResetCommand.Execute(null);
        await pane.SetupCommand.ExecuteAsync(null);
        Assert.Equal(0, pane.ReplyIdIndex);
        Assert.Empty(session.TransmitCalls);
    }

    [AvaloniaFact]
    public async Task GuidedQso_BackgroundsPersistPerSlotAndOnlyRollOnANewCard()
    {
        var loader = GuidedLoader();
        var (main, session, _, _, picker, _) = CreateMainViewModel(loader: loader);
        var pane = main.TxControls.GuidedQso;
        await pane.SetupCommand.ExecuteAsync(null);
        picker.Backgrounds = ["/cards/cq.png"];
        await pane.PickBackgroundCommand.ExecuteAsync("Cq");
        Assert.Equal("cq.png", pane.CqBackground.Label);
        picker.Backgrounds = ["/cards/one.png", "/cards/two.png"];
        await pane.PickBackgroundCommand.ExecuteAsync("Report");
        Assert.True(pane.ReportBackground.Selected);
        Assert.False(pane.FinalBackground.Selected);
        picker.Backgrounds = [];
        await pane.PickBackgroundCommand.ExecuteAsync("Report");
        loader.FailForPath["/cards/two.png"] = new IOException();
        await pane.SaveSetupCommand.ExecuteAsync(null);
        Assert.True(pane.InSetup);
        Assert.Contains("GuidedQso.BackgroundError", pane.Problem, StringComparison.Ordinal);
        loader.FailForPath.Clear();
        await pane.SaveSetupCommand.ExecuteAsync(null);
        Assert.True(pane.Idle);
        await pane.SetupCommand.ExecuteAsync(null);
        Assert.Equal("cq.png", pane.CqBackground.Label);
        Assert.Contains("/cards/two.png", pane.ReportBackground.Details, StringComparison.Ordinal);
        await pane.PreviewLayoutCommand.ExecuteAsync("Report");
        Assert.NotNull(pane.Sample);
        pane.ClearBackgroundCommand.Execute("Report");
        Assert.Null(pane.Sample);
        Assert.False(pane.ReportBackground.Selected);
        pane.ResetCommand.Execute(null); // Discard the unsaved change.
        loader.RequestedPaths.Clear();
        await pane.RehearseCommand.ExecuteAsync("Responder");
        Assert.NotNull(pane.Outgoing);
        pane.Report = "574";
        pane.Report = "585";
        Assert.True(Assert.Single(loader.RequestedPaths) is "/cards/one.png" or "/cards/two.png");
        pane.ResetCommand.Execute(null);
        loader.RequestedPaths.Clear();
        await pane.RehearseCommand.ExecuteAsync("Caller");
        Assert.Equal("/cards/cq.png", Assert.Single(loader.RequestedPaths));
        pane.ResetCommand.Execute(null);
        await pane.SetupCommand.ExecuteAsync(null);
        pane.ClearBackgroundCommand.Execute("Report");
        await pane.SaveSetupCommand.ExecuteAsync(null);
        await pane.SetupCommand.ExecuteAsync(null);
        Assert.False(pane.ReportBackground.Selected);
        Assert.True(pane.CqBackground.Selected);
        Assert.Empty(session.TransmitCalls);
    }

    [AvaloniaFact]
    public async Task GuidedQso_SetupPersistsByIdAndFlagsDeletedTemplate()
    {
        var templates = new FakeTemplateStore();
        await templates.SaveAsync("myID", "My report", new([]));
        templates.Layouts["myID"] = QsoCardLayout.BuiltIn(QsoTurn.Report);
        var (main, session, _, _, _, _) = CreateMainViewModel(templates: templates);
        var pane = main.TxControls.GuidedQso;
        await pane.SetupCommand.ExecuteAsync(null);
        Assert.Equal(0, pane.ReplyIdIndex);
        Assert.Null(pane.ReportLayout!.Id);
        pane.ReportLayout = pane.Layouts.Single(t => t.Id == "myID");
        pane.ReplyIdIndex = 2;
        await pane.SaveSetupCommand.ExecuteAsync(null);
        await templates.RenameAsync("myID", "Renamed");
        await pane.SetupCommand.ExecuteAsync(null);
        Assert.Equal("Renamed", pane.ReportLayout!.Name);
        pane.ResetCommand.Execute(null);
        await pane.RehearseCommand.ExecuteAsync("Responder");
        Assert.Equal(2, pane.ReplyIdIndex);
        Assert.NotNull(pane.Outgoing);
        pane.ResetCommand.Execute(null);
        await templates.DeleteAsync("myID");
        await pane.SetupCommand.ExecuteAsync(null);
        Assert.Null(pane.ReportLayout);
        Assert.Equal("GuidedQso.Missing", pane.Problem);
        await pane.PreviewLayoutCommand.ExecuteAsync("Cq");
        Assert.NotNull(pane.Sample);
        Assert.Equal("GuidedQso.Missing", pane.Problem);
        await pane.SaveSetupCommand.ExecuteAsync(null);
        Assert.True(pane.InSetup);
        Assert.Empty(session.TransmitCalls);
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task GuidedQso_RejectsUnpinnedRadioFieldsEvenWhenConnected(bool connected)
    {
        using var radio = new FakeRadioSessionService();
        if (connected) radio.LastKnownState = new RadioState(14230000, RadioMode.Usb, false, -20, DateTimeOffset.UtcNow);
        var templates = new FakeTemplateStore();
        await templates.SaveAsync("cat", "CAT", new([]));
        var layout = QsoCardLayout.BuiltIn(QsoTurn.Cq);
        templates.Layouts["cat"] = layout with
        {
            Elements = layout.Elements.Select(e => e is TemplateTextElement t
                ? t with { Content = t.Content + " {freq} {mode}" } : e).ToArray()
        };
        var (main, session, _, _, _, _) = CreateMainViewModel(templates: templates, guidedRadio: radio);
        var pane = main.TxControls.GuidedQso;
        await pane.SetupCommand.ExecuteAsync(null);
        pane.CqLayout = pane.Layouts.Single(t => t.Id == "cat");
        await pane.SaveSetupCommand.ExecuteAsync(null);
        Assert.True(pane.InSetup);
        Assert.Contains("GuidedQso.UnavailableFields", pane.Problem, StringComparison.Ordinal);
        Assert.Empty(session.TransmitCalls);
    }
}
