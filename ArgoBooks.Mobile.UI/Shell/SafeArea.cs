using Avalonia;
using Avalonia.Controls;

namespace ArgoBooks.Mobile.UI.Shell;

[Flags]
public enum SafeEdges { None = 0, Left = 1, Top = 2, Right = 4, Bottom = 8, All = Left | Top | Right | Bottom }

/// <summary>The space the status bar, camera cut-out and gesture bar take, passed down the tree so each page pads only the edges it touches.</summary>
public static class SafeArea
{
    public static readonly AttachedProperty<Thickness> InsetsProperty =
        AvaloniaProperty.RegisterAttached<Control, Thickness>("Insets", typeof(SafeArea), inherits: true);

    public static Thickness GetInsets(Control control) => control.GetValue(InsetsProperty);

    public static void SetInsets(Control control, Thickness value) => control.SetValue(InsetsProperty, value);
}

/// <summary>Pads its child by the safe-area insets on the chosen edges, plus any extra padding.</summary>
public class SafeAreaDecorator : Decorator
{
    public static readonly StyledProperty<SafeEdges> EdgesProperty =
        AvaloniaProperty.Register<SafeAreaDecorator, SafeEdges>(nameof(Edges), SafeEdges.All);

    public static readonly StyledProperty<Thickness> ExtraProperty =
        AvaloniaProperty.Register<SafeAreaDecorator, Thickness>(nameof(Extra));

    public SafeEdges Edges
    {
        get => GetValue(EdgesProperty);
        set => SetValue(EdgesProperty, value);
    }

    public Thickness Extra
    {
        get => GetValue(ExtraProperty);
        set => SetValue(ExtraProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == SafeArea.InsetsProperty || change.Property == EdgesProperty || change.Property == ExtraProperty)
        {
            var insets = SafeArea.GetInsets(this);
            var edges = Edges;
            var extra = Extra;
            Padding = new Thickness(
                (edges.HasFlag(SafeEdges.Left) ? insets.Left : 0) + extra.Left,
                (edges.HasFlag(SafeEdges.Top) ? insets.Top : 0) + extra.Top,
                (edges.HasFlag(SafeEdges.Right) ? insets.Right : 0) + extra.Right,
                (edges.HasFlag(SafeEdges.Bottom) ? insets.Bottom : 0) + extra.Bottom);
        }
    }
}
