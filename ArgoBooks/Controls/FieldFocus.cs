using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace ArgoBooks.Controls;

/// <summary>Names a form field after the e-invoicing field it holds, so a Fix button can put the cursor in it once its window opens.</summary>
public static class FieldFocus
{
    public static readonly AttachedProperty<string?> NameProperty =
        AvaloniaProperty.RegisterAttached<Control, string?>("Name", typeof(FieldFocus));

    public static string? GetName(Control control) => control.GetValue(NameProperty);

    public static void SetName(Control control, string? value) => control.SetValue(NameProperty, value);

    /// <summary>Focuses the visible field named <paramref name="name"/> after the window that holds it has opened.</summary>
    public static void Request(string? name)
    {
        if (string.IsNullOrEmpty(name) || App.DesktopMainWindow is not { } window)
            return;
        // The window opens on the next layout pass, so the field can only be found a moment later.
        DispatcherTimer.RunOnce(() =>
        {
            var field = window.GetVisualDescendants().OfType<Control>()
                .FirstOrDefault(c => GetName(c) == name && c.IsEffectivelyVisible);
            field?.Focus();
        }, TimeSpan.FromMilliseconds(300));
    }
}
