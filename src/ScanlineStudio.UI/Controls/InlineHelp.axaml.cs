using Avalonia;
using Avalonia.Controls;

namespace ScanlineStudio.UI.Controls;

public partial class InlineHelp : UserControl
{
    public static readonly StyledProperty<string> TopicProperty =
        AvaloniaProperty.Register<InlineHelp, string>(nameof(Topic), string.Empty);
    public static readonly StyledProperty<string> ExplanationProperty =
        AvaloniaProperty.Register<InlineHelp, string>(nameof(Explanation), string.Empty);

    public string Topic
    {
        get => GetValue(TopicProperty);
        set => SetValue(TopicProperty, value);
    }

    public string Explanation
    {
        get => GetValue(ExplanationProperty);
        set => SetValue(ExplanationProperty, value);
    }

    public InlineHelp() => InitializeComponent();
}
