using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml.Templates;
using Avalonia.Metadata;

namespace ArgoBooks.Controls;

/// <summary>
/// Builds its content the first time it is shown and keeps it afterwards, so a tab nobody opens costs nothing.
/// </summary>
public class LazyContent : Control
{
    /// <summary>Raised when the content is built, so code that decorates the page can reach the new controls.</summary>
    public static readonly RoutedEvent<RoutedEventArgs> RealizedEvent =
        RoutedEvent.Register<LazyContent, RoutedEventArgs>(nameof(Realized), RoutingStrategies.Bubble);

    private Control? _child;

    public event EventHandler<RoutedEventArgs>? Realized
    {
        add => AddHandler(RealizedEvent, value);
        remove => RemoveHandler(RealizedEvent, value);
    }

    /// <summary>The markup to build on first show.</summary>
    [Content]
    [TemplateContent]
    public object? Content { get; set; }

    protected override Size MeasureOverride(Size availableSize)
    {
        // A hidden control is never measured, so the first measure is the first time this is on screen.
        if (_child == null && TemplateContent.Load(Content)?.Result is { } child)
        {
            _child = child;
            LogicalChildren.Add(child);
            VisualChildren.Add(child);
            RaiseEvent(new RoutedEventArgs(RealizedEvent));
        }

        if (_child == null)
            return default;

        _child.Measure(availableSize);
        return _child.DesiredSize;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        _child?.Arrange(new Rect(finalSize));
        return finalSize;
    }
}
