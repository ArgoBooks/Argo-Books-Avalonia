using ArgoBooks.Mobile.UI.Controls;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;

namespace ArgoBooks.Mobile.UI.Features.Capture.Sheets;

/// <summary>One entry in a picker: a section heading, or a row that returns its value when tapped.</summary>
internal sealed record PickItem(string Title, string? Subtitle = null, string? Avatar = null, Geometry? Icon = null, bool Selected = false,
    object? Value = null, bool IsHeader = false, string? ValueText = null);

/// <summary>A search box over a long list that only builds the rows on screen, for pickers with hundreds of names.</summary>
internal sealed class PickerList : Grid
{
    private readonly Func<string, IReadOnlyList<PickItem>> _items;
    private readonly ItemsControl _list;
    private readonly TextBlock _empty;

    public PickerList(string placeholder, Func<string, IReadOnlyList<PickItem>> items, string emptyText)
    {
        _items = items;
        RowDefinitions = new RowDefinitions("Auto,*");
        var search = SheetKit.SearchBox(placeholder);
        Children.Add(search);

        _list = new ItemsControl
        {
            ItemsPanel = new FuncTemplate<Panel?>(() => new VirtualizingStackPanel()),
            ItemTemplate = new FuncDataTemplate<PickItem>((item, _) => Build(item), supportsRecycling: false)
        };
        _empty = SheetKit.Label(emptyText, "callout secondary");
        _empty.Margin = new Thickness(0, 16);
        _empty.TextAlignment = TextAlignment.Center;
        var body = new Panel();
        body.Children.Add(new ScrollViewer { Content = _list, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled });
        body.Children.Add(_empty);
        SetRow(body, 1);
        Children.Add(body);

        search.TextChanged += (_, _) => Fill(search.Text ?? string.Empty);
        Fill(string.Empty);
    }

    public event EventHandler<object?>? Picked;

    private void Fill(string text)
    {
        var items = _items(text.Trim());
        _list.ItemsSource = items;
        _empty.IsVisible = items.Count == 0;
    }

    private Control Build(PickItem? item)
    {
        if (item is null)
            return new Panel();
        if (item.IsHeader)
        {
            var header = SheetKit.Label(item.Title);
            header.Margin = new Thickness(0, 16, 0, 6);
            return header;
        }
        var row = SheetKit.Row(item.Title, item.Subtitle, item.Icon, item.Selected, item.ValueText, item.Icon is null ? item.Avatar : null);
        if (item.Icon is null && item.Avatar is null)
            row.ShowLeading = false;
        row.Click += (_, _) => Picked?.Invoke(this, item.Value);
        return row;
    }
}
