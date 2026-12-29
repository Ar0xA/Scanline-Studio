using CommunityToolkit.Mvvm.Input;
using ScanlineStudio.Abstractions.Imaging;
using ScanlineStudio.Application;
using ScanlineStudio.UI.Services;

namespace ScanlineStudio.UI.ViewModels;

public sealed record QsoBackgroundChoice(string Label, string Details, bool Selected);

public sealed partial class GuidedQsoPaneViewModel
{
    private readonly IFilePickerService _picker;
    private readonly Random _random = new();
    private Dictionary<string, string[]> _backgrounds = [];

    public QsoBackgroundChoice CqBackground => Describe(QsoTurn.Cq);
    public QsoBackgroundChoice ReportBackground => Describe(QsoTurn.Report);
    public QsoBackgroundChoice ConfirmBackground => Describe(QsoTurn.ConfirmAndReport);
    public QsoBackgroundChoice CloseBackground => Describe(QsoTurn.ConfirmAndClose);
    public QsoBackgroundChoice FinalBackground => Describe(QsoTurn.Final73);

    private QsoBackgroundChoice Describe(QsoTurn turn)
    {
        if (_backgrounds.GetValueOrDefault(turn.ToString()) is not { Length: > 0 } paths)
            return new(T("Background"), T("BackgroundHelp"), false);
        return new(paths.Length == 1 ? Path.GetFileName(paths[0]) : T("RandomBackground", paths.Length),
            string.Join(Environment.NewLine, paths), true);
    }

    [RelayCommand]
    private Task PickBackgroundAsync(string slot) => RunAsync("PickBackground", async () =>
    {
        if (!InSetup || !Enum.TryParse<QsoTurn>(slot, out var turn) || turn == QsoTurn.Complete) return;
        var paths = await _picker.PickBackgroundFilesAsync();
        if (_disposed || paths.Length == 0) return;
        _backgrounds[slot] = paths;
        ClearSample();
    });

    [RelayCommand]
    private void ClearBackground(string slot)
    {
        if (_disposed || Busy || !InSetup) return;
        Action(_log, "ClearBackground");
        _backgrounds.Remove(slot);
        ClearSample();
        Refresh();
    }

    private sealed class BackgroundLoadException(Exception cause)
        : Exception("The selected Guided QSO background could not be opened.", cause);

    // Select once when preparing a card. Editing an RSV, reviewing and sending reuse the
    // same document. Save opens every file so a broken selection cannot pass by chance.
    private async Task<TemplateDocument> WithBackgroundAsync(TemplateDocument layout, QsoTurn turn,
        Dictionary<string, string[]>? backgrounds, bool saving)
    {
        if (backgrounds?.GetValueOrDefault(turn.ToString()) is not { Length: > 0 } paths) return layout;

        IImageSource photo;
        try
        {
            if (saving)
            {
                foreach (var other in paths.Skip(1))
                {
                    if (_disposed) return layout;
                    await _loader.LoadAsync(other, 320, 256);
                }
            }
            photo = await _loader.LoadOriginalAsync(paths[saving ? 0 : _random.Next(paths.Length)]);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw new BackgroundLoadException(ex);
        }

        return QsoCardLayout.WithBackground(layout, photo);
    }
}
