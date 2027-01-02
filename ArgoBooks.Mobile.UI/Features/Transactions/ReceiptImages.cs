using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;

namespace ArgoBooks.Mobile.UI.Features.Transactions;

/// <summary>Reads photos off the UI thread at a bounded width, so a 12 megapixel receipt never sits in memory at full size.</summary>
public static class ReceiptPhotos
{
    /// <summary>The screenshot tool turns this on so a picture is taken with the photos already drawn.</summary>
    internal static bool LoadAtOnce { get; set; }

    public static bool IsImage(string path) =>
        Path.GetExtension(path).ToLowerInvariant() is ".jpg" or ".jpeg" or ".png" or ".webp" or ".bmp" or ".gif" or ".heic";

    public static async Task<Bitmap?> LoadAsync(string? path, int width)
    {
        if (string.IsNullOrEmpty(path) || !IsImage(path) || !File.Exists(path))
            return null;
        if (LoadAtOnce)
            return Decode(path, width);
        return await Task.Run(() => Decode(path, width));
    }

    private static Bitmap? Decode(string path, int width)
    {
        try
        {
            using var stream = File.OpenRead(path);
            return Bitmap.DecodeToWidth(stream, width, BitmapInterpolationMode.HighQuality);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException or NotSupportedException)
        {
            return null;
        }
    }
}

/// <summary>A receipt photo at full width, at most MaxImageHeight tall and cut at the bottom, with rounded corners.</summary>
public sealed class ReceiptImage : Control
{
    public static readonly StyledProperty<string?> SourceProperty =
        AvaloniaProperty.Register<ReceiptImage, string?>(nameof(Source));

    public static readonly StyledProperty<double> MaxImageHeightProperty =
        AvaloniaProperty.Register<ReceiptImage, double>(nameof(MaxImageHeight), 280);

    public static readonly StyledProperty<double> CornerRadiusProperty =
        AvaloniaProperty.Register<ReceiptImage, double>(nameof(CornerRadius), 12);

    public static readonly StyledProperty<IBrush?> PlaceholderProperty =
        AvaloniaProperty.Register<ReceiptImage, IBrush?>(nameof(Placeholder));

    public static readonly StyledProperty<int> DecodeWidthProperty =
        AvaloniaProperty.Register<ReceiptImage, int>(nameof(DecodeWidth), 960);

    /// <summary>A hairline round the photo, so a white scan doesn't melt into a white card.</summary>
    public static readonly StyledProperty<IBrush?> OutlineProperty =
        AvaloniaProperty.Register<ReceiptImage, IBrush?>(nameof(Outline));

    private Bitmap? _bitmap;
    private int _loads;

    static ReceiptImage()
    {
        AffectsMeasure<ReceiptImage>(MaxImageHeightProperty);
        AffectsRender<ReceiptImage>(CornerRadiusProperty, PlaceholderProperty, OutlineProperty);
    }

    public string? Source
    {
        get => GetValue(SourceProperty);
        set => SetValue(SourceProperty, value);
    }

    public double MaxImageHeight
    {
        get => GetValue(MaxImageHeightProperty);
        set => SetValue(MaxImageHeightProperty, value);
    }

    public double CornerRadius
    {
        get => GetValue(CornerRadiusProperty);
        set => SetValue(CornerRadiusProperty, value);
    }

    public IBrush? Placeholder
    {
        get => GetValue(PlaceholderProperty);
        set => SetValue(PlaceholderProperty, value);
    }

    public int DecodeWidth
    {
        get => GetValue(DecodeWidthProperty);
        set => SetValue(DecodeWidthProperty, value);
    }

    public IBrush? Outline
    {
        get => GetValue(OutlineProperty);
        set => SetValue(OutlineProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == SourceProperty && VisualRoot is not null)
            Load();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Load();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _loads++;
        _bitmap?.Dispose();
        _bitmap = null;
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var width = double.IsInfinity(availableSize.Width) ? 320 : availableSize.Width;
        var height = _bitmap is { } b && b.Size.Width > 0 ? width * b.Size.Height / b.Size.Width : MaxImageHeight;
        return new Size(width, Math.Min(height, MaxImageHeight));
    }

    public override void Render(DrawingContext context)
    {
        var bounds = new Rect(Bounds.Size);
        var clip = new RoundedRect(bounds, CornerRadius);
        using (context.PushClip(clip))
        {
            if (Placeholder is { } fill)
                context.FillRectangle(fill, bounds);
            if (_bitmap is { } bitmap && bitmap.Size.Width > 0)
            {
                // Full width, top first: the shop's name and date sit at the top of a receipt.
                var scale = bounds.Width / bitmap.Size.Width;
                var shown = Math.Min(bitmap.Size.Height, bounds.Height / scale);
                context.DrawImage(bitmap, new Rect(0, 0, bitmap.Size.Width, shown), new Rect(0, 0, bounds.Width, shown * scale));
            }
        }
        if (Outline is { } outline)
            context.DrawRectangle(null, new Pen(outline, 1), new RoundedRect(bounds.Deflate(0.5), CornerRadius));
    }

    private async void Load()
    {
        var load = ++_loads;
        var bitmap = await ReceiptPhotos.LoadAsync(Source, DecodeWidth);
        if (load != _loads || VisualRoot is null)
        {
            bitmap?.Dispose();
            return;
        }
        _bitmap?.Dispose();
        _bitmap = bitmap;
        InvalidateMeasure();
        InvalidateVisual();
    }
}

