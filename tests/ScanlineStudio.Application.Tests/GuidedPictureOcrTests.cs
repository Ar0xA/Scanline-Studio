namespace ScanlineStudio.Application.Tests;

public sealed class GuidedPictureOcrTests
{
    private static GuidedQso WaitingForReport()
    {
        var caller = GuidedQso.Start("PA1ABC", true);
        return caller.AfterSuccessfulSend(caller.Prepare()!);
    }

    [Theory]
    [InlineData("PA1ABC DE DL2XYZ/P\nR 585   UR RSV 574", "DL2XYZ/P", "574")]
    [InlineData("DE DL2XYZ R 595", "DL2XYZ", null)]
    [InlineData("MY RSV 585 R RSV 574", null, null)]
    [InlineData("DE\nW1AW UR\n585", null, null)]
    [InlineData("UR RSV=574", null, "574")]
    [InlineData("UR 585", null, "585")]
    [InlineData("DE DL2XYZ UR RSV 585 UR RSV 574", "DL2XYZ", null)]
    [InlineData("DE PA1ABC RSV 574", "PA1ABC", null)]
    [InlineData("DE G3TEST DE W1AW", null, null)]
    [InlineData("R 574 595 123 UR 599", null, null)]
    public void OnlyOffersUnambiguousValues(string text, string? sender, string? report)
    {
        var hint = GuidedPictureOcr.Parse(text, WaitingForReport());
        Assert.Equal(sender, hint?.Sender);
        Assert.Equal(report, hint?.Report);
    }

    [Theory]
    [InlineData("PA1ABC DE DL2XYZ UR 574", "PA1ABC DE DL2XYZ UR 574", true, false, "DL2XYZ", "574")]
    [InlineData("PA1ABC DE DL2XYZ UR 574", "PA1ABC DE DL2XYZ UR 584", true, false, "DL2XYZ", null)]
    [InlineData("PA1ABC DE DL2XYZ UR 574", "PA1ABC DE G3TEST UR 574", true, false, null, "574")]
    [InlineData("PA1ABC DE DL2XYZ UR 574", "", false, false, null, null)]
    [InlineData("W1AW DE DL2XYZ", "W1AW DE DL2XYZ", false, true, null, null)]
    [InlineData("CQ", "", false, true, null, null)]
    [InlineData("CQ DE W1AW", "CQ DE W1AW", false, true, null, null)]
    public void ComparesRecipientsSendersAndReportsIndependently(string first, string second, bool identified,
        bool other, string? sender, string? report)
    {
        var hint = GuidedPictureOcr.Compare(first, second, WaitingForReport());
        Assert.NotNull(hint);
        Assert.Equal((identified, other, sender, report), (hint.Identified, hint.OtherContact, hint.Sender, hint.Report));
    }

    [Fact]
    public void LockedContactNeedsNoRepeatQuestionWhenBothReadThePeer()
    {
        var caller = WaitingForReport().Accept(new(QsoTurn.Report, "DL2XYZ", "PA1ABC", "574"))!;
        var waiting = caller.AfterSuccessfulSend(caller.Prepare("585")!);
        Assert.True(GuidedPictureOcr.Compare("DE DL2XYZ", "DE DL2XYZ", waiting)?.Identified);
        Assert.True(GuidedPictureOcr.Compare("DE W1AW", "DE W1AW", waiting)?.OtherContact);
        Assert.Null(GuidedPictureOcr.Compare("", "", waiting));
    }
}
