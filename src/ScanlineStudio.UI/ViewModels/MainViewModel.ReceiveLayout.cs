using System.Text.Json.Serialization;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using ScanlineStudio.Settings;

namespace ScanlineStudio.UI.ViewModels;

[JsonSerializable(typeof(bool))]
internal sealed partial class ReceiveViewJsonContext : JsonSerializerContext;

public partial class MainViewModel
{
    private const string ReceiveViewKey = "SimpleReceive";
    private bool _simpleReceive;
    private bool _receiveViewChanged;

    // Tours can point at advanced controls. Leave the saved layout and plot toggle intact.
    public bool SimpleReceive => _simpleReceive && !Tour.Active;
    public int PictureColumn => SimpleReceive ? 0 : 1;
    public int PictureSpan => SimpleReceive ? 2 : 1;

    private void NotifyReceiveLayout()
    {
        OnPropertyChanged(nameof(SimpleReceive));
        OnPropertyChanged(nameof(PictureColumn));
        OnPropertyChanged(nameof(PictureSpan));
    }

    [RelayCommand]
    private async Task ToggleReceiveViewAsync()
    {
        _receiveViewChanged = true;
        var simple = _simpleReceive = !_simpleReceive;
        NotifyReceiveLayout();
        Log.ReceiveViewChanged(_logger, simple);
        try
        {
            await _settingsStore.UpdateAsync(s => s.WithSection(ReceiveViewKey, simple, ReceiveViewJsonContext.Default.Boolean));
        }
        catch (Exception ex)
        {
            Log.ReceiveViewSaveFailed(_logger, ex);
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "Simple Receive selected: {Simple}")]
        public static partial void ReceiveViewChanged(ILogger logger, bool simple);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Could not remember the Receive view")]
        public static partial void ReceiveViewSaveFailed(ILogger logger, Exception exception);
    }
}
