using Microsoft.Extensions.Logging.Abstractions;

namespace ScanlineStudio.Application.Tests;

public sealed class ScoreboardReaderTests
{
    private readonly ScoreboardReader _reader = new(NullLogger<ScoreboardReader>.Instance);

    [Fact]
    public async Task RanksScoresWithTiesAndDoesNotUseRateAsATiebreaker()
    {
        var path = Path.GetTempFileName();
        try
        {
            await File.WriteAllTextAsync(path, "\uFEFFCALLSIGN,Score,Rate\r\nPA1ABC/P,120,21\r\nde1abc,120,9\r\nF4XYZ,99,50\r\n");
            var snapshot = await _reader.ReadAsync(path, default);
            Assert.Equal(new[] { new Standing(1, "DE1ABC", 120, 9), new Standing(1, "PA1ABC/P", 120, 21),
                new Standing(3, "F4XYZ", 99, 50) }, snapshot.Rows);
            Assert.Equal(File.GetLastWriteTimeUtc(path), snapshot.WrittenUtc.UtcDateTime);
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _reader.ReadAsync(path, new CancellationToken(true)));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("PA1ABC,1,1")]
    [InlineData("PA1ABC,2,3\npa1abc,7,5\n")]
    [InlineData("PA1ABC,1,1\nDL1ABC,1\n")]
    [InlineData("PA1ABC,-1,1\n")]
    [InlineData("PA1ABC,1,4\0\n")]
    [InlineData("PA1ABC,1,2147483648\n")]
    [InlineData("PA1ABC,1,4,0\n")]
    [InlineData("=test,2,1\n")]
    public async Task RejectsIncompleteOrAmbiguousTables(string rows)
    {
        var path = Path.GetTempFileName();
        try
        {
            await File.WriteAllTextAsync(path, "callsign,score,rate\n" + rows);
            await Assert.ThrowsAsync<InvalidDataException>(() => _reader.ReadAsync(path, default));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task RejectsWrongColumnsOrOversizedFile()
    {
        var path = Path.GetTempFileName();
        try
        {
            await File.WriteAllTextAsync(path, "callsign,rate,score\nPA1ABC,3,2\n");
            await Assert.ThrowsAsync<InvalidDataException>(() => _reader.ReadAsync(path, default));
            await File.WriteAllBytesAsync(path, new byte[1024 * 1024 + 1]);
            await Assert.ThrowsAsync<InvalidDataException>(() => _reader.ReadAsync(path, default));
        }
        finally
        {
            File.Delete(path);
        }
    }
}
