using ArgoBooks.Mobile.UI.Controls;
using ArgoBooks.Mobile.UI.Navigation;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Transformation;
using Avalonia.Threading;

namespace ArgoBooks.Mobile.UI.Shell;

public sealed class SheetOptions
{
    /// <summary>The heading: title3 for pickers, title2 when <see cref="IsTask"/> is set.</summary>
    public string? Title { get; init; }

    /// <summary>A task sheet (a form or confirmation) gets the larger title.</summary>
    public bool IsTask { get; init; }

    /// <summary>Opens at 90% of the screen instead of fitting its content.</summary>
    public bool FullHeight { get; init; }

    /// <summary>False keeps it open on a tap outside or a drag, for sheets that must be answered.</summary>
    public bool Dismissible { get; init; } = true;

    public bool ShowClose { get; init; }

    /// <summary>False when the content scrolls by itself, such as a long list.</summary>
    public bool ScrollContent { get; init; } = true;
}

/// <summary>Lets a page opened as a sheet route choose its own sheet options.</summary>
public interface ISheetPage
{
    SheetOptions SheetOptions { get; }
}

/// <summary>Bottom sheets over a dim backdrop; close by dragging down, tapping outside or back. Reach it through MobileApp.Sheets.</summary>
public sealed class SheetHost : Panel
{
    private readonly List<Entry> _open = [];

    public SheetHost()
    {
        IsHitTestVisible = false;
        SizeChanged += (_, _) =>
        {
            foreach (var entry in _open)
                entry.Fit(Bounds.Height);
        };
    }

    public bool IsOpen => _open.Count > 0;

    /// <summary>Shows content in a sheet and completes with what <see cref="Close"/> was given, or null when dismissed.</summary>
    public Task<object?> ShowAsync(Control content, SheetOptions? options = null)
    {
        var entry = new Entry(this, content, options ?? new SheetOptions());
        _open.Add(entry);
        Children.Add(entry.Root);
        IsHitTestVisible = true;
        entry.Fit(Bounds.Height);
        entry.Open();
        return entry.Result.Task;
    }

    /// <summary>Closes the sheet on top with a result.</summary>
    public void Close(object? result = null) => CloseTop(result, fromBack: false);

    public void CloseAll()
    {
        foreach (var entry in _open.ToList())
            entry.Dismiss(null, animate: false);
    }

    internal void CloseTop(object? result, bool fromBack)
    {
        if (_open.Count == 0)
            return;
        var top = _open[^1];
        if (fromBack && !top.Options.Dismissible)
            return;
        top.Dismiss(result, animate: true);
    }

    private void Remove(Entry entry)
    {
        _open.Remove(entry);
        Children.Remove(entry.Root);
        IsHitTestVisible = _open.Count > 0;
    }

    private sealed class Entry
    {
        private readonly SheetHost _host;
        private readonly Border _scrim;
        private readonly Border _sheet;
        private bool _closing;
        private Point? _dragStart;
        private double _dragOffset;
        private DateTime _dragStartedAt;

        public Entry(SheetHost host, Control content, SheetOptions options)
        {
            _host = host;
            Options = options;
            Content = content;

            _scrim = new Border();
            _scrim.Bind(Border.BackgroundProperty, host.GetResourceObservable("ScrimBrush"));
            _scrim.PointerPressed += (_, e) =>
            {
                if (Options.Dismissible)
                    Dismiss(null, animate: true);
                e.Handled = true;
            };

            var handle = new Border
            {
                Width = 36,
                Height = 4,
                CornerRadius = new CornerRadius(2),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, 8, 0, 0)
            };
            handle.Bind(Border.BackgroundProperty, host.GetResourceObservable("BorderStrongBrush"));

            var header = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Background = Brushes.Transparent };
            var headerPanel = new Panel { Background = Brushes.Transparent, MinHeight = 24 };
            headerPanel.Children.Add(handle);
            if (options.Title is not null || options.ShowClose)
            {
                var title = new TextBlock
                {
                    Text = options.Title,
                    Classes = { options.IsTask ? "title2" : "title3" },
                    VerticalAlignment = VerticalAlignment.Center,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    Margin = new Thickness(16, 0, 8, 0)
                };
                header.Children.Add(title);
                if (options.ShowClose)
                {
                    var close = new Button { Margin = new Thickness(0, 0, 4, 0) };
                    close.Classes.Add("icon");
                    close.Bind(Button.ThemeProperty, host.GetResourceObservable("IconButton"));
                    ButtonAssist.SetIcon(close, Icons.Close);
                    close.Click += (_, _) => Dismiss(null, animate: true);
                    Grid.SetColumn(close, 1);
                    header.Children.Add(close);
                }
                header.Margin = new Thickness(0, 20, 0, 4);
                header.MinHeight = 48;
                headerPanel.Children.Add(header);
            }
            headerPanel.PointerPressed += OnDragStart;
            headerPanel.PointerMoved += OnDragMove;
            headerPanel.PointerReleased += OnDragEnd;
            headerPanel.PointerCaptureLost += (_, _) => EndDrag(0);

