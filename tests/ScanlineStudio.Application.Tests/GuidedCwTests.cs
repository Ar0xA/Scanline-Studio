namespace ScanlineStudio.Application.Tests;

public sealed class GuidedCwTests
{
    [Theory]
    [InlineData("de ea8/pa1abc CQ K", QsoTurn.Cq, null, null, false)]
    [InlineData("DE EA8/PA1ABC DL2XYZ UR 574 K", QsoTurn.Report, "DL2XYZ", "574", false)]
    [InlineData("DE  EA8/PA1ABC DL2XYZ R 585 K", QsoTurn.ConfirmAndReport, "DL2XYZ", "585", true)]
    [InlineData("DE EA8/PA1ABC DL2XYZ RR73 SK", QsoTurn.ConfirmAndClose, "DL2XYZ", null, true)]
    [InlineData("DE EA8/PA1ABC DL2XYZ 73 SK", QsoTurn.Final73, "DL2XYZ", null, false)]
    public void ReadsOnlyCompleteMessages(string message, QsoTurn turn, string? to, string? report, bool ack) =>
        Assert.Equal(new QsoCard(turn, "EA8/PA1ABC", to, report, ack), GuidedCw.Parse(message));

    [Theory]
    [InlineData("DE PA1ABC")]
    [InlineData("DE N0CALL CQ K")]
    [InlineData("DE PA1ABC DL2XYZ UR 574")]
    [InlineData("DE PA1ABC DL2XYZ UR 57I K")]
    [InlineData("DE PA1ABC DL2XYZ R 599 K")]
    [InlineData("DE PA1ABC PA1ABC R 585 K")]
    [InlineData("DE PA1ABC DL2XYZ 73 K")]
    [InlineData("DE PA1ABC DL2XYZ RR73 SK ?")]
    [InlineData("NOISE DE PA1ABC DL2XYZ R 574 K")]
    [InlineData("DE PA1ABCÉ DL2XYZ R 574 K")]
    [InlineData("DE PA1ABC/DL2XYZ/XYZ12 DL2XYZ R 574 K")]
    public void NeverRepairsNoiseOrMissingWords(string message) => Assert.Null(GuidedCw.Parse(message));
}
