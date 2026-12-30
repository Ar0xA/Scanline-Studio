using Microsoft.Extensions.Logging.Abstractions;
using ScanlineStudio.Application;
using ScanlineStudio.UI.ViewModels;

namespace ScanlineStudio.UI.Tests;

public sealed class ScoreboardViewModelTests
{
    [Fact]
    public async Task KeepsOnlySameFileStandingsAndRecoversAfterALostUpdate()
    {
        var file = Path.GetTempFileName();
        var picker = new FakeFilePickerService { ScoreboardPath = file };
        var vm = new ScoreboardViewModel(new ScoreboardReader(NullLogger<ScoreboardReader>.Instance),
            picker, new FakeLocalizationService(), NullLogger<ScoreboardViewModel>.Instance);
        try
        {
            const string csv = "callsign,score,rate\nPA1ABC,210,19\n";
            await File.WriteAllTextAsync(file, csv);
            File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddMinutes(-3));
            await vm.ChooseCommand.ExecuteAsync(null);
            Assert.Equal("Scoreboard.Stale", vm.Warning);
            vm.Callsign = "DL1ABC";
            Assert.Equal("Scoreboard.Missing", vm.MyStanding);
            vm.Callsign = " pa1abc ";
            Assert.Equal("Scoreboard.Me", vm.MyStanding);
            var timestamp = vm.LastUpdate;
            File.Delete(file);
            await vm.RefreshCommand.ExecuteAsync(null);
            Assert.Equal("Scoreboard.Retained", vm.Warning);
            Assert.Equal(timestamp, vm.LastUpdate);
            Assert.Single(vm.Rows);
            await File.WriteAllTextAsync(file, csv);
            await vm.RefreshCommand.ExecuteAsync(null);
            Assert.Null(vm.Warning);
            picker.ScoreboardPath = null;
            await vm.ChooseCommand.ExecuteAsync(null);
            Assert.Single(vm.Rows);
            picker.ScoreboardPath = file + ".missing";
            await vm.ChooseCommand.ExecuteAsync(null);
            Assert.Equal("Scoreboard.Error", vm.Warning);
            Assert.Empty(vm.Rows);
            Assert.Null(vm.LastUpdate);
            Assert.Null(vm.MyStanding);
        }
        finally
        {
            vm.Close();
            File.Delete(file);
        }
    }

    [Fact]
    public async Task SkipsOverlappingReadsAndDropsResultsAfterClose()
    {
        var reader = new DelayedReader();
        var vm = new ScoreboardViewModel(reader, new FakeFilePickerService { ScoreboardPath = "test.csv" },
            new FakeLocalizationService(), NullLogger<ScoreboardViewModel>.Instance);
        var pending = vm.ChooseCommand.ExecuteAsync(null);
        Assert.True(vm.Busy);
        Assert.False(vm.ChooseCommand.CanExecute(null));
        Assert.False(vm.RefreshCommand.CanExecute(null));
        await vm.RefreshCommand.ExecuteAsync(null);
        Assert.Equal(1, reader.Calls);
        vm.Close();
        Assert.True(reader.Token.IsCancellationRequested);
        reader.Gate.SetResult(new ScoreboardSnapshot(DateTimeOffset.UtcNow, [new Standing(1, "G1ABC", 42, 3)]));
        await pending;
        Assert.Empty(vm.Rows);
        Assert.Null(vm.Warning);
        Assert.False(vm.RefreshCommand.CanExecute(null));
    }

    private sealed class DelayedReader : IScoreboardReader
    {
        public TaskCompletionSource<ScoreboardSnapshot> Gate { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public CancellationToken Token { get; private set; }
        public int Calls { get; private set; }
        public Task<ScoreboardSnapshot> ReadAsync(string path, CancellationToken cancellationToken)
        {
            Calls++;
            Token = cancellationToken;
            return Gate.Task;
        }
    }
}
