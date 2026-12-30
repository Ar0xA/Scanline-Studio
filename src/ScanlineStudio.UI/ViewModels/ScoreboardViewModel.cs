using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using ScanlineStudio.Abstractions.Localization;
using ScanlineStudio.Application;
using ScanlineStudio.UI.Services;

namespace ScanlineStudio.UI.ViewModels;

/// <summary>One instance per scoreboard window. All commands run on the UI dispatcher.
/// A tick during a file picker or read is skipped. Closing cancels and ignores late results.</summary>
public sealed partial class ScoreboardViewModel(
    IScoreboardReader reader,
    IFilePickerService picker,
    ILocalizationService locale,
    ILogger<ScoreboardViewModel> logger) : ViewModelBase
{
    private bool _closed;
    private ScoreboardSnapshot? _snapshot;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ChooseCommand))]
    [NotifyCanExecuteChangedFor(nameof(RefreshCommand))]
    private bool _busy;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RefreshCommand))]
    private string? _filePath;

    [ObservableProperty]
    private IReadOnlyList<Standing> _rows = [];

    [ObservableProperty]
    private string? _warning;

    [ObservableProperty]
    private string? _lastUpdate;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MyStanding))]
    private string? _callsign;

    public string? MyStanding => string.IsNullOrWhiteSpace(Callsign) || Rows.Count == 0 ? null
        : Rows.FirstOrDefault(r => r.Callsign.Equals(Callsign.Trim(), StringComparison.OrdinalIgnoreCase)) is { } me
            ? locale.GetString("Scoreboard.Me", me.Callsign, me.Rank, me.Score, me.LastHour)
            : locale.GetString("Scoreboard.Missing");

    private bool CanChoose() => !Busy && !_closed;
    private bool CanRefresh() => CanChoose() && FilePath != null;

    [RelayCommand(CanExecute = nameof(CanChoose))]
    private Task ChooseAsync(CancellationToken ct) => UpdateAsync(true, ct);

    [RelayCommand(CanExecute = nameof(CanRefresh))]
    private Task RefreshAsync(CancellationToken ct) => UpdateAsync(false, ct);

    private async Task UpdateAsync(bool choose, CancellationToken ct)
    {
        if (!CanChoose()) return;
        Busy = true;
        try
        {
            if (choose)
            {
                Choosing(logger);
                var next = await picker.PickScoreboardFileAsync();
                if (_closed || ct.IsCancellationRequested || next is null) return;
                if (next != FilePath)
                {
                    _snapshot = null;
                    Rows = [];
                    OnPropertyChanged(nameof(MyStanding));
                    LastUpdate = Warning = null;
                    FilePath = next;
                }
            }

            if (FilePath is null) return;
            var board = await reader.ReadAsync(FilePath, ct);
            if (_closed || ct.IsCancellationRequested) return;
            if (_snapshot?.WrittenUtc != board.WrittenUtc || !_snapshot.Rows.SequenceEqual(board.Rows))
            {
                _snapshot = board;
                Rows = board.Rows;
                LastUpdate = locale.GetString("Scoreboard.Written", board.WrittenUtc.UtcDateTime.ToString("u"));
                OnPropertyChanged(nameof(MyStanding));
            }

            var age = DateTimeOffset.UtcNow - board.WrittenUtc;
            Warning = Math.Abs(age.TotalMinutes) >= 2 ? locale.GetString("Scoreboard.Stale") : null;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (_closed) return;
            var message = locale.GetString(Rows.Count == 0 ? "Scoreboard.Error" : "Scoreboard.Retained");
            if (Warning != message) ReadFailed(logger, ex);
            Warning = message;
        }
        finally
        {
            Busy = false;
        }
    }

    public void Close()
    {
        _closed = true;
        RefreshCommand.Cancel();
        ChooseCommand.Cancel();
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Choosing a local scoreboard file")]
    private static partial void Choosing(ILogger logger);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not read the external scoreboard")]
    private static partial void ReadFailed(ILogger logger, Exception exception);
}
