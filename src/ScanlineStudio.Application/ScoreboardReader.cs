using System.Globalization;
using System.Text;
using Microsoft.Extensions.Logging;

namespace ScanlineStudio.Application;

public sealed record Standing(int Rank, string Callsign, long Score, int LastHour);
public sealed record ScoreboardSnapshot(DateTimeOffset WrittenUtc, IReadOnlyList<Standing> Rows);

public interface IScoreboardReader
{
    Task<ScoreboardSnapshot> ReadAsync(string path, CancellationToken cancellationToken);
}

/// <summary>Reads one complete snapshot from an external logger. The logger owns the
/// contest rules and rate calculation. Rank is relative to this file only.</summary>
public sealed partial class ScoreboardReader(ILogger<ScoreboardReader> logger) : IScoreboardReader
{
    private const int MaxBytes = 1024 * 1024;
    private const int MaxRows = 10_000;

    public Task<ScoreboardSnapshot> ReadAsync(string path, CancellationToken cancellationToken) =>
        Task.Run(() => Read(path, cancellationToken), cancellationToken);

    private ScoreboardSnapshot Read(string path, CancellationToken token)
    {
        Reading(logger);
        var file = new FileInfo(path);
        var length = file.Length;
        var written = file.LastWriteTimeUtc;
        if (length is <= 0 or > MaxBytes)
            throw new InvalidDataException();

        // Allow both in-place updates and atomic replacement. Limit actual reads even
        // if the producer appends during this pass. The next tick retries any race.
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var bytes = new byte[length];
        stream.ReadExactly(bytes);
        file.Refresh();
        if (stream.ReadByte() != -1 || file.Length != length || file.LastWriteTimeUtc != written)
            throw new IOException("Scoreboard changed while reading.");

        token.ThrowIfCancellationRequested();
        // A terminating newline commits the final row, including its numeric rate.
        if (bytes[^1] != '\n')
            throw new InvalidDataException();

        using var csv = new StringReader(new UTF8Encoding(false, true).GetString(bytes).TrimStart('\uFEFF'));
        if (!string.Equals(csv.ReadLine()?.Trim(), "callsign,score,rate", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException();

        var calls = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var rows = new List<Standing>();
        while (csv.ReadLine() is { } line)
        {
            token.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(line)) continue;
            if (rows.Count == MaxRows || line.Length > 128) throw new InvalidDataException();
            var fields = line.Split(',', StringSplitOptions.TrimEntries);
            if (fields.Length != 3 || fields[0].Length is < 1 or > 32 ||
                !fields[0].All(c => char.IsAsciiLetterOrDigit(c) || c is '/' or '-') ||
                !calls.Add(fields[0]) || !fields[1].All(char.IsAsciiDigit) || !fields[2].All(char.IsAsciiDigit) ||
                !long.TryParse(fields[1], NumberStyles.None, CultureInfo.InvariantCulture, out var score) ||
                !int.TryParse(fields[2], NumberStyles.None, CultureInfo.InvariantCulture, out var rate))
                throw new InvalidDataException();

            rows.Add(new Standing(0, fields[0].ToUpperInvariant(), score, rate));
        }

        if (rows.Count == 0) throw new InvalidDataException();
        rows.Sort((a, b) => a.Score != b.Score
            ? b.Score.CompareTo(a.Score)
            : StringComparer.Ordinal.Compare(a.Callsign, b.Callsign));
        for (var i = 0; i < rows.Count; i++)
        {
            var tied = i > 0 && rows[i - 1].Score == rows[i].Score;
            rows[i] = rows[i] with { Rank = tied ? rows[i - 1].Rank : i + 1 };
        }

        return new ScoreboardSnapshot(written, rows);
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "Reading external logger scoreboard")]
    private static partial void Reading(ILogger logger);
}
