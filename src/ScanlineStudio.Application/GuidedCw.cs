namespace ScanlineStudio.Application;

/// <summary>Strict text recognition after ordinary CW-ID decoding. A matching message
/// is evidence for an operator, never authority to accept, log or transmit.</summary>
public static class GuidedCw
{
    public static QsoCard? Parse(string text)
    {
        if (text.Length is 0 or > 77 || text.Any(c => !char.IsAscii(c))) return null;
        var words = text.ToUpperInvariant().Split([' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
        QsoCard? card = words switch
        {
            ["DE", var sender, "CQ", "K"] => new(QsoTurn.Cq, sender, null),
            ["DE", var sender, var peer, "UR", var report, "K"] when GuidedQso.IsReport(report) =>
                new(QsoTurn.Report, sender, peer, report),
            ["DE", var sender, var peer, "R", var report, "K"] when GuidedQso.IsReport(report) =>
                new(QsoTurn.ConfirmAndReport, sender, peer, report, true),
            ["DE", var sender, var peer, "RR73", "SK"] => new(QsoTurn.ConfirmAndClose, sender, peer, null, true),
            ["DE", var sender, var peer, "73", "SK"] => new(QsoTurn.Final73, sender, peer),
            _ => null,
        };
        if (card == null || !ValidCall(card.From) || card.From == card.To) return null;
        return card.To == null || ValidCall(card.To) ? card : null;
    }

    private static bool ValidCall(string value) => value.Length <= 16 && GuidedQso.IsCall(value);
}
