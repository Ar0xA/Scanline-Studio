using Microsoft.Extensions.Logging.Abstractions;
using ScanlineStudio.Abstractions.Imaging;
using ScanlineStudio.Core.Audio;
using ScanlineStudio.Core.Imaging;
using ScanlineStudio.Imaging.OpenJpeg;

namespace ScanlineStudio.Host.Tests;

public sealed class Nds500CommandTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("nds test ");
    private readonly ImageFileLoader _loader = new();
    private readonly ImageSourceWriter _writer = new();
    private readonly Nds500Command _command;

    public Nds500CommandTests()
    {
        var codec = new OpenJpegJpeg2000Codec(NullLogger<OpenJpegJpeg2000Codec>.Instance);
        _command = new Nds500Command(_loader, new TransmitImagePreparer(), codec,
            new DrmImageDecoder(codec, NullLogger<DrmImageDecoder>.Instance), _writer, NullLogger<Nds500Command>.Instance);
    }

    public void Dispose() => _root.Delete(recursive: true);

    [Fact]
    public async Task RejectsMissingToolsAndInvalidArgumentsWithoutCreatingFiles()
    {
        var output = Path.Combine(_root.FullName, "picture.png");
        Assert.Equal(1, await _command.RunAsync([], default));
        Assert.Equal(1, await _command.RunAsync([".", "decode", "in.wav", output], default));
        Assert.Equal(1, await _command.RunAsync([_root.FullName, "encode", "X", "TEST", "in.png", "out.wav"], default));
        Assert.Equal(1, await _command.RunAsync([_root.FullName, "decode", "in.wav", output], default));
        Assert.Empty(_root.GetFileSystemInfos());
    }

    [NdsToolsTheory]
    [InlineData("XR")]
    [InlineData("R")]
    [InlineData("F")]
    public async Task ReferenceTools_ReceivePaddedPictureAndPreserveExistingOutput(string level)
    {
        var image = Path.Combine(_root.FullName, "original image.png");
        var wav = Path.Combine(_root.FullName, "output audio.wav");
        var result = Path.Combine(_root.FullName, "received image.png");
        var pixels = Enumerable.Repeat(new Rgb24(220, 60, 25), 160 * 80).ToArray();
        await _writer.WritePngAsync(new ArrayImageSource(160, 80, pixels), image);
        var tools = Environment.GetEnvironmentVariable("SCANLINE_NDS_TOOLS")!;
        var transmit = new[] { tools, "encode", level, "TEST/P", image, wav };
        using var limit = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        Assert.Equal(0, await _command.RunAsync(transmit, limit.Token));
        Assert.Equal(48000, WavFile.Read(wav).SampleRate);
        Assert.Equal(0, await _command.RunAsync([tools, "decode", wav, result], limit.Token));
        var rx = await _loader.LoadOriginalAsync(result);
        Assert.Equal((320, 256), (rx.Width, rx.Height));
        Assert.InRange(rx.GetScanline(128)[160].R, 210, 230);
        Assert.InRange(rx.GetScanline(128)[160].G, 50, 70);
        Assert.InRange(rx.GetScanline(10)[160].R, 0, 10);
        var original = await File.ReadAllBytesAsync(result);
        Assert.Equal(1, await _command.RunAsync([tools, "decode", wav, result], limit.Token));
        Assert.Equal(original, await File.ReadAllBytesAsync(result));
    }

    [SkipOnWindowsFact]
    public async Task Cancellation_StopsRunningToolAndRemovesItsWorkingDirectory()
    {
        var tool = Path.Combine(_root.FullName, "nds_dec");
        var marker = Path.Combine(_root.FullName, "started");
        var wav = Path.Combine(_root.FullName, "input.wav");
        var output = Path.Combine(_root.FullName, "result.png");
        WavFile.Write(wav, new float[12000], 12000);
        await File.WriteAllTextAsync(tool, "#!/bin/sh\npwd > \"$(dirname \"$0\")/started\"\nexec sleep 30\n");
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(tool, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        }

        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var task = _command.RunAsync([_root.FullName, "decode", wav, output], limit.Token);
        while (!File.Exists(marker) || new FileInfo(marker).Length == 0)
        {
            await Task.Delay(20, limit.Token);
        }

        await limit.CancelAsync();
        Assert.Equal(1, await task.WaitAsync(TimeSpan.FromSeconds(5)));
        var workingDirectory = (await File.ReadAllTextAsync(marker)).Trim();
        Assert.NotEmpty(workingDirectory);
        Assert.False(Directory.Exists(workingDirectory));
        Assert.False(File.Exists(output));
    }

    [NdsToolsTheory]
    [InlineData(false, 2)]
    [InlineData(true, 1)]
    public async Task NoCompletePictureOrCancelled_DoesNotSave(bool cancel, int expected)
    {
        var wav = Path.Combine(_root.FullName, "empty.wav");
        var output = Path.Combine(_root.FullName, "result.png");
        WavFile.Write(wav, new float[12000], 12000);
        var tools = Environment.GetEnvironmentVariable("SCANLINE_NDS_TOOLS")!;
        Assert.Equal(expected, await _command.RunAsync([tools, "decode", wav, output], new CancellationToken(cancel)));
        Assert.False(File.Exists(output));
    }
}

public sealed class NdsToolsTheoryAttribute : TheoryAttribute
{
    public NdsToolsTheoryAttribute()
    {
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("SCANLINE_NDS_TOOLS")))
        {
            Skip = "Set SCANLINE_NDS_TOOLS to the SSTV Next nds500-1.2-test2 tools directory.";
        }
    }
}
