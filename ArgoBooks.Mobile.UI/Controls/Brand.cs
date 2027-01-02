using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Styling;

namespace ArgoBooks.Mobile.UI.Controls;

/// <summary>The Argo Books wordmark, black text in light mode and white in dark; it belongs on pairing and lock only.</summary>
public class Wordmark : Image
{
    private static Bitmap? _light;
    private static Bitmap? _dark;

    public Wordmark()
    {
        Stretch = Stretch.Uniform;
    }

    protected override Type StyleKeyOverride => typeof(Image);

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        ActualThemeVariantChanged += OnThemeChanged;
        OnThemeChanged(this, EventArgs.Empty);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        ActualThemeVariantChanged -= OnThemeChanged;
    }

    internal static Bitmap Load(string name) => new(AssetLoader.Open(new Uri("avares://ArgoBooks.Mobile.UI/Assets/" + name)));

    private void OnThemeChanged(object? sender, EventArgs e) =>
        Source = ActualThemeVariant == ThemeVariant.Dark
            ? _dark ??= Load("wordmark-dark.png")
            : _light ??= Load("wordmark-light.png");
}

/// <summary>The books mark on its own, which reads on both themes.</summary>
public class BooksMark : Image
{
    private static Bitmap? _mark;

    public BooksMark()
    {
        Stretch = Stretch.Uniform;
        Source = _mark ??= Wordmark.Load("books-mark.png");
    }

    protected override Type StyleKeyOverride => typeof(Image);
}
