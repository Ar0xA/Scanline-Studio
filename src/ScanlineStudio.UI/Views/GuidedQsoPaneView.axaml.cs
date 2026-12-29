using Avalonia.Controls;
using Avalonia.Interactivity;
using CommunityToolkit.Mvvm.Input;

namespace ScanlineStudio.UI.Views;

public partial class GuidedQsoPaneView : UserControl
{
    public GuidedQsoPaneView() => InitializeComponent();

    // A navigation button can disappear or become disabled as a result of its command.
    // Wait for the settings write on exit. Never move focus just because the tab opened.
    private async void OnTourNavigation(object? sender, RoutedEventArgs args)
    {
        if (sender is not Button source) return;
        await Task.Yield();
        if (source.Command is IAsyncRelayCommand { ExecutionTask: { } operation }) await operation;
        if (!IsEffectivelyVisible || (source.IsEffectivelyVisible && source.IsEffectivelyEnabled)) return;
        if (GuidedQsoTour.IsEffectivelyVisible) GuidedQsoTour.Focus();
        else if (TourNext.IsEffectivelyVisible) TourNext.Focus();
    }
}
