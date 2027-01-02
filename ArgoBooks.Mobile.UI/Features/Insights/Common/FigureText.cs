using ArgoBooks.Mobile.UI.Formatting;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;

namespace ArgoBooks.Mobile.UI.Features.Insights;

/// <summary>An amount the computer already wrote out, such as a report's "($1,900.88)", shown as it is and hidden while "hide amounts" is on.</summary>
public class FigureText : TextBlock
{
    public static readonly StyledProperty<string?> FigureProperty =
        AvaloniaProperty.Register<FigureText, string?>(nameof(Figure));

    protected override Type StyleKeyOverride => typeof(TextBlock);

    public string? Figure
    {
        get => GetValue(FigureProperty);
        set => SetValue(FigureProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == FigureProperty)
            Refresh();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        DisplaySettings.Current.Changed += OnDisplayChanged;
        Refresh();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        DisplaySettings.Current.Changed -= OnDisplayChanged;
    }

    private void OnDisplayChanged(object? sender, EventArgs e) => Dispatcher.UIThread.Post(Refresh);

    // Words such as "Pending" carry no amount, so they stay readable while amounts are hidden.
    private void Refresh() =>
        Text = Figure is not { } figure ? string.Empty
            : DisplaySettings.Current.HideAmounts && figure.Any(char.IsDigit) ? Money.HiddenText
            : figure;
}
