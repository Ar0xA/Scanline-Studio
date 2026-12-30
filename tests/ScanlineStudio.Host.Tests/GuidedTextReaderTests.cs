using Microsoft.Extensions.Logging.Abstractions;
using ScanlineStudio.Abstractions.Imaging;
using ScanlineStudio.Application;
using ScanlineStudio.Core.Imaging;

namespace ScanlineStudio.Host.Tests;

public sealed class GuidedTextReaderTests
{
    private static GuidedQso WaitingForReport()
    {
        var caller = GuidedQso.Start("PA1ABC", true);
        return caller.AfterSuccessfulSend(caller.Prepare()!);
    }

    [Theory]
    [InlineData(320, 256, "DL2XYZ", "574")]
    [InlineData(320, 240, "W1AW", "595")]
    [InlineData(640, 496, "G3TEST", "585")]
    [InlineData(320, 256, "DL2XYZ", null)]
    public async Task ReadsPixelsOfRenderedCards(int width, int height, string sender, string? report)
    {
        var renderer = new TransmitImagePreparer();
        var exchange = report == null ? GuidedQso.Start("PA1ABC", false) : WaitingForReport();
        var card = new QsoCard(exchange.Turn, sender, report == null ? null : exchange.Station, report);
        var layout = QsoCardLayout.Fill(QsoCardLayout.BuiltIn(card.Turn), card, new MacroTextResolver(), new());
        var image = renderer.ApplyTemplate(new ArrayImageSource(width, height, new Rgb24[width * height]), layout!);
        var reader = new GuidedTextReader(NullLogger<GuidedTextReader>.Instance);
        var hint = await new GuidedPictureOcr(reader).ReadAsync(image, exchange, default);
        Assert.NotNull(hint);
        Assert.Equal(new GuidedReading(sender, report, card.To), hint.Rapid);
        Assert.NotNull(hint.Tesseract);
        Assert.Equal(report, hint.Report);
        // Tesseract can read W1AW as WIAW. Never promote a one-engine call.
        if (sender == "W1AW" && hint.Tesseract.Sender != sender)
        {
            Assert.Null(hint.Sender);
            Assert.NotEqual(hint.Rapid, hint.Tesseract);
        }
        else Assert.Equal(sender, hint.Sender);
    }

    [Theory]
    [InlineData("tower-dusk", "Barlow", 4)]
    [InlineData("waterfall", "DejaVu Sans Mono", -3)]
    public async Task PackagedModelsReadSlantedBlurredLetteringOverArtwork(string background, string font, int degrees)
    {
        var reader = new GuidedTextReader(NullLogger<GuidedTextReader>.Instance);
        var renderer = new TransmitImagePreparer();
        var backdrop = await new ImageFileLoader().LoadAsync(Path.Combine(AppContext.BaseDirectory, "assets",
            "templates", "backdrops", background + ".png"), 640, 480);
        var card = renderer.ApplyTemplate(backdrop, new(null, [
            new TemplateTextElement(new(.04, .1, .92, .23), 0, "PA1ABC DE DL2XYZ", new(font, .13, true),
                new(255, 255, 255), new(12, 12, 12), .008, RotationDegrees: degrees),
            new TemplateTextElement(new(.08, .68, .84, .23), 1, "UR RSV 574", new(font, .14, true),
                new(255, 230, 110), new(12, 12, 12), .008, RotationDegrees: degrees)
        ]));
        var blurred = renderer.Resize(renderer.Resize(card, 280, 210, false), 420, 315, false);
        var caller = GuidedQso.Start("PA1ABC", true);
        var hint = await new GuidedPictureOcr(reader).ReadAsync(blurred,
            caller.AfterSuccessfulSend(caller.Prepare()!), default);
        Assert.Equal("DL2XYZ", hint?.Rapid?.Sender);
        Assert.Equal("574", hint?.Rapid?.Report);
    }
}
