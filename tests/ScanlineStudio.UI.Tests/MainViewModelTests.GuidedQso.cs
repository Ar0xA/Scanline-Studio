using Avalonia.Headless.XUnit;
using ScanlineStudio.Application;
using ScanlineStudio.UI.ViewModels;

namespace ScanlineStudio.UI.Tests;

public sealed partial class MainViewModelTests
{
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
        Assert.Equal("GuidedQso.IncompleteLayout", pane.Problem);
        Assert.Null(pane.Sample);
        pane.ReportLayout = pane.Layouts[0];
        Assert.Null(pane.Problem);
        await pane.PreviewLayoutCommand.ExecuteAsync("Report");
        Assert.NotNull(pane.Sample);
        pane.ResetCommand.Execute(null);
        Assert.Null(pane.Sample);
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
}
