using Avalonia.Controls;
using Avalonia.Threading;
using ScanlineStudio.UI.ViewModels;

namespace ScanlineStudio.UI.Views;

public partial class ScoreboardWindow : Window
{
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(5) };

    public ScoreboardWindow()
    {
        InitializeComponent();
        _timer.Tick += (_, _) =>
        {
            if (DataContext is ScoreboardViewModel vm && vm.RefreshCommand.CanExecute(null))
                vm.RefreshCommand.Execute(null);
        };
        Opened += (_, _) => _timer.Start();
        Closed += (_, _) =>
        {
            _timer.Stop();
            (DataContext as ScoreboardViewModel)?.Close();
        };
    }
}
