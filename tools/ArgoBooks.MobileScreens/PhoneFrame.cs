using ArgoBooks.Mobile.UI;
using ArgoBooks.Mobile.UI.Screens;
using ArgoBooks.Mobile.UI.Shell;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace ArgoBooks.MobileScreens;

/// <summary>Draws what Android draws over the app: the status bar (9:41, signal, wifi, battery) and the gesture handle.</summary>
internal sealed class PhoneFrame : Panel
{
    public PhoneFrame(Control content, ScreenDevice device)
    {
        SafeArea.SetInsets(this, device.SafeArea);
        Children.Add(content);

        var time = new TextBlock { Text = "9:41", FontSize = 14, FontWeight = FontWeight.Medium, VerticalAlignment = VerticalAlignment.Center };
        time.Bind(TextBlock.ForegroundProperty, this.GetResourceObservable("TextPrimaryBrush"));
        var icons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
        foreach (var icon in new[] { Icons.SignalCellular, Icons.Wifi, Icons.Battery })
        {
            var glyph = new PathIcon { Data = icon, Width = 16, Height = 16 };
            glyph.Bind(PathIcon.ForegroundProperty, this.GetResourceObservable("TextPrimaryBrush"));
            icons.Children.Add(glyph);
        }
        var statusBar = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
            Height = device.SafeArea.Top,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(24, 0, 20, 0),
            IsHitTestVisible = false
        };
        Grid.SetColumn(icons, 1);
        statusBar.Children.Add(time);
        statusBar.Children.Add(icons);
        Children.Add(statusBar);

        var handle = new Border
        {
            Width = 108,
            Height = 4,
            CornerRadius = new CornerRadius(2),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, 0, 0, Math.Max(0, (device.SafeArea.Bottom - 4) / 2)),
            Opacity = 0.6,
            IsHitTestVisible = false
        };
        handle.Bind(Border.BackgroundProperty, this.GetResourceObservable("TextPrimaryBrush"));
        Children.Add(handle);
    }
}