/// <summary>A photo filling the screen that pinches and double-taps to zoom, pans while zoomed, and reports sideways swipes while not.</summary>
public sealed class ZoomImage : Control
{
    public static readonly StyledProperty<string?> SourceProperty =
        AvaloniaProperty.Register<ZoomImage, string?>(nameof(Source));

    private const double MaxZoom = 5;
    private const double SwipeDistance = 64;

    private Bitmap? _bitmap;
    private int _loads;
    private double _zoom = 1;
    private double _pinchStartZoom = 1;
    private Vector _pan;
    private Point? _dragFrom;
    private Point _dragStart;

    public ZoomImage()
    {
        ClipToBounds = true;
        Background = Brushes.Transparent;
        GestureRecognizers.Add(new PinchGestureRecognizer());
        AddHandler(PinchEvent, OnPinch);
        AddHandler(PinchEndedEvent, (_, _) => Clamp());
        DoubleTapped += OnDoubleTapped;
    }

    public static readonly StyledProperty<IBrush?> BackgroundProperty =
        AvaloniaProperty.Register<ZoomImage, IBrush?>(nameof(Background));

    public IBrush? Background
    {
        get => GetValue(BackgroundProperty);
        set => SetValue(BackgroundProperty, value);
    }

    public string? Source
    {
        get => GetValue(SourceProperty);
        set => SetValue(SourceProperty, value);
    }

    public bool IsZoomed => _zoom > 1.01;

    /// <summary>True once the photo is read; false while reading or when it can't be shown.</summary>
    public bool HasImage => _bitmap is not null;

    public event EventHandler<int>? Swiped;

    public event EventHandler? ImageChanged;

    public void ResetZoom()
    {
        _zoom = 1;
        _pan = default;
        InvalidateVisual();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == SourceProperty)
        {
            ResetZoom();
            if (VisualRoot is not null)
                Load();
        }
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Load();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _loads++;
        _bitmap?.Dispose();
        _bitmap = null;
    }

    public override void Render(DrawingContext context)
    {
        var bounds = new Rect(Bounds.Size);
        if (Background is { } background)
            context.FillRectangle(background, bounds);
        if (_bitmap is not { } bitmap || bitmap.Size.Width <= 0 || bounds.Width <= 0)
            return;
        var fit = FitRect(bitmap.Size, bounds.Size);
        var center = bounds.Center + _pan;
        var size = fit.Size * _zoom;
        var dest = new Rect(center.X - size.Width / 2, center.Y - size.Height / 2, size.Width, size.Height);
        context.DrawImage(bitmap, new Rect(bitmap.Size), dest);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        _dragFrom = e.GetPosition(this);
        _dragStart = _dragFrom.Value;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_dragFrom is not { } from || !IsZoomed)
            return;
        var at = e.GetPosition(this);
        _pan += at - from;
        _dragFrom = at;
        Clamp();
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_dragFrom is null)
            return;
        var moved = e.GetPosition(this) - _dragStart;
        _dragFrom = null;
        if (!IsZoomed && Math.Abs(moved.X) > SwipeDistance && Math.Abs(moved.X) > Math.Abs(moved.Y) * 1.5)
            Swiped?.Invoke(this, moved.X < 0 ? 1 : -1);
    }

    private void OnPinch(object? sender, PinchEventArgs e)
    {
        if (_pinchStartZoom <= 0 || !IsPinching)
        {
            _pinchStartZoom = _zoom;
            IsPinching = true;
        }
        _zoom = Math.Clamp(_pinchStartZoom * e.Scale, 1, MaxZoom);
        _dragFrom = null;
        InvalidateVisual();
        e.Handled = true;
    }

    private bool IsPinching { get; set; }

    private void OnDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (IsZoomed)
        {
            ResetZoom();
            return;
        }
        // Zoom toward the tapped spot, so a double tap on the total brings the total up.
        var at = e.GetPosition(this);
        _zoom = 2.5;
        _pan = (new Rect(Bounds.Size).Center - at) * (_zoom - 1);
        Clamp();
    }

    private void Clamp()
    {
        IsPinching = false;
        if (_bitmap is not { } bitmap)
            return;
        var fit = FitRect(bitmap.Size, Bounds.Size);
        var maxX = Math.Max(0, (fit.Width * _zoom - Bounds.Width) / 2);
        var maxY = Math.Max(0, (fit.Height * _zoom - Bounds.Height) / 2);
        _pan = new Vector(Math.Clamp(_pan.X, -maxX, maxX), Math.Clamp(_pan.Y, -maxY, maxY));
        InvalidateVisual();
    }

    private static Rect FitRect(Size image, Size box)
    {
        var scale = Math.Min(box.Width / image.Width, box.Height / image.Height);
        return new Rect(0, 0, image.Width * scale, image.Height * scale);
    }

    private async void Load()
    {
        var load = ++_loads;
        var bitmap = await ReceiptPhotos.LoadAsync(Source, 2048);
        if (load != _loads || VisualRoot is null)
        {
            bitmap?.Dispose();
            return;
        }
        _bitmap?.Dispose();
        _bitmap = bitmap;
        InvalidateVisual();
        ImageChanged?.Invoke(this, EventArgs.Empty);
    }
}
