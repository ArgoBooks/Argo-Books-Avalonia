using ArgoBooks.Mobile.UI.Controls;
using ArgoBooks.Mobile.UI.Features.Capture.Reading;
using ArgoBooks.Mobile.UI.Navigation;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.GestureRecognizers;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using ArgoBooks.Mobile.UI.Localization;

namespace ArgoBooks.Mobile.UI.Features.Capture.Photos;

/// <summary>A receipt page full screen: pinch or double-tap to zoom, swipe for the next page.</summary>
public sealed class PhotoViewerPage : DetailPage
{
    public const string Route = "capture/photos";
    private const double MaxZoom = 4;

    private readonly IReadOnlyList<string> _files;
    private readonly Image _image = new() { Stretch = Stretch.Uniform };
    private readonly LayoutTransformControl _zoomHost;
    private readonly ScrollViewer _scroller;
    private int _index;
    private double _zoom = 1;
    private double _pinchStart = 1;
    private DateTime _lastTap;

    public PhotoViewerPage(PhotoSet set)
    {
        _files = set.Files;
        _index = Math.Clamp(set.Index, 0, Math.Max(0, set.Files.Count - 1));
        ShowClose = true;
        // The viewer opens on top of a receipt being checked, so closing it must leave that screen open.
        BackCommand = new CommunityToolkit.Mvvm.Input.RelayCommand(() => MobileApp.Navigator.Back());
        ScrollContent = false;

        _zoomHost = new LayoutTransformControl { Child = _image };
        _scroller = new ScrollViewer
        {
            Content = _zoomHost,
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto
        };
        _scroller.GestureRecognizers.Add(new PinchGestureRecognizer());
        _scroller.AddHandler(InputElement.PinchEvent, (_, e) =>
        {
            SetZoom(_pinchStart * e.Scale);
            e.Handled = true;
        });
        _scroller.AddHandler(InputElement.PinchEndedEvent, (_, _) => _pinchStart = _zoom);
        _scroller.SizeChanged += (_, _) => Fit();
        _scroller.PointerReleased += (_, _) =>
        {
            var now = DateTime.UtcNow;
            if (now - _lastTap < TimeSpan.FromMilliseconds(300))
            {
                SetZoom(_zoom > 1.01 ? 1 : 2.5);
                _pinchStart = _zoom;
            }
            _lastTap = now;
        };

        var pdf = new EmptyState { Icon = Icons.Description, Title = "PDF receipt".Translate(), Message = "Open it on your computer to see every page.".Translate(), IsVisible = false };
        var stage = new Panel { Children = { _scroller, pdf } };

        var previous = Arrow(Icons.ChevronLeft, -1);
        var next = Arrow(Icons.ChevronRight, 1);
        Actions = new StackPanel { Orientation = Orientation.Horizontal, Children = { previous, next }, IsVisible = _files.Count > 1 };
        Content = stage;

        void Show()
        {
            Title = _files.Count > 1 ? "Page {0} of {1}".TranslateFormat(_index + 1, _files.Count) : "Receipt".Translate();
            var path = _files.Count > 0 ? _files[_index] : null;
            var isPdf = path is not null && ReadingCopy.IsPdf(path);
            pdf.IsVisible = isPdf;
            _scroller.IsVisible = !isPdf;
            previous.IsEnabled = _index > 0;
            next.IsEnabled = _index < _files.Count - 1;
            SetZoom(1);
            _pinchStart = 1;
            _image.Source = path is null || isPdf ? null : PhotoLoader.Cached(path, 2160) ?? PhotoLoader.Cached(path, ReceiptPhotos.DisplayWidth);
            if (path is not null && !isPdf)
            {
                var wanted = _index;
                _ = PhotoLoader.LoadAsync(path, 2160).ContinueWith(t =>
                {
                    if (t.Result is { } bitmap)
                        Dispatcher.UIThread.Post(() =>
                        {
                            if (_index == wanted)
                                _image.Source = bitmap;
                        });
                }, TaskScheduler.Default);
            }
        }

        _show = Show;
        Show();
    }

    private readonly Action _show;

    public static Control Create(RouteRequest request) =>
        new PhotoViewerPage(request.GetParameter<PhotoSet>() ?? new PhotoSet([], 0));

    private Button Arrow(Geometry icon, int by)
    {
        var button = new Button();
        button.Bind(ThemeProperty, button.GetResourceObservable("IconButton"));
        ButtonAssist.SetIcon(button, icon);
        button.Click += (_, _) =>
        {
            _index = Math.Clamp(_index + by, 0, Math.Max(0, _files.Count - 1));
            _show();
        };
        return button;
    }

    private void Fit()
    {
        _image.Width = Math.Max(1, _scroller.Bounds.Width);
        _image.Height = Math.Max(1, _scroller.Bounds.Height);
    }

    private void SetZoom(double zoom)
    {
        _zoom = Math.Clamp(zoom, 1, MaxZoom);
        _zoomHost.LayoutTransform = new ScaleTransform(_zoom, _zoom);
    }
}
