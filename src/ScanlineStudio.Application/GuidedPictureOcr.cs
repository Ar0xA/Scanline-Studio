using System.Text.RegularExpressions;
using ScanlineStudio.Abstractions.Imaging;

namespace ScanlineStudio.Application;

/// <summary>Unverified picture text, never decoder evidence or an acknowledgement.</summary>
public sealed record GuidedReading(string? Sender, string? Report, string? Recipient = null);

public sealed record GuidedPictureHint(GuidedReading? Rapid, GuidedReading? Tesseract, bool OtherContact = false, bool Identified = false)
{
    public bool DisagreesWith(string call) =>
        Rapid?.Sender is { } a && a != call || Tesseract?.Sender is { } b && b != call;

    public GuidedPictureHint WithDecodedSender(string call)
    {
        var other = OtherContact || DisagreesWith(call);
        return this with { Identified = !other, OtherContact = other };
    }

    public string? Sender => !OtherContact && Rapid?.Sender == Tesseract?.Sender ? Rapid?.Sender : null;
    public string? Report => !OtherContact && Rapid?.Report == Tesseract?.Report ? Rapid?.Report : null;
}

public interface IGuidedPictureOcr
{
    Task<GuidedPictureHint?> ReadAsync(IImageSource image, GuidedQso exchange, CancellationToken cancellation);
}

/// <summary>Called off the dispatcher with a bounded, loaded history image.</summary>
public interface IGuidedTextReader
{
    Task<(string Rapid, string Tesseract)> ReadAsync(IImageSource image, CancellationToken cancellation);
}

public sealed partial class GuidedPictureOcr(IGuidedTextReader reader) : IGuidedPictureOcr
{
    public Task<GuidedPictureHint?> ReadAsync(IImageSource image, GuidedQso exchange, CancellationToken cancellation)
        => Task.Run(async () =>
        {
            if (image.Width is < 16 or > 2048 || image.Height is < 10 or > 2048) return null;
            var (rapid, tesseract) = await reader.ReadAsync(image, cancellation).ConfigureAwait(false);
            cancellation.ThrowIfCancellationRequested();
            return Compare(rapid, tesseract, exchange);
        }, cancellation);

    // Stay on the same line. A bare three-digit number might be an echo or serial.
    [GeneratedRegex(@"\b(?:([A-Z0-9/]{3,20}) +)?DE +([A-Z0-9/]{3,20})(?=[\s).,;!]|$)")]
    private static partial Regex SenderPattern();

    [GeneratedRegex(@"\bUR *(?:RS[VT] *)?[:=]? *([1-5][1-9][1-5])(?=[\s).,;!]|$)")]
    private static partial Regex ReportPattern();

    [GeneratedRegex(@"\bCQ\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CqPattern();

    internal static GuidedPictureHint? Compare(string rapid, string tesseract, GuidedQso exchange)
    {
        var a = Parse(rapid, exchange);
        var b = Parse(tesseract, exchange);
        bool Other(GuidedReading? r) => r != null &&
            (r.Sender == exchange.Station || r.Sender != null && exchange.Peer != null && r.Sender != exchange.Peer ||
             r.Recipient != null && (exchange.Turn == QsoTurn.Cq || r.Recipient != exchange.Station));
        var unexpectedCq = exchange.Turn != QsoTurn.Cq && (CqPattern().IsMatch(rapid) || CqPattern().IsMatch(tesseract));
        if (a == null && b == null && !unexpectedCq) return null;
        var other = unexpectedCq || Other(a) || Other(b);
        var senderMatches = a?.Sender != null && a.Sender == b?.Sender;
        var identified = !other && (exchange.Peer != null ? senderMatches
            : exchange.Turn == QsoTurn.Cq
                ? senderMatches && CqPattern().IsMatch(rapid) && CqPattern().IsMatch(tesseract)
                : a?.Recipient == exchange.Station && b?.Recipient == exchange.Station);
        return new(a, b, other, identified);
    }

    internal static GuidedReading? Parse(string text, GuidedQso exchange)
    {
        text = text.ToUpperInvariant();
        var headers = SenderPattern().Matches(text);
        var senders = headers.Select(m => m.Groups[2].Value).Where(GuidedQso.IsCall).Distinct().ToArray();
        var recipients = headers.Select(m => m.Groups[1].Value).Where(GuidedQso.IsCall).Distinct().ToArray();
        if (senders.Length > 1 || recipients.Length > 1) return null;
        var reports = ReportPattern().Matches(text).Select(m => m.Groups[1].Value).Distinct().ToArray();
        var report = exchange.Turn is QsoTurn.Report or QsoTurn.ConfirmAndReport && reports.Length == 1
            ? reports[0] : null;
        return senders.Length == 0 && recipients.Length == 0 && report == null ? null : new(senders.FirstOrDefault(), report, recipients.FirstOrDefault());
    }
}
