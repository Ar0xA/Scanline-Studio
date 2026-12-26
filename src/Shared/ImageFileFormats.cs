using Microsoft.Extensions.Logging;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats;
using SixLabors.ImageSharp.Formats.Bmp;
using SixLabors.ImageSharp.Formats.Gif;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.Formats.Pbm;
using SixLabors.ImageSharp.Formats.Png;
using SixLabors.ImageSharp.Formats.Qoi;
using SixLabors.ImageSharp.Formats.Tga;
using SixLabors.ImageSharp.Formats.Webp;

namespace ScanlineStudio.Core;

// Shared source keeps Imaging and Logbook independent. Register the supported decoders
// explicitly so neither identification nor loading invokes the pinned TIFF codec, even
// when a shared template or history file has been renamed to .png.
internal sealed partial class ImageFileFormats
{
    private readonly Configuration _configuration = new(
        new PngConfigurationModule(), new JpegConfigurationModule(), new BmpConfigurationModule(),
        new GifConfigurationModule(), new WebpConfigurationModule(), new PbmConfigurationModule(),
        new QoiConfigurationModule(), new TgaConfigurationModule());

    public DecoderOptions ForRead(ILogger logger, Size? targetSize = null)
    {
        ReadingImage(logger);
        return new DecoderOptions { Configuration = _configuration, MaxFrames = 1, TargetSize = targetSize };
    }

    [LoggerMessage(Level = LogLevel.Trace, Message = "Reading a local image with the configured file decoders")]
    private static partial void ReadingImage(ILogger logger);
}
