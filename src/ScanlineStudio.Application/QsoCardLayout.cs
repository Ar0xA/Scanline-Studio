using System.Collections.Immutable;
using System.Text.RegularExpressions;
using ScanlineStudio.Abstractions.Imaging;
using ScanlineStudio.Abstractions.Radio;

namespace ScanlineStudio.Application;

/// <summary>Layouts are independent of the operator's open editor. Text inside a picture
/// is on-air content, using the same abbreviations as the starter templates.</summary>
public static partial class QsoCardLayout
{
    public static TemplateDocument BuiltIn(QsoTurn turn)
    {
        var message = turn switch
        {
            QsoTurn.Cq => "CQ SSTV",
            QsoTurn.Report => "UR RSV {rsv}",
            QsoTurn.ConfirmAndReport => "R {rsv_received}   UR RSV {rsv}",
            QsoTurn.ConfirmAndClose => "R {rsv_received}   TNX 73",
            QsoTurn.Final73 => "73",
            _ => throw new ArgumentOutOfRangeException(nameof(turn)),
        };
        var header = turn == QsoTurn.Cq ? "DE %m" : "{his_call} DE %m";
        return new(null,
        [
            new TemplateBoxElement(new(0, 0, 1, 1), 0, new(15, 41, 79), null, 0),
            new TemplateBoxElement(new(0, .48, 1, .015), 1, new(88, 161, 206), null, 0),
            new TemplateTextElement(new(.03, .12, .94, .29), 2, header, new("Barlow", .18, true), new(255, 255, 255)),
            new TemplateTextElement(new(.03, .56, .94, .28), 3, message, new("Barlow", .2, true), new(255, 220, 79)),
        ]);
    }

    /// <summary>Override a full-card base without changing the saved template or covering
    /// its labels, inset pictures, borders and translucent overlays.</summary>
    public static TemplateDocument WithBackground(TemplateDocument layout, IImageSource photo)
    {
        var canvas = new NormalizedRect(0, 0, 1, 1);
        var layers = new List<TemplateElement>
        {
            new TemplateImageElement(canvas, int.MinValue, photo, ImageFitMode.Cover),
        };
        foreach (var layer in layout.Elements.OrderBy(e => e.Z))
        {
            // A saved backdrop can sit above a solid canvas. Replace every such base,
            // preserving the frame of a full-size box and all inset images.
            if (layer.Bounds == canvas)
            {
                if (layer is TemplateImageElement { Perspective: null, RotationDegrees: 0 }) continue;
                if (layer is TemplateBoxElement { FillEnabled: true, Opacity: 1, Perspective: null, RotationDegrees: 0 } box)
                {
                    layers.Add(box with { FillEnabled = false });
                    continue;
                }
            }
            layers.Add(layer);
        }
        return layout with { Elements = layers };
    }

    // Guided setup and live cards have no pinned CAT reading or peer locator.
    // The ordinary editor is allowed to preview these fields as blank.
    public static bool NeedsLiveData(TemplateDocument layout) =>
        layout.Elements.OfType<TemplateTextElement>().Any(t =>
            t.Content.Contains("{his_grid}", StringComparison.Ordinal) ||
            OptionalFields.Any(field => t.Content.Contains(field, StringComparison.Ordinal)));

    private static readonly ImmutableArray<string> OptionalFields = ["{freq}", "{mode}", "{dist}", "{bearing}"];

