using Avalonia;
using Avalonia.Controls;
using ScanlineStudio.UI.ViewModels;

namespace ScanlineStudio.UI.Views;

public partial class ToneGeneratorWindowView : Window
{
    public ToneGeneratorWindowView()
    {
        InitializeComponent();

        // A Tune tone left running (PTT keyed) must not outlive this dialog -- same reasoning as
        // OptionsWindowView.axaml.cs's own StopTuneIfActive wiring, for every close path (the
        // window's own Close button and the title-bar X alike).
        DataContextChanged += (_, _) =>
        {
            if (DataContext is RadioStatusViewModel vm)
            {
                Closed += (_, _) => vm.StopTuneIfActive();
            }
        };
    }

    public void AttachTour(GuidedTourViewModel tour, Func<bool> receiving)
    {
        ToneTour.DataContext = tour;
        ReplayCalibration.Command = tour.ShowCommand;
        ReplayCalibration.IsVisible = true;
        // Leave enough room for the card below the fields, even with large text.
        Width = 520;
        Height = 290;
        void Sync(object? sender, System.ComponentModel.PropertyChangedEventArgs? args)
        {
            ToneTour.IsVisible = tour.Active;
            var height = tour.Active ? 490 : 290;
            if (Height == height) return;
            if (IsVisible && Screens.ScreenFromWindow(this) is { } screen)
            {
                // Keep the popup centered when a reminder appears after the dialog is open.
                var work = screen.WorkingArea;
                var frame = (FrameSize?.Height ?? Bounds.Height) - Bounds.Height;
                var bottom = work.Bottom - (int)Math.Ceiling((height + frame) * screen.Scaling);
                var y = Position.Y + (int)Math.Round((Height - height) * screen.Scaling / 2);
                Position = new PixelPoint(Position.X, Math.Clamp(y, work.Y, Math.Max(work.Y, bottom)));
            }
            Height = height;
        }
        tour.PropertyChanged += Sync;
        Sync(null, null);
        Opened += (_, _) =>
        {
            tour.UpdateAvailability();
            if (!tour.Active) _ = tour.VisitAsync(GuidedTourViewModel.Calibration, receiving);
        };
        Closed += (_, _) =>
        {
            tour.PropertyChanged -= Sync;
            tour.Leave();
        };
    }

    private void CloseButton_OnClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e) => Close();
}
