using System.Windows.Input;
using ArgoBooks.Mobile.UI.Controls;
using ArgoBooks.Mobile.UI.Features.Capture.Reading;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using ArgoBooks.Mobile.UI.Localization;

namespace ArgoBooks.Mobile.UI.Features.Capture.Photos;

/// <summary>The receipt's pages, one at a time: swipe between them, tap to open them full screen.</summary>
public sealed class ReceiptPhotos : Grid
{
    public const int DisplayWidth = 1080;

    public static readonly StyledProperty<IReadOnlyList<string>?> FilesProperty =
        AvaloniaProperty.Register<ReceiptPhotos, IReadOnlyList<string>?>(nameof(Files));

    public static readonly StyledProperty<ICommand?> AddPartCommandProperty =
        AvaloniaProperty.Register<ReceiptPhotos, ICommand?>(nameof(AddPartCommand));

    public static readonly StyledProperty<bool> ShowBarProperty =
        AvaloniaProperty.Register<ReceiptPhotos, bool>(nameof(ShowBar), true);

    private readonly Image _image = new() { Stretch = Stretch.Uniform, Margin = new Thickness(16) };
    private readonly StackPanel _pdf = new() { Spacing = 8, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, IsVisible = false };
    private readonly TextBlock _pdfName = new() { HorizontalAlignment = HorizontalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 240 };
    private readonly TextBlock _pageText = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly StackPanel _dots = new() { Orientation = Orientation.Horizontal, Spacing = 6, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 10) };
    private readonly Button _addPart;
    private readonly Grid _bar;
    private int _page;
    private Point? _pressedAt;

    public ReceiptPhotos()
    {
        RowDefinitions = new RowDefinitions("*,Auto");

        var paper = new Border { CornerRadius = new CornerRadius(16), ClipToBounds = true, Background = Brushes.Transparent };
        paper.Bind(Border.BackgroundProperty, paper.GetResourceObservable("FillSubtleBrush"));
        var stage = new Panel();
        stage.Children.Add(_image);

        var pdfIcon = new IconTile { Icon = Icons.Description, Size = 64, IconSize = 32, Tint = -1, HorizontalAlignment = HorizontalAlignment.Center };
        _pdfName.Classes.Add("body-strong");
        var pdfNote = new TextBlock { Text = "PDF receipt".Translate(), HorizontalAlignment = HorizontalAlignment.Center };
        pdfNote.Classes.Add("caption");
        pdfNote.Classes.Add("secondary");
        _pdf.Children.Add(pdfIcon);
        _pdf.Children.Add(_pdfName);
        _pdf.Children.Add(pdfNote);
        stage.Children.Add(_pdf);
        stage.Children.Add(_dots);

        var zoom = new Border
        {
            Width = 32,
            Height = 32,
            CornerRadius = new CornerRadius(16),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 10, 10, 0),
            Child = new PathIcon { Data = Icons.OpenInNew, Width = 18, Height = 18 }
        };
        zoom.Bind(Border.BackgroundProperty, zoom.GetResourceObservable("SurfaceBrush"));
        zoom.Bind(Border.BoxShadowProperty, zoom.GetResourceObservable("ShadowCard"));
        stage.Children.Add(zoom);
        paper.Child = stage;
        Children.Add(paper);

        _pageText.Classes.Add("caption");
        _pageText.Classes.Add("secondary");
        _addPart = new Button { Content = Strings.AddAnotherPart, Margin = new Thickness(0, 0, -12, 0) };
        _addPart.Bind(Button.ThemeProperty, _addPart.GetResourceObservable("TextButton"));
        ButtonAssist.SetIcon(_addPart, Icons.Add);
        _bar = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), MinHeight = 44 };
        _bar.Children.Add(_pageText);
        Grid.SetColumn(_addPart, 1);
        _bar.Children.Add(_addPart);
        SetRow(_bar, 1);
        Children.Add(_bar);

        paper.PointerPressed += (_, e) => _pressedAt = e.GetPosition(this);
        paper.PointerReleased += (_, e) =>
        {
            if (_pressedAt is not { } start)
                return;
            _pressedAt = null;
            var moved = e.GetPosition(this) - start;
            if (Math.Abs(moved.X) > 40 && Math.Abs(moved.X) > Math.Abs(moved.Y))
                Turn(moved.X < 0 ? 1 : -1);
            else if (Math.Abs(moved.X) < 10 && Math.Abs(moved.Y) < 10 && Files is { Count: > 0 } files)
                MobileApp.Navigator.Open(PhotoViewerPage.Route, new PhotoSet(files, _page));
        };
        Update();
    }

    public IReadOnlyList<string>? Files
    {
        get => GetValue(FilesProperty);
        set => SetValue(FilesProperty, value);
    }

    public ICommand? AddPartCommand
    {
        get => GetValue(AddPartCommandProperty);
        set => SetValue(AddPartCommandProperty, value);
    }

    public bool ShowBar
    {
        get => GetValue(ShowBarProperty);
        set => SetValue(ShowBarProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == FilesProperty)
        {
            _page = 0;
            Update();
        }
        else if (change.Property == AddPartCommandProperty || change.Property == ShowBarProperty)
            Update();
    }

    private void Turn(int by)
    {
        var count = Files?.Count ?? 0;
        var next = Math.Clamp(_page + by, 0, Math.Max(0, count - 1));
        if (next == _page)
            return;
        _page = next;
        Update();
    }

    private void Update()
    {
        var files = Files ?? [];
        var path = files.Count > 0 ? files[Math.Min(_page, files.Count - 1)] : null;
        var pdf = path is not null && ReadingCopy.IsPdf(path);
        _pdf.IsVisible = pdf;
        _image.IsVisible = !pdf;
        _pdfName.Text = pdf ? Path.GetFileName(path) : null;
        _image.Source = path is null || pdf ? null : PhotoLoader.Cached(path, DisplayWidth);
        if (path is not null && !pdf && _image.Source is null)
        {
            var wanted = path;
            _ = PhotoLoader.LoadAsync(path, DisplayWidth).ContinueWith(t =>
            {
                if (t.Result is { } bitmap)
                    Dispatcher.UIThread.Post(() =>
                    {
                        if (Files is { } now && now.Count > _page && now[_page] == wanted)
                            _image.Source = bitmap;
                    });
            }, TaskScheduler.Default);
        }

        _dots.Children.Clear();
        _dots.IsVisible = files.Count > 1;
        for (var i = 0; i < files.Count && files.Count > 1; i++)
        {
            var dot = new Border { Width = i == _page ? 16 : 6, Height = 6, CornerRadius = new CornerRadius(3) };
            dot.Bind(Border.BackgroundProperty, dot.GetResourceObservable(i == _page ? "PrimaryBrush" : "BorderStrongBrush"));
            _dots.Children.Add(dot);
        }

        _pageText.Text = files.Count > 1 ? "Page {0} of {1}".TranslateFormat(_page + 1, files.Count) : pdf ? "1 file".Translate() : "1 page".Translate();
        _addPart.Command = AddPartCommand;
        _addPart.IsVisible = AddPartCommand is not null && !pdf;
        _bar.IsVisible = ShowBar;
    }
}

/// <summary>The pages handed to the full-screen viewer and the one to start on.</summary>
public sealed record PhotoSet(IReadOnlyList<string> Files, int Index);