    /// <summary>Return null for missing or unresolved fields. The final visual check for
    /// placement, contrast and legibility belongs to the operator.</summary>
    public static TemplateDocument? Fill(TemplateDocument layout, QsoCard card, IMacroTextResolver resolver,
        OperatorSettings station, RadioState? radio = null, string? peerGrid = null)
    {
        var fields = new Dictionary<string, string>();
        if (card.To != null) fields["his_call"] = card.To;
        if (card.Report != null) fields["rsv"] = card.Report;
        if (card.Echo != null) fields["rsv_received"] = card.Echo;
        if (!string.IsNullOrWhiteSpace(peerGrid)) fields["his_grid"] = peerGrid;
        var identity = station with { Callsign = card.From };
        var output = new List<TemplateElement>();
        foreach (var element in layout.Elements)
        {
            if (element is TemplateTextElement text)
            {
                // Never count a label the renderer skips, or one wholly off-canvas.
                var b = text.Bounds;
                if (!double.IsFinite(b.X) || !double.IsFinite(b.Y) ||
                    !double.IsFinite(b.Width) || !double.IsFinite(b.Height) ||
                    b.Width <= 0 || b.Height <= 0 || b.X >= 1 || b.Y >= 1 ||
                    b.X + b.Width <= 0 || b.Y + b.Height <= 0) return null;
                if (!ValidReportFields(text.Content)) return null;
                foreach (var field in OptionalFields)
                    if (text.Content.Contains(field, StringComparison.Ordinal) &&
                        string.IsNullOrWhiteSpace(resolver.Resolve(field, identity, radio, fields))) return null;
                var content = resolver.Resolve(text.Content, identity, radio, fields);
                if (content.Contains('{') || content.Contains('}')) return null;
                output.Add(text with { Content = content });
            }
            else output.Add(element);
        }

        // Also catch a fixed report split across adjacent text elements (e.g. R and 595).
        var rawText = string.Join(' ', layout.Elements.OfType<TemplateTextElement>().Select(t => t.Content));
        if (!ValidReportFields(rawText)) return null;
        var raw = Words(rawText);
        var words = Words(string.Join(' ', output.OfType<TemplateTextElement>().Select(t => t.Content)));
        bool Has(string word) => words.Contains(word, StringComparer.OrdinalIgnoreCase);
        if (!raw.Contains("%m") || !Has(card.From) ||
            (card.To != null && (!raw.Contains("{his_call}") || !Has(card.To))) ||
            (card.Turn == QsoTurn.Cq && !Has("CQ")) ||
            (card.Report != null && (!raw.Contains("{rsv}") || !Has(card.Report))) ||
            (card.Turn == QsoTurn.Report && (Has("R") || Has("RR73") || Has("RRR"))) ||
            (card.Acknowledges && !Has("R") && !Has("RR73")) ||
            (card.Turn is QsoTurn.ConfirmAndClose or QsoTurn.Final73 && !Has("73") && !Has("RR73")))
            return null;

        return layout with { Elements = output };
    }

    private static string[] Words(string line) =>
        line.Split([' ', '\n', '\r', '\t', ',', '.', '!', ':', '-'], StringSplitOptions.RemoveEmptyEntries);

    // Keep placeholders intact. Parentheses, equals signs and non-ASCII punctuation
    // must not disguise a literal report or change the role of a field.
    [GeneratedRegex(@"\{[^{}]*\}|[\p{L}\p{N}_]+", RegexOptions.CultureInvariant)]
    private static partial Regex ReportTokens();

    [GeneratedRegex(@"^(?:R|RSV|RST|UR)[0-9]{3}$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex FixedReport();

    // Validate before expansion, even when both stations happened to give the same report.
    // Keep an explicit echo and its R together in one text element. A bare R is also valid.
    private static bool ValidReportFields(string line)
    {
        var words = ReportTokens().Matches(line).Select(match => match.Value).ToArray();
        for (var i = 0; i < words.Length; i++)
        {
            var previous = i == 0 ? "" : words[i - 1].ToUpperInvariant();
            var word = words[i];
            if (FixedReport().IsMatch(word)) return false;
            if (word == "{rsv_received}" && previous != "R") return false;
            if (word == "{rsv}" && previous == "R") return false;
            if (previous is "R" or "RSV" or "RST" or "UR" && word.Length == 3 && word.All(char.IsAsciiDigit))
                return false;
        }
        return true;
    }
}
