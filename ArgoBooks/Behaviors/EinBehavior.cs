using Avalonia;
using Avalonia.Controls;

namespace ArgoBooks.Behaviors;

/// <summary>
/// Shows a TextBox's text as an EIN while it is typed or pasted: digits only, nine at most, with a dash after the second.
/// </summary>
public static class EinBehavior
{
    public static readonly AttachedProperty<bool> IsEinProperty =
        AvaloniaProperty.RegisterAttached<TextBox, bool>("IsEin", typeof(EinBehavior));

    static EinBehavior()
    {
        IsEinProperty.Changed.AddClassHandler<TextBox>((box, e) =>
        {
            if (e.NewValue is true) box.TextChanged += OnTextChanged;
            else box.TextChanged -= OnTextChanged;
        });
    }

    public static bool GetIsEin(TextBox element) => element.GetValue(IsEinProperty);

    public static void SetIsEin(TextBox element, bool value) => element.SetValue(IsEinProperty, value);

    public static string Format(string? text)
    {
        var digits = new string((text ?? string.Empty).Where(char.IsAsciiDigit).Take(9).ToArray());
        return digits.Length > 2 ? $"{digits[..2]}-{digits[2..]}" : digits;
    }

    private static void OnTextChanged(object? sender, TextChangedEventArgs e)
    {
        if (sender is not TextBox box) return;
        var typed = box.Text ?? string.Empty;
        var formatted = Format(typed);
        if (formatted == typed) return;

        // The caret stays after the same digit it followed, so adding the dash never moves typing out of order.
        var caret = Math.Clamp(box.CaretIndex, 0, typed.Length);
        var before = Math.Min(typed[..caret].Count(char.IsAsciiDigit), 9);
        box.Text = formatted;
        box.CaretIndex = CaretAfter(formatted, before);
    }

    private static int CaretAfter(string formatted, int digits)
    {
        if (digits <= 0) return 0;
        var seen = 0;
        for (var i = 0; i < formatted.Length; i++)
        {
            if (char.IsAsciiDigit(formatted[i]) && ++seen == digits) return i + 1;
        }
        return formatted.Length;
    }
}
