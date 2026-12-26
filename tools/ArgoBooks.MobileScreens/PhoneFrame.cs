using ArgoBooks.Mobile.UI;
using ArgoBooks.Mobile.UI.Screens;
using ArgoBooks.Mobile.UI.Shell;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace ArgoBooks.MobileScreens;

/// <summary>Draws what the phone draws over the app: the status bar (9:41, signal, wifi, battery) and the gesture handle, Android or iPhone style.</summary>
internal sealed class PhoneFrame : Panel
{
    public PhoneFrame(Control content, ScreenDevice device)
    {
        SafeArea.SetInsets(this, device.SafeArea);
        Children.Add(content);
        if (device.IsIPhone)
            AddIPhoneBars(device);
        else
            AddAndroidBars(device);
    }

    private void AddAndroidBars(ScreenDevice device)
    {
        var time = new TextBlock { Text = "9:41", FontSize = 14, FontWeight = FontWeight.Medium, VerticalAlignment = VerticalAlignment.Center };
        Ink(time, TextBlock.ForegroundProperty);
        var icons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
        foreach (var icon in new[] { Icons.SignalCellular, Icons.Wifi, Icons.Battery })
        {
            var glyph = new PathIcon { Data = icon, Width = 16, Height = 16 };
            Ink(glyph, PathIcon.ForegroundProperty);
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

        AddHandle(108, 4, Math.Max(0, (device.SafeArea.Bottom - 4) / 2), 0.6);
    }

    // An iPhone screenshot leaves the Dynamic Island out, so the time and the icons sit either side of an empty middle.
    private void AddIPhoneBars(ScreenDevice device)
    {
        var time = new TextBlock
        {
            Text = "9:41",
            FontSize = 17,
            FontWeight = FontWeight.SemiBold,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        Ink(time, TextBlock.ForegroundProperty);

        var icons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        icons.Children.Add(SignalBars());
        var wifi = new PathIcon { Data = Icons.Wifi, Width = 17, Height = 17, Margin = new Thickness(0, 1, 0, 0) };
        Ink(wifi, PathIcon.ForegroundProperty);
        icons.Children.Add(wifi);
        icons.Children.Add(BatteryGauge());

        var statusBar = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,126,*"),
            Height = 58,
            VerticalAlignment = VerticalAlignment.Top,
            IsHitTestVisible = false
        };
        Grid.SetColumn(icons, 2);
        statusBar.Children.Add(time);
        statusBar.Children.Add(icons);
        Children.Add(statusBar);

        AddHandle(134, 5, 8, 1);
    }

    private StackPanel SignalBars()
    {
        var bars = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 1.5, VerticalAlignment = VerticalAlignment.Center, Height = 11 };
        foreach (var height in new[] { 4.0, 6.0, 8.5, 11.0 })
        {
            var bar = new Border { Width = 3, Height = height, CornerRadius = new CornerRadius(1), VerticalAlignment = VerticalAlignment.Bottom };
            Ink(bar, Border.BackgroundProperty);
            bars.Children.Add(bar);
        }
        return bars;
    }

    private StackPanel BatteryGauge()
    {
        var level = new Border { Width = 17, CornerRadius = new CornerRadius(1.5), HorizontalAlignment = HorizontalAlignment.Left };
        Ink(level, Border.BackgroundProperty);
        var body = new Border
        {
            Width = 25,
            Height = 12,
            CornerRadius = new CornerRadius(3.5),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(1.5),
            Child = level
        };
        Ink(body, Border.BorderBrushProperty);
        var cap = new Border { Width = 1.5, Height = 4, CornerRadius = new CornerRadius(0, 1, 1, 0), Margin = new Thickness(1, 0, 0, 0), Opacity = 0.5 };
        Ink(cap, Border.BackgroundProperty);
        return new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Children = { body, cap } };
    }

    private void AddHandle(double width, double height, double bottom, double opacity)
    {
        var handle = new Border
        {
            Width = width,
            Height = height,
            CornerRadius = new CornerRadius(height / 2),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, 0, 0, bottom),
            Opacity = opacity,
            IsHitTestVisible = false
        };
        Ink(handle, Border.BackgroundProperty);
        Children.Add(handle);
    }

    private void Ink(AvaloniaObject target, AvaloniaProperty property) =>
        target.Bind(property, this.GetResourceObservable("TextPrimaryBrush"));
}
