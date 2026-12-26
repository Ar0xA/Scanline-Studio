using System.Diagnostics;
using Microsoft.Extensions.Logging;
using ScanlineStudio.Abstractions.Imaging;
using ScanlineStudio.Core.Drm.Tx;

namespace ScanlineStudio.Host;

/// <summary>Offline interoperability with SSTV Next nds500-1.2-test2, draft 0.2.
/// The only native executables launched are the two fixed names in the supplied tools directory.</summary>
internal sealed partial class Nds500Command(
    IImageFileLoader loader, ITransmitImagePreparer preparer, IJpeg2000Codec codec,
    IReceivedImageDecoder decoder, IImageSourceWriter writer, ILogger<Nds500Command> logger)
{
    internal async Task<int> RunAsync(string[] args, CancellationToken ct)
    {
        try
        {
            if (args is not [_, "encode", "XR" or "R" or "F", _, _, _] and not [_, "decode", _, _]
                || !Path.IsPathFullyQualified(args[0]))
            {
                Usage(logger);
                return 1;
            }

            var encode = args[1] == "encode";
            var input = Path.GetFullPath(args[^2]);
            var output = Path.GetFullPath(args[^1]);
            var name = encode ? "nds_enc" : "nds_dec";
            var tool = Path.Combine(args[0], OperatingSystem.IsWindows() ? name + ".exe" : name);
            Starting(logger, tool, input, output);
            ct.ThrowIfCancellationRequested();
            if (!File.Exists(tool) || !File.Exists(input))
            {
                throw new FileNotFoundException("Missing NDS-500 tool or input file.");
            }

            if (File.Exists(output) || Directory.Exists(output)
                || !string.Equals(Path.GetExtension(output), encode ? ".wav" : ".png", StringComparison.OrdinalIgnoreCase))
            {
                throw new IOException("Expected a new WAV (encode) or PNG (decode) path.");
            }

            var scratch = Directory.CreateTempSubdirectory("scanline-nds-");
            try
            {
                string result;
                if (encode)
                {
                    if (args[3].Length is < 1 or > 12 || args[3].Any(c => !char.IsAsciiLetterOrDigit(c) && c != '/'))
                    {
                        throw new ArgumentException("Expected a callsign of 1–12 ASCII letters, digits or slashes.");
                    }

                    var source = await loader.LoadOriginalAsync(input, ct).ConfigureAwait(false);
                    var picture = preparer.Resize(source, 320, 256, preserveAspect: true);
                    var jp2 = EncodePicture(picture);
                    // nds_enc re-encodes files over 5000 bytes. Keep Scanline's own JP2 encoding.
                    if (jp2.Length > 5000)
                    {
                        throw new InvalidDataException("Encoded image exceeds the NDS-500 prototype limit.");
                    }

                    await File.WriteAllBytesAsync(Path.Combine(scratch.FullName, "picture.jp2"), jp2, ct).ConfigureAwait(false);
                    result = Path.Combine(scratch.FullName, "output.wav");
                    await InvokeAsync(tool, scratch.FullName,
                        ["-l", args[2], "-c", args[3], "-s", "48000", "-n", "picture.j2k", "picture.jp2", "output.wav"], ct)
                        .ConfigureAwait(false);
                }
                else
                {
                    var received = scratch.CreateSubdirectory("received");
                    var status = await InvokeAsync(tool, scratch.FullName, ["-o", "received", input], ct).ConfigureAwait(false);
                    if (status == 2)
                    {
                        Incomplete(logger);
                        return 2;
                    }

                    // Never propagate a name from the air to the destination. Require one complete picture.
                    var files = received.GetFiles();
                    if (files.Length != 1 || files[0].Length is < 1 or > 125000 || files[0].LinkTarget is not null)
                    {
                        throw new InvalidDataException("Expected one complete NDS-500 picture.");
                    }

                    var bytes = await File.ReadAllBytesAsync(files[0].FullName, ct).ConfigureAwait(false);
                    var image = decoder.TryDecode(bytes) ?? throw new InvalidDataException("Unsupported or damaged NDS-500 picture.");
                    result = Path.Combine(scratch.FullName, "result.png");
                    await writer.WritePngAsync(image, result, ct).ConfigureAwait(false);
                }

                ct.ThrowIfCancellationRequested();
                await SaveResultAsync(result, output, ct).ConfigureAwait(false);
                Completed(logger, output);
                return 0;
            }
            finally
            {
                scratch.Delete(recursive: true);
            }
        }
        catch (Exception ex)
        {
            Failed(logger, ex);
            return 1;
        }
    }

    // Stage alongside the requested output so the final rename is on the same filesystem.
    private static async Task SaveResultAsync(string result, string output, CancellationToken ct)
    {
        var temporary = Path.Combine(Path.GetDirectoryName(output)!, Path.GetRandomFileName());
        var created = false;
        try
        {
            await using (var source = File.OpenRead(result))
            await using (var destination = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                created = true;
                await source.CopyToAsync(destination, ct).ConfigureAwait(false);
            }

            ct.ThrowIfCancellationRequested();
            File.Move(temporary, output, overwrite: false);
            created = false;
        }
        finally
        {
            if (created)
            {
                File.Delete(temporary);
            }
        }
    }

    private byte[] EncodePicture(IImageSource image)
    {
        var stride = image.Width * 3;
        var rgb = new byte[stride * image.Height];
        for (var y = 0; y < image.Height; y++)
        {
            var row = image.GetScanline(y);
            for (var x = 0; x < row.Length; x++)
            {
                var i = y * stride + x * 3;
                rgb[i] = row[x].R;
                rgb[i + 1] = row[x].G;
                rgb[i + 2] = row[x].B;
            }
        }

        return codec.EncodeRgb24(rgb, image.Width, image.Height, stride,
            DrmJp2Ratio.FromTargetSize(image.Width, image.Height, 3000));
    }

    private static async Task<int> InvokeAsync(string tool, string directory, string[] arguments, CancellationToken ct)
    {
        var info = new ProcessStartInfo(tool) { WorkingDirectory = directory, UseShellExecute = false, CreateNoWindow = true };
        foreach (var argument in arguments)
        {
            info.ArgumentList.Add(argument);
        }

        ct.ThrowIfCancellationRequested();
        using var process = Process.Start(info) ?? throw new InvalidOperationException("NDS-500 tool did not start.");
        try
        {
            await process.WaitForExitAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
            throw;
        }

        if (process.ExitCode != 0 && !(process.ExitCode == 2 && arguments[0] == "-o"))
        {
            throw new InvalidOperationException($"NDS-500 tool exited with code {process.ExitCode}.");
        }

        return process.ExitCode;
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Usage: --nds500 <absolute-tool-directory> encode <XR|R|F> <call> <image> <new.wav> or --nds500 <absolute-tool-directory> decode <recording.wav> <new.png>")]
    private static partial void Usage(ILogger logger);

    [LoggerMessage(Level = LogLevel.Information, Message = "Running NDS-500 tool {Tool} on {Input} for {Output}")]
    private static partial void Starting(ILogger logger, string tool, string input, string output);

    [LoggerMessage(Level = LogLevel.Warning, Message = "No complete NDS-500 file received")]
    private static partial void Incomplete(ILogger logger);

    [LoggerMessage(Level = LogLevel.Information, Message = "Saved NDS-500 result to {Output}")]
    private static partial void Completed(ILogger logger, string output);

    [LoggerMessage(Level = LogLevel.Error, Message = "NDS-500 conversion failed")]
    private static partial void Failed(ILogger logger, Exception exception);
}
