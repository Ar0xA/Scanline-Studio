using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.VisualTree;
using ScanlineStudio.UI.ViewModels;

namespace ScanlineStudio.UI.Controls;

/// <summary>One floating popup for all tabs. The anchors are the actual controls, in the
/// overlay's coordinate space. Keep the tab strip and the radio header outside the scrim.</summary>
public partial class TourOverlay : Decorator
{
    private const double Gap = 48;
    private const double Edge = 12;
    public IReadOnlyList<Rect> Highlights => _spots;
    private string? _step;
    private Control[] _anchors = [];
    private int _expected;
    private Rect[] _spots = [];
    private readonly IBrush _shade = new SolidColorBrush(Color.FromArgb(110, 12, 21, 33));
    private readonly Pen _halo = new(Brushes.White, 7);
    private readonly Pen _line = new(new SolidColorBrush(Color.Parse("#0F62A8")), 4);

    public TourOverlay()
    {
        InitializeComponent();
        LayoutUpdated += UpdateTargets;
        // The radio header remains interactive outside the overlay. Listen on the
        // owning window during bubbling so focused editors can consume Escape first.
        TopLevel? owner = null;
        AttachedToVisualTree += (_, _) =>
        {
            owner = TopLevel.GetTopLevel(this);
            if (owner != null) owner.KeyDown += OnOwnerKeyDown;
        };
        DetachedFromVisualTree += (_, _) =>
        {
            if (owner != null) owner.KeyDown -= OnOwnerKeyDown;
            owner = null;
        };
    }

    private void OnOwnerKeyDown(object? sender, KeyEventArgs args)
    {
        if (args.Handled || args.Key != Key.Escape || !IsEffectivelyVisible ||
            DataContext is not GuidedTourViewModel { Active: true } tour) return;
        args.Handled = true;
        tour.EndCommand.Execute(null);
    }

    public void AttachDialog(Window dialog, Button replay, GuidedTourViewModel tour, int route, Func<bool> receiving)
    {
        DataContext = tour;
        replay.Command = tour.ShowCommand;
        replay.IsVisible = true;
        void Sync(object? sender, System.ComponentModel.PropertyChangedEventArgs args) => IsVisible = tour.Active;
        tour.PropertyChanged += Sync;
        IsVisible = tour.Active;
        dialog.Opened += (_, _) =>
        {
            tour.UpdateAvailability();
            if (!tour.Active) _ = tour.VisitAsync(route, receiving);
        };
        dialog.Closed += (_, _) =>
        {
            tour.PropertyChanged -= Sync;
            tour.Leave();
        };
    }