            Control body = options.ScrollContent
                ? new ScrollViewer { Content = content, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled }
                : content;
            var bodyHost = new SafeAreaDecorator { Edges = SafeEdges.Bottom, Extra = new Thickness(16, 8, 16, 16), Child = body };

            var dock = new DockPanel();
            DockPanel.SetDock(headerPanel, Dock.Top);
            dock.Children.Add(headerPanel);
            dock.Children.Add(bodyHost);

            _sheet = new Border
            {
                VerticalAlignment = VerticalAlignment.Bottom,
                CornerRadius = new CornerRadius(24, 24, 0, 0),
                ClipToBounds = false,
                Child = dock
            };
            _sheet.Bind(Border.BackgroundProperty, host.GetResourceObservable("SurfaceRaisedBrush"));
            _sheet.Bind(Border.BoxShadowProperty, host.GetResourceObservable("ShadowSheet"));

            Root = new Panel();
            Root.Children.Add(_scrim);
            Root.Children.Add(_sheet);
        }

        public SheetOptions Options { get; }

        public Control Content { get; }

        public Panel Root { get; }

        public TaskCompletionSource<object?> Result { get; } = new();

        public void Fit(double hostHeight)
        {
            if (hostHeight <= 0)
                return;
            _sheet.MaxHeight = hostHeight * 0.9;
            if (Options.FullHeight)
                _sheet.Height = hostHeight * 0.9;
        }

        public void Open()
        {
            if (!Motion.Enabled)
                return;
            _scrim.Opacity = 0;
            _sheet.RenderTransform = TransformOperations.Parse("translateY(2000px)");
            _sheet.Loaded += OnLoaded;
        }

        private void OnLoaded(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
        {
            _sheet.Loaded -= OnLoaded;
            _sheet.RenderTransform = Translate(_sheet.Bounds.Height);
            _sheet.Transitions = [new TransformOperationsTransition { Property = Visual.RenderTransformProperty, Duration = Motion.Medium, Easing = Motion.Decelerate }];
            _scrim.Transitions = [new DoubleTransition { Property = Visual.OpacityProperty, Duration = Motion.Exit, Easing = Motion.Standard }];
            Dispatcher.UIThread.Post(() =>
            {
                _sheet.RenderTransform = Translate(0);
                _scrim.Opacity = 1;
                // Long lists build only the rows they can see, and they last looked while the sheet was still below the screen.
                DispatcherTimer.RunOnce(() => _sheet.InvalidateMeasure(), Motion.Medium + TimeSpan.FromMilliseconds(50));
            }, DispatcherPriority.Render);
        }

        public void Dismiss(object? result, bool animate)
        {
            if (_closing)
                return;
            _closing = true;
            Result.TrySetResult(result);
            if (!animate || !Motion.Enabled)
            {
                _host.Remove(this);
                return;
            }
            _sheet.Transitions = [new TransformOperationsTransition { Property = Visual.RenderTransformProperty, Duration = Motion.Exit, Easing = Motion.Accelerate }];
            _sheet.RenderTransform = Translate(_sheet.Bounds.Height + 24);
            _scrim.Opacity = 0;
            DispatcherTimer.RunOnce(() => _host.Remove(this), Motion.Exit);
        }

        private static ITransform Translate(double y) => TransformOperations.Parse($"translateY({y.ToString(System.Globalization.CultureInfo.InvariantCulture)}px)");

        private void OnDragStart(object? sender, PointerPressedEventArgs e)
        {
            if (!Options.Dismissible)
                return;
            _dragStart = e.GetPosition(_host);
            _dragStartedAt = DateTime.UtcNow;
            _dragOffset = 0;
            _sheet.Transitions = null;
            e.Pointer.Capture(sender as IInputElement);
        }

        private void OnDragMove(object? sender, PointerEventArgs e)
        {
            if (_dragStart is not { } start)
                return;
            _dragOffset = Math.Max(0, e.GetPosition(_host).Y - start.Y);
            _sheet.RenderTransform = Translate(_dragOffset);
        }

        private void OnDragEnd(object? sender, PointerReleasedEventArgs e)
        {
            if (_dragStart is null)
                return;
            var seconds = Math.Max(0.016, (DateTime.UtcNow - _dragStartedAt).TotalSeconds);
            EndDrag(_dragOffset / seconds);
            e.Pointer.Capture(null);
        }

        private void EndDrag(double velocity)
        {
            if (_dragStart is null)
                return;
            _dragStart = null;
            if (_dragOffset > _sheet.Bounds.Height / 4 || velocity > 900)
            {
                Dismiss(null, animate: true);
                return;
            }
            if (Motion.Enabled)
                _sheet.Transitions = [new TransformOperationsTransition { Property = Visual.RenderTransformProperty, Duration = Motion.Medium, Easing = Motion.Decelerate }];
            _sheet.RenderTransform = Translate(0);
        }
    }
}
