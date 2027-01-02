using ArgoBooks.Core.Services.Integrations;
using Avalonia;
using Avalonia.Controls;

namespace ArgoBooks.Behaviors;

/// <summary>
/// Shows a TextBox's text as a pairing code while it is typed or pasted: upper case, a dash after the third character, six characters at most.
/// </summary>
public static class PairingCodeBehavior
{
    public static readonly AttachedProperty<bool> IsPairingCodeProperty =
        AvaloniaProperty.RegisterAttached<TextBox, bool>("IsPairingCode", typeof(PairingCodeBehavior));

    static PairingCodeBehavior()
    {
        IsPairingCodeProperty.Changed.AddClassHandler<TextBox>((box, e) =>
        {
            if (e.NewValue is true) box.TextChanged += OnTextChanged;
            else box.TextChanged -= OnTextChanged;
        });
    }

    public static bool GetIsPairingCode(TextBox element) => element.GetValue(IsPairingCodeProperty);

    public static void SetIsPairingCode(TextBox element, bool value) => element.SetValue(IsPairingCodeProperty, value);

    private static void OnTextChanged(object? sender, TextChangedEventArgs e)
    {
        if (sender is not TextBox box) return;
        var typed = box.Text ?? string.Empty;
        var formatted = ShopifyApiClient.FormatCode(typed);
        if (formatted == typed) return;

        // The caret stays after the same code character it followed, so adding the dash never moves typing out of order.
        var caret = Math.Clamp(box.CaretIndex, 0, typed.Length);
        var before = typed[..caret].Count(char.IsAsciiLetterOrDigit);
        box.Text = formatted;
        box.CaretIndex = CaretAfter(formatted, before);
    }

    private static int CaretAfter(string formatted, int codeCharacters)
    {
        if (codeCharacters <= 0) return 0;
        var seen = 0;
        for (var i = 0; i < formatted.Length; i++)
        {
            if (char.IsAsciiLetterOrDigit(formatted[i]) && ++seen == codeCharacters) return i + 1;
        }
        return formatted.Length;
    }
}