    private void UpdateTargets(object? sender, EventArgs args)
    {
        if (!IsEffectivelyVisible || DataContext is not GuidedTourViewModel { Active: true } tour)
        {
            if (_step != null && DataContext is GuidedTourViewModel previous && TopLevel.GetTopLevel(this) is { } top)
                top.GetVisualDescendants().OfType<Button>()
                    .FirstOrDefault(b => b.Command == previous.ShowCommand && b.IsEffectivelyVisible)?.Focus();
            _step = null;
            _anchors = [];
            _spots = [];
            return;
        }

        if (_step != tour.Target || _anchors.Length != _expected || _anchors.Any(c => !c.IsEffectivelyVisible || !c.IsAttachedToVisualTree()))
        {
            if (TopLevel.GetTopLevel(this) is not { } root) return;
            _step = tour.Target;
            var names = tour.Target.Split(' ');
            _expected = names.Length;
            _anchors = root.GetVisualDescendants().OfType<Control>()
                .Where(c => c.IsEffectivelyVisible && c.Name != null && names.Contains(c.Name, StringComparer.Ordinal))
                .ToArray();
            foreach (var target in _anchors)
            {
                if (target.TransformToVisual(this) is not { } transform ||
                    !new Rect(Bounds.Size).Contains(new Rect(target.Bounds.Size).TransformToAABB(transform)) ||
                    target.GetVisualAncestors().OfType<ScrollViewer>().Any(viewport =>
                        target.TransformToVisual(viewport) is { } relative &&
                        !new Rect(viewport.Bounds.Size).Contains(new Rect(target.Bounds.Size).TransformToAABB(relative))))
                    target.BringIntoView();
            }
            if (!IsKeyboardFocusWithin || tour.First) TourNext.Focus();
        }
        var bounds = new Rect(Bounds.Size);
        var spots = _anchors.Select(c => c.TransformToVisual(this) is { } transform
            ? new Rect(c.Bounds.Size).TransformToAABB(transform).Inflate(4).Intersect(bounds)
            : default).Where(r => r.Width > 0 && r.Height > 0).ToArray();
        if (_spots.SequenceEqual(spots)) return;
        _spots = spots;
        InvalidateArrange();
        InvalidateVisual();
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        PopupCard.Measure(new Size(Math.Min(440, Math.Max(0, availableSize.Width - Edge * 2)), Math.Max(0, availableSize.Height - Edge * 2)));
        return default;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var card = PopupCard.DesiredSize;
        var area = new Rect(finalSize);
        var target = _spots.Length == 0 ? area : _spots.Aggregate((a, b) => a.Union(b));
        double x = target.Center.X - card.Width / 2, y = target.Center.Y - card.Height / 2;
        if (target.Top >= card.Height + Edge + Gap) y = target.Top - Gap - card.Height;
        else if (area.Bottom - target.Bottom >= card.Height + Edge + Gap) y = target.Bottom + Gap;
        else if (target.Left >= card.Width + Gap + Edge) x = target.Left - Gap - card.Width;
        else if (area.Right - target.Right >= card.Width + Gap + Edge) x = target.Right + Gap;
        else y = target.Center.Y > area.Center.Y ? Edge : area.Bottom - card.Height - Edge;
        PopupCard.Arrange(new Rect(Math.Clamp(x, Edge, Math.Max(Edge, area.Right - card.Width - Edge)),
            Math.Clamp(y, Edge, Math.Max(Edge, area.Bottom - card.Height - Edge)), card.Width, card.Height));
        return finalSize;
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        context.DrawRectangle(Brushes.Transparent, null, new Rect(Bounds.Size));
        var mask = new GeometryGroup { FillRule = FillRule.EvenOdd };
        mask.Children.Add(new RectangleGeometry(new Rect(Bounds.Size)));
        foreach (var spot in _spots) mask.Children.Add(new RectangleGeometry(spot));
        context.DrawGeometry(_shade, null, mask);
        foreach (var spot in _spots)
        {
            context.DrawRectangle(null, _halo, spot);
            context.DrawRectangle(null, _line, spot);
            DrawArrow(context, PopupCard.Bounds, spot);
        }
    }

    private void DrawArrow(DrawingContext context, Rect card, Rect spot)
    {
        var vertical = card.Bottom <= spot.Top || card.Top >= spot.Bottom;
        Point start, tip;
        if (vertical)
        {
            var down = card.Bottom <= spot.Top;
            var x = Math.Clamp(spot.Center.X, card.Left + 22, card.Right - 22);
            start = new(x, down ? card.Bottom : card.Top);
            tip = new(Math.Clamp(x, spot.Left, spot.Right), down ? spot.Top - 5 : spot.Bottom + 5);
        }
        else
        {
            var right = card.Right <= spot.Left;
            var y = Math.Clamp(spot.Center.Y, card.Top + 20, card.Bottom - 20);
            start = new(right ? card.Right : card.Left, y);
            tip = new(right ? spot.Left - 5 : spot.Right + 5, Math.Clamp(y, spot.Top, spot.Bottom));
        }
        var delta = (Vector)(tip - start);
        if (delta.Length < 10) return;
        var axis = delta / delta.Length;
        var side = new Vector(-axis.Y, axis.X) * 9;
        var neck = tip - axis * 13;
        foreach (var pen in new[] { _halo, _line })
        {
            context.DrawLine(pen, start, tip);
            context.DrawLine(pen, neck + side, tip);
            context.DrawLine(pen, neck - side, tip);
        }
    }
}
