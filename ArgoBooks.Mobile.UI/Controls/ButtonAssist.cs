using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace ArgoBooks.Mobile.UI.Controls;

/// <summary>Adds a leading icon and a busy spinner to any button that uses one of the Argo button themes.</summary>
public static class ButtonAssist
{
    public static readonly AttachedProperty<Geometry?> IconProperty =
        AvaloniaProperty.RegisterAttached<Button, Geometry?>("Icon", typeof(ButtonAssist));

    /// <summary>Swaps the label for a spinner and ignores taps until the work is done.</summary>
    public static readonly AttachedProperty<bool> IsBusyProperty =
        AvaloniaProperty.RegisterAttached<Button, bool>("IsBusy", typeof(ButtonAssist));

    static ButtonAssist()
    {
        IconProperty.Changed.AddClassHandler<Button>((button, e) => button.Classes.Set("has-icon", e.NewValue is not null));
        IsBusyProperty.Changed.AddClassHandler<Button>((button, e) =>
        {
            var busy = e.NewValue is true;
            button.Classes.Set("busy", busy);
            button.IsHitTestVisible = !busy;
        });
    }

    public static Geometry? GetIcon(Button button) => button.GetValue(IconProperty);

    public static void SetIcon(Button button, Geometry? value) => button.SetValue(IconProperty, value);

    public static bool GetIsBusy(Button button) => button.GetValue(IsBusyProperty);

    public static void SetIsBusy(Button button, bool value) => button.SetValue(IsBusyProperty, value);
}
