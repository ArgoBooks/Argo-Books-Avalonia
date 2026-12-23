using ArgoBooks.Mobile.UI.Controls;
using ArgoBooks.Mobile.UI.Features.Capture.Photos;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;

namespace ArgoBooks.Mobile.UI.Features.Capture.Drafts;

/// <summary>Receipts to finish: tap one to carry on, or discard it.</summary>
public sealed class DraftsPage : DetailPage
{
    private readonly DraftsViewModel _model;
    private readonly Control _list;
    private readonly EmptyState _empty;
    private readonly TextBlock _count;

    public DraftsPage(DraftsViewModel model)
    {
        _model = model;
        DataContext = model;
        Title = Strings.Drafts;
        ScrollContent = false;

        _count = new TextBlock { Margin = new Thickness(16, 8, 16, 8) };
        _count.Classes.Add("caption");
        _count.Classes.Add("secondary");

        var items = new ItemsControl
        {
            ItemsSource = model.Rows,
            ItemsPanel = new FuncTemplate<Panel?>(() => new VirtualizingStackPanel()),
            ItemTemplate = new FuncDataTemplate<DraftRow>((row, _) => Row(row), supportsRecycling: false)
        };
        var card = new Border { Margin = new Thickness(16, 0, 16, 24), Padding = new Thickness(0, 4), Child = items, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top };
        card.Classes.Add("card");

        var dock = new DockPanel();
        DockPanel.SetDock(_count, Dock.Top);
        dock.Children.Add(_count);
        dock.Children.Add(new ScrollViewer { Content = card, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden });
        _list = dock;

        _empty = new EmptyState
        {
            Icon = Icons.ReceiptLong,
            Title = Strings.DraftsEmptyTitle,
            Message = Strings.DraftsEmptyText,
            ActionText = Strings.ScanReceipt,
            Command = model.ScanCommand,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(24, 0)
        };

        var host = new Panel();
        host.Children.Add(_list);
        host.Children.Add(_empty);
        Content = host;

        model.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(DraftsViewModel.IsEmpty) or nameof(DraftsViewModel.CountText))
                Refresh();
        };
        Refresh();
    }

    private void Refresh()
    {
        _list.IsVisible = !_model.IsEmpty;
        _empty.IsVisible = _model.IsEmpty;
        _count.Text = $"{_model.CountText} \u00b7 {Strings.OldestFirst}";
    }

    private Control Row(DraftRow? row)
    {
        if (row is null)
            return new Panel();
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), MinHeight = 80 };

        var open = new Button { Command = _model.OpenCommand, CommandParameter = row, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch };
        open.Bind(ThemeProperty, open.GetResourceObservable("PlainButton"));
        var inner = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), Margin = new Thickness(16, 8, 4, 8) };
        inner.Children.Add(Thumbnail(row));

        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 8, 0), Spacing = 2 };
        var title = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis, MaxLines = 1 };
        title.Classes.Add("body-strong");
        var subtitle = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis, MaxLines = 1 };
        subtitle.Classes.Add("caption");
        subtitle.Classes.Add("secondary");
        text.Children.Add(title);
        text.Children.Add(subtitle);
        Grid.SetColumn(text, 1);
        inner.Children.Add(text);

        var amount = new TextBlock { VerticalAlignment = VerticalAlignment.Center };
        amount.Classes.Add("body");
        amount.Classes.Add("tnum");
        void Show()
        {
            title.Text = row.Title;
            subtitle.Text = row.Subtitle;
            amount.Text = row.AmountText;
        }
        Show();
        row.PropertyChanged += (_, _) => Show();
        Grid.SetColumn(amount, 2);
        inner.Children.Add(amount);
        open.Content = inner;
        grid.Children.Add(open);

        var discard = new Button { Command = _model.DiscardCommand, CommandParameter = row, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 4, 0) };
        discard.Bind(ThemeProperty, discard.GetResourceObservable("IconButton"));
        ButtonAssist.SetIcon(discard, Icons.DeleteOutline);
        ToolTip.SetTip(discard, Strings.Discard);
        Grid.SetColumn(discard, 1);
        grid.Children.Add(discard);
        return grid;
    }

    private static Control Thumbnail(DraftRow row)
    {
        var tile = new Border { Width = 48, Height = 64, CornerRadius = new CornerRadius(6), ClipToBounds = true, BorderThickness = new Thickness(1) };
        tile.Bind(Border.BackgroundProperty, tile.GetResourceObservable("FillSubtleBrush"));
        tile.Bind(Border.BorderBrushProperty, tile.GetResourceObservable("DividerBrush"));
        if (row.Thumbnail is not { } file || row.IsPdf)
        {
            var icon = new PathIcon { Data = row.IsPdf ? Icons.Description : Icons.Receipt, Width = 22, Height = 22 };
            icon.Bind(PathIcon.ForegroundProperty, icon.GetResourceObservable("TextSecondaryBrush"));
            tile.Child = icon;
            return tile;
        }
        var image = new Image { Stretch = Stretch.UniformToFill, Source = PhotoLoader.Cached(file, 160) };
        if (image.Source is null)
        {
            _ = PhotoLoader.LoadAsync(file, 160).ContinueWith(t =>
            {
                if (t.Result is { } bitmap)
                    Avalonia.Threading.Dispatcher.UIThread.Post(() => image.Source = bitmap);
            }, TaskScheduler.Default);
        }
        tile.Child = image;
        return tile;
    }
}
