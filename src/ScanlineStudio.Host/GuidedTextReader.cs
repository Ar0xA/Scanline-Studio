using Microsoft.Extensions.Logging;
using RapidOcrNet;
using ScanlineStudio.Abstractions.Imaging;
using ScanlineStudio.Application;
using SkiaSharp;
using Tesseract;

namespace ScanlineStudio.Host;

/// <summary>Run local Latin OCR only on request, off the dispatcher. Serialize inference
/// across rapid picture changes and release the native models after each scan.</summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1001", Justification =
    "The singleton gate never allocates a wait handle. A cancelled scan may still release it during host shutdown.")]
internal sealed partial class GuidedTextReader(ILogger<GuidedTextReader> logger) : IGuidedTextReader
{
    private readonly SemaphoreSlim _gate = new(1, 1);

    public async Task<(string Rapid, string Tesseract)> ReadAsync(IImageSource image, CancellationToken cancellation)
    {
        await _gate.WaitAsync(cancellation).ConfigureAwait(false);
        try
        {
            Starting(logger);
            using var bitmap = CopyPixels(image, cancellation);
            var rapid = "";
            var tesseract = "";
            try { rapid = await ReadRapidAsync(bitmap, cancellation).ConfigureAwait(false); }
            catch (Exception ex) when (ex is not OperationCanceledException) { Unavailable(logger, "RapidOCR", ex); }
            cancellation.ThrowIfCancellationRequested();
            try { tesseract = ReadTesseract(bitmap); }
            catch (Exception ex) when (ex is not OperationCanceledException) { Unavailable(logger, "Tesseract", ex); }
            cancellation.ThrowIfCancellationRequested();
            return (rapid, tesseract);
        }
        finally
        {
            _gate.Release();
        }
    }

    private static async Task<string> ReadRapidAsync(SKBitmap bitmap, CancellationToken cancellation)
    {
        using var engine = new RapidOcr();
        engine.InitModels(numThread: 1);
        var options = RapidOcrOptions.Default with { DoAngle = false };
        var result = await engine.DetectAsync(bitmap, options, null, cancellation).ConfigureAwait(false);
        // The detector sometimes splits a single header into three separate boxes.
        var boxes = result.TextBlocks.Take(64)
            .Where(b => b.Text.Length <= 128 && b.CharScores is { Length: > 0 } scores && scores.Average() >= .80)
            .Select(b => new { b.Text, Left = b.BoxPoints.Min(p => p.X), Center = b.BoxPoints.Average(p => p.Y),
                Height = b.BoxPoints.Max(p => p.Y) - b.BoxPoints.Min(p => p.Y) })
            .OrderBy(b => b.Center).ToList();
        var lines = new List<string>();
        while (boxes.Count != 0)
        {
            var first = boxes[0];
            var line = boxes.Where(b => b.Center - first.Center <= first.Height * .55).OrderBy(b => b.Left).ToList();
            lines.Add(string.Join(' ', line.Select(b => b.Text)));
            foreach (var box in line) boxes.Remove(box);
        }
        return string.Join('\n', lines);
    }

    private static string ReadTesseract(SKBitmap bitmap)
    {
        using var engine = new TesseractEngine(Path.Combine(AppContext.BaseDirectory, "tessdata"), "eng", EngineMode.LstmOnly);
        engine.SetVariable("tessedit_char_whitelist", "ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789/ ");
        using var bytes = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        using var pix = Pix.LoadFromMemory(bytes.ToArray());
        var scale = Math.Clamp(960f / bitmap.Width, 1, 3);
        using var enlarged = pix.Scale(scale, scale);
        using var straight = enlarged.Deskew();
        using var page = engine.Process(straight, PageSegMode.SparseText);
        return page.GetText();
    }

    private static SKBitmap CopyPixels(IImageSource source, CancellationToken cancellation)
    {
        var colors = new SKColor[source.Width * source.Height];
        for (var y = 0; y < source.Height; y++)
        {
            cancellation.ThrowIfCancellationRequested();
            var row = source.GetScanline(y);
            for (var x = 0; x < source.Width; x++)
            {
                var pixel = row[x];
                colors[y * source.Width + x] = new(pixel.R, pixel.G, pixel.B);
            }
        }
        return new SKBitmap(source.Width, source.Height) { Pixels = colors };
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "Loading Guided QSO OCR models")]
    private static partial void Starting(ILogger logger);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Guided QSO OCR failed for {Reader}")]
    private static partial void Unavailable(ILogger logger, string reader, Exception ex);
}
