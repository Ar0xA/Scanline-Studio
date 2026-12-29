namespace ScanlineStudio.Application.Tests;

public sealed class GuidedQsoTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void BothRolesKeepTheirOwnReportsThroughClosingCards(bool sendFinal)
    {
        var a = GuidedQso.Start("pa1abc", true);
        var b = GuidedQso.Start("DL2XYZ/P", false);
        foreach (var turn in new[] { QsoTurn.Cq, QsoTurn.Report, QsoTurn.ConfirmAndReport, QsoTurn.ConfirmAndClose, QsoTurn.Final73 })
        {
            Assert.Equal(turn, a.Turn);
            Assert.Equal(turn, b.Turn);
            Assert.NotEqual(a.OurTurn, b.OurTurn);
            Assert.Equal(turn == QsoTurn.Final73, a.CanFinish);
            Assert.Equal(a.CanFinish, b.CanFinish);
            if (a.CanFinish && !sendFinal) break;
            var (sender, receiver) = a.OurTurn ? (a, b) : (b, a);
            var card = Assert.IsType<QsoCard>(sender.Prepare(sender == a ? "585" : "574"));
            Assert.Null(receiver.Prepare("595"));
            Assert.Null(sender.Accept(card));
            var sent = sender.AfterSuccessfulSend(card);
            Assert.Throws<InvalidOperationException>(() => sent.AfterSuccessfulSend(card));
            var received = Assert.IsType<GuidedQso>(receiver.Accept(card));
            Assert.Null(received.Accept(card));
            (a, b) = a.OurTurn ? (sent, received) : (received, sent);
        }
        Assert.Equal(("DL2XYZ/P", "585", "574"), (a.Peer, a.Sent, a.Received));
        Assert.Equal(("PA1ABC", "574", "585"), (b.Peer, b.Sent, b.Received));
        Assert.Null(a.Finish().Prepare());
        Assert.Null(b.Finish().Accept(new(QsoTurn.Final73, a.Station, b.Station)));
    }

    [Fact]
    public void RejectsWrongStationOrEchoAndRequiresAcknowledgementEvenWithoutDigits()
    {
        var b = GuidedQso.Start("DL2XYZ", false);
        Assert.Null(b.Accept(new(QsoTurn.Cq, "DL2XYZ", null)));
        Assert.Null(b.Accept(new(QsoTurn.Cq, "PA1ABC", "G3TEST")));
        var reply = b.Accept(new(QsoTurn.Cq, "PA1ABC", null))!;
        var card = reply.Prepare("574")!;
        Assert.Throws<InvalidOperationException>(() => reply.AfterSuccessfulSend(card with { To = "G3TEST" }));
        Assert.Throws<InvalidOperationException>(() => reply.Finish());
        var waiting = reply.AfterSuccessfulSend(card);
        var next = new QsoCard(QsoTurn.ConfirmAndReport, "PA1ABC", "DL2XYZ", "585", true);
        Assert.Null(waiting.Accept(next with { From = "G3TEST" }));
        Assert.Null(waiting.Accept(next with { To = "G3TEST" }));
        Assert.Null(waiting.Accept(next with { Acknowledges = false }));
        Assert.Null(waiting.Accept(next with { Echo = "595" }));
        Assert.Equal("585", waiting.Accept(next)!.Prepare()!.Echo);
        Assert.Null(waiting.Received);
    }

    [Fact]
    public void ClosingCardMustAcknowledgeTheSentReport()
    {
        var a = GuidedQso.Start("PA1ABC", true);
        var listening = a.AfterSuccessfulSend(a.Prepare()!);
        var reply = listening.Accept(new(QsoTurn.Report, "DL2XYZ", "PA1ABC", "574"))!;
        var waiting = reply.AfterSuccessfulSend(reply.Prepare("585")!);
        var close = new QsoCard(QsoTurn.ConfirmAndClose, "DL2XYZ", "PA1ABC", Acknowledges: true);
        Assert.Null(waiting.Accept(close with { Acknowledges = false }));
        Assert.Null(waiting.Accept(close with { Echo = "574" }));
        Assert.True(waiting.Accept(close)!.CanFinish);
    }

    [Theory]
    [InlineData("n0call")]
    [InlineData("PA1ABC/")]
    [InlineData("DL//1")]
    [InlineData("PA1ABC DL2XYZ")]
    [InlineData("595")]
    public void InvalidStationCannotStartOrAnswer(string call)
    {
        Assert.Throws<ArgumentException>(() => GuidedQso.Start(call, true));
        Assert.Null(GuidedQso.Start("G3TEST", false).Accept(new(QsoTurn.Cq, call, null)));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("599")]
    [InlineData("505")]
    [InlineData("095")]
    [InlineData("595123")]
    [InlineData("57I")]
    public void RejectsMissingOrInvalidRsvInBothDirections(string? value)
    {
        var a = GuidedQso.Start("PA1ABC", true);
        var b = GuidedQso.Start("DL2XYZ", false);
        var cq = a.Prepare()!;
        Assert.Null(b.Accept(cq)!.Prepare(value));
        Assert.Null(a.AfterSuccessfulSend(cq).Accept(new(QsoTurn.Report, b.Station, a.Station, value)));
    }
}
