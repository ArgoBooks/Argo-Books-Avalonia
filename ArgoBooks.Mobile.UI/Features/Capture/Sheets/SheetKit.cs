using ArgoBooks.Mobile.UI.Controls;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace ArgoBooks.Mobile.UI.Features.Capture.Sheets;

/// <summary>Small building blocks the capture sheets share, so every sheet has the same rows, checks and buttons.</summary>
internal static class SheetKit
{
    /// <summary>A row that runs edge to edge inside a sheet's 16 side padding.</summary>
    public static ListRow Row(string title, string? subtitle = null, Geometry? icon = null, bool selected = false, string? value = null, string? avatar = null)
    {
        var row = new ListRow
        {
            Title = title,
            Subtitle = subtitle,
            Icon = icon,
            IconTint = -1,
            ShowLeading = icon is not null || avatar is not null,
            LeadingName = avatar,
            ValueText = value,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Margin = new Thickness(-16, 0)
        };
        row.Classes.Add("compact");
        if (selected)
            row.TrailingContent = Check();
        return row;
    }

    public static PathIcon Check()
    {
        var icon = new PathIcon { Data = Icons.Check, Width = 22, Height = 22 };
        icon.Bind(PathIcon.ForegroundProperty, icon.GetResourceObservable("PrimaryTextBrush"));
        return icon;
    }

    public static TextBlock Label(string text, string classes = "caption semibold secondary")
    {
        var block = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap };
        foreach (var c in classes.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            block.Classes.Add(c);
        return block;
    }

    public static Button Primary(string text, Action click) => Make("PrimaryButton", text, click);

    public static Button Tonal(string text, Action click) => Make("TonalButton", text, click);

    public static Button Outline(string text, Action click) => Make("OutlineButton", text, click);

    public static Button Destructive(string text, Action click) => Make("DestructiveButton", text, click);

    public static Button Text(string text, Action click) => Make("TextButton", text, click);

    public static TextBox SearchBox(string placeholder)
    {
        var box = new TextBox { PlaceholderText = placeholder, Margin = new Thickness(0, 0, 0, 8) };
        box.Classes.Add("search");
        return box;
    }

    private static Button Make(string theme, string text, Action click)
    {
        var button = new Button { Content = text, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center };
        button.Bind(Button.ThemeProperty, button.GetResourceObservable(theme));
        button.Click += (_, _) => click();
        return button;
    }
}
