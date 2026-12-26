using System.Globalization;
using ArgoBooks.Mobile.UI.Platform;
using ArgoBooks.Mobile.UI.Shell;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace ArgoBooks.Mobile.UI.Controls;

/// <summary>One choice in a sheet of radio rows; Detail sits on the right, such as a count.</summary>
public sealed record Choice(string Key, string Title, string? Subtitle = null, string? Detail = null);

/// <summary>A sheet of radio rows, such as a period, a car or a category; it closes with the picked key.</summary>
public sealed class ChoiceSheet : StackPanel
{
    public ChoiceSheet(IReadOnlyList<Choice> choices, string? selectedKey)
    {
        ArgumentNullException.ThrowIfNull(choices);
        Margin = new Thickness(-16, 0, -16, 0);
        foreach (var choice in choices)
            Children.Add(Row(choice, string.Equals(choice.Key, selectedKey, StringComparison.Ordinal)));
    }

    /// <summary>Shows the choices and returns the picked key, or null when the sheet was dismissed.</summary>
    public static async Task<string?> PickAsync(string title, IReadOnlyList<Choice> choices, string? selectedKey)
    {
        if (!MobileApp.HasRoot)
            return null;
        var picked = await MobileApp.Sheets.ShowAsync(new ChoiceSheet(choices, selectedKey), new SheetOptions { Title = title });
        return picked as string;
    }

    /// <summary>The same for a plain list of words; returns the picked position, or null.</summary>
    public static async Task<int?> PickIndexAsync(string title, IReadOnlyList<string> choices, int selected)
    {
        var keys = choices.Select((text, i) => new Choice(i.ToString(CultureInfo.InvariantCulture), text)).ToList();
        var picked = await PickAsync(title, keys, selected.ToString(CultureInfo.InvariantCulture));
        return picked is null ? null : int.Parse(picked, CultureInfo.InvariantCulture);
    }

    private Button Row(Choice choice, bool selected)
    {
        var mark = new RadioMark { IsChecked = selected, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 16, 0) };
        var texts = new StackPanel { Spacing = 1, VerticalAlignment = VerticalAlignment.Center };
        texts.Children.Add(new TextBlock { Text = choice.Title, Classes = { "body" }, TextTrimming = TextTrimming.CharacterEllipsis, MaxLines = 1 });
        if (!string.IsNullOrEmpty(choice.Subtitle))
            texts.Children.Add(new TextBlock { Text = choice.Subtitle, Classes = { "callout", "secondary" }, TextTrimming = TextTrimming.CharacterEllipsis, MaxLines = 1 });
        Grid.SetColumn(texts, 1);
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), Margin = new Thickness(16, 6), MinHeight = 40 };
        grid.Children.Add(mark);
        grid.Children.Add(texts);
        if (!string.IsNullOrEmpty(choice.Detail))
        {
            var detail = new TextBlock { Text = choice.Detail, Classes = { "callout", "secondary", "tnum" }, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
            Grid.SetColumn(detail, 2);
            grid.Children.Add(detail);
        }
        var button = new Button { Content = grid, HorizontalAlignment = HorizontalAlignment.Stretch, MinHeight = 52 };
        button.Bind(ThemeProperty, this.GetResourceObservable("PlainButton"));
        button.Click += (_, _) =>
        {
            MobileApp.Haptic(HapticKind.Tick);
            MobileApp.Sheets.Close(choice.Key);
        };
        return button;
    }
}

/// <summary>A drawn radio circle: an outline when off, a ring and a dot in the brand colour when on.</summary>
public sealed class RadioMark : Control
{
    public static readonly StyledProperty<bool> IsCheckedProperty =
        AvaloniaProperty.Register<RadioMark, bool>(nameof(IsChecked));

    static RadioMark()
    {
        AffectsRender<RadioMark>(IsCheckedProperty);
    }

    public RadioMark()
    {
        Width = 22;
        Height = 22;
        ActualThemeVariantChanged += (_, _) => InvalidateVisual();
    }

    public bool IsChecked
    {
        get => GetValue(IsCheckedProperty);
        set => SetValue(IsCheckedProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        var center = new Point(Bounds.Width / 2, Bounds.Height / 2);
        var radius = Math.Min(Bounds.Width, Bounds.Height) / 2 - 1;
        var ring = ThemeBrushes.Get(this, IsChecked ? "PrimaryTextBrush" : "BorderStrongBrush");
        context.DrawEllipse(null, new Pen(ring, 2), center, radius, radius);
        if (IsChecked)
            context.DrawEllipse(ring, null, center, radius - 5, radius - 5);
    }
}
