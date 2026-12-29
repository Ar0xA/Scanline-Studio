using ScanlineStudio.Abstractions.Imaging;
using ScanlineStudio.Abstractions.Radio;

namespace ScanlineStudio.Application.Tests;

public sealed class QsoCardLayoutTests
{
    [Theory]
    [InlineData(QsoTurn.Cq, null, null, "CQ SSTV")]
    [InlineData(QsoTurn.Report, "574", null, "UR RSV 574")]
    [InlineData(QsoTurn.ConfirmAndReport, "585", "574", "R 574   UR RSV 585")]
    [InlineData(QsoTurn.ConfirmAndClose, null, "585", "R 585   TNX 73")]
    [InlineData(QsoTurn.Final73, null, null, "73")]
    public void FillsEveryTurnWithoutReversingReports(QsoTurn turn, string? report, string? echo, string expected)
    {
        var card = new QsoCard(turn, "PA1ABC", turn == QsoTurn.Cq ? null : "DL2XYZ", report, echo != null, echo);
        var filled = QsoCardLayout.Fill(QsoCardLayout.BuiltIn(turn), card, new MacroTextResolver(), new());
        var lines = Assert.IsType<TemplateDocument>(filled).Elements.OfType<TemplateTextElement>().ToArray();
        Assert.Equal(turn == QsoTurn.Cq ? "DE PA1ABC" : "DL2XYZ DE PA1ABC", lines[0].Content);
        Assert.Equal(expected, lines[1].Content);
    }

    [Fact]
    public void RejectsWrongSlotAndUnresolvedFields()
    {
        var layout = QsoCardLayout.BuiltIn(QsoTurn.Report);
        var resolver = new MacroTextResolver();
        Assert.Null(QsoCardLayout.Fill(layout, new(QsoTurn.Cq, "PA1ABC", null), resolver, new()));
        Assert.Null(QsoCardLayout.Fill(layout, new(QsoTurn.ConfirmAndReport, "PA1ABC", "G3TEST", "595", true, "574"), resolver, new()));
    }

    [Theory]
    [InlineData("R {rsv} UR RSV {rsv_received}", false)]
    [InlineData("R 595 UR RSV {rsv}", false)]
    [InlineData("R UR RSV={rsv_received} UR RSV {rsv}", false)]
    [InlineData("R UR RSV（595） UR RSV {rsv}", false)]
    [InlineData("R UR RSV595 UR RSV {rsv}", false)]
    [InlineData("R {rsv_received} UR RSV 595 {rsv}", false)]
    [InlineData("R UR RSV {rsv}", true)]
    [InlineData("R {rsv_received} UR RSV {rsv}", true)]
    public void ChecksTheRoleOfEachReportEvenForEqualDigits(string message, bool valid)
    {
        var card = new QsoCard(QsoTurn.ConfirmAndReport, "PA1ABC", "DL2XYZ", "574", true, "574");
        var layout = ReplaceMessage(card.Turn, message);
        Assert.Equal(valid, QsoCardLayout.Fill(layout, card, new MacroTextResolver(), new()) != null);
    }

    [Theory]
    [InlineData("R 595 TNX 73")]
    [InlineData("R (595) TNX 73")]
    [InlineData("R=595 TNX 73")]
    public void RejectsAnIncorrectLiteralEchoOnClosingCard(string message)
    {
        var card = new QsoCard(QsoTurn.ConfirmAndClose, "PA1ABC", "DL2XYZ", null, true, "574");
        Assert.Null(QsoCardLayout.Fill(ReplaceMessage(card.Turn, message), card, new MacroTextResolver(), new()));
    }

    [Theory]
    [InlineData("595 UR RSV {rsv}", false)]
    [InlineData("UR RSV {rsv}", true)]
    public void ChecksFixedEchoAcrossTextElements(string next, bool valid)
    {
        var card = new QsoCard(QsoTurn.ConfirmAndReport, "PA1ABC", "DL2XYZ", "574", true, "574");
        var layout = ReplaceMessage(card.Turn, "R");
        var label = layout.Elements.OfType<TemplateTextElement>().Last();
        layout = layout with { Elements = [.. layout.Elements, label with { Content = next, Z = 4 }] };
        Assert.Equal(valid, QsoCardLayout.Fill(layout, card, new MacroTextResolver(), new()) != null);
    }

    private static TemplateDocument ReplaceMessage(QsoTurn turn, string message)
    {
        var layout = QsoCardLayout.BuiltIn(turn);
        return layout with { Elements = layout.Elements.Select(e => e is TemplateTextElement { Z: 3 } t
            ? t with { Content = message } : e).ToArray() };
    }

    [Fact]
    public void FirstReportCannotAcknowledgeAReportThatWasNeverSent()
    {
        var card = new QsoCard(QsoTurn.Report, "PA1ABC", "DL2XYZ", "574");
        Assert.Null(QsoCardLayout.Fill(ReplaceMessage(card.Turn, "R UR RSV {rsv}"), card, new MacroTextResolver(), new()));
    }

    [Theory]
    [InlineData(0, 0, 0, .2)]
    [InlineData(0, 0, .3, 0)]
    [InlineData(1, 0, .3, .2)]
    [InlineData(0, -.3, .3, .2)]
    [InlineData(double.NaN, 0, .3, .2)]
    public void InvisibleStationCallCannotSatisfyCq(double x, double y, double width, double height)
    {
        var card = new QsoCard(QsoTurn.Cq, "PA1ABC", null);
        var layout = QsoCardLayout.BuiltIn(card.Turn);
        var header = layout.Elements.OfType<TemplateTextElement>().First();
        var hidden = header with { Bounds = new(x, y, width, height) };
        layout = layout with { Elements = layout.Elements.Select(t => t == header ? hidden : t).ToArray() };
        Assert.Null(QsoCardLayout.Fill(layout, card, new MacroTextResolver(), new()));
    }

    [Theory]
    [InlineData("{freq}")]
    [InlineData("{mode}")]
    [InlineData("{his_grid}")]
    [InlineData("{dist}")]
    [InlineData("{bearing}")]
    public void DoesNotSilentlyEraseUnavailableData(string field)
    {
        var card = new QsoCard(QsoTurn.Cq, "PA1ABC", null);
        var layout = ReplaceMessage(card.Turn, "CQ SSTV · " + field);
        var resolver = new MacroTextResolver();
        Assert.True(QsoCardLayout.NeedsLiveData(layout));
        Assert.Null(QsoCardLayout.Fill(layout, card, resolver, new()));
        var radio = new RadioState(14230000, RadioMode.Usb, false, null, DateTimeOffset.UtcNow);
        Assert.NotNull(QsoCardLayout.Fill(layout, card, resolver, new() { Grid = "JO22" }, radio, "JO62"));
    }
}
