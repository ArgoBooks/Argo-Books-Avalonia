using ArgoBooks.Services;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace ArgoBooks.Localization;

/// <summary>
/// Runs the app's windows from right to left in Arabic, Hebrew, Persian and Urdu, while amounts, dates, codes
/// and email addresses keep their left-to-right order and icons with a sign, a tick or a clock face stay unmirrored.
/// </summary>
public static class RightToLeftLayout
{
    private static readonly AttachedProperty<bool> KeptLeftToRightProperty =
        AvaloniaProperty.RegisterAttached<Visual, bool>("KeptLeftToRight", typeof(RightToLeftLayout));

    private static readonly AttachedProperty<bool> AlignmentSwappedProperty =
        AvaloniaProperty.RegisterAttached<Visual, bool>("AlignmentSwapped", typeof(RightToLeftLayout));

    private static readonly AttachedProperty<TextPresenter?> PresenterProperty =
        AvaloniaProperty.RegisterAttached<TextBox, TextPresenter?>("Presenter", typeof(RightToLeftLayout));

    private static readonly List<Window> Windows = [];

    // A dollar or percent sign, the letters PDF, a tick, a clock face, or a left or right edge of a page reads wrong when mirrored.
    private static readonly string[] UnmirroredIcons =
    [
        Icons.Check, Icons.CircleCheck, Icons.ShieldCheck,
        Icons.Dollar, Icons.DollarCircle, Icons.DollarCircleAlt, Icons.DollarSign, Icons.MoneyOff, Icons.Invoices,
        Icons.Percent, Icons.SalesTax, Icons.FilePdf,
        Icons.Clock, Icons.ClockStroke, Icons.Play, Icons.SkipNext,
        Icons.AlignLeft, Icons.AlignRight
    ];

    private static List<(Rect Bounds, double Length)>? _unmirroredShapes;
    private static bool _registered;

    /// <summary>Gives the window the current language's direction now, and again whenever the language changes.</summary>
    public static void Follow(Window window)
    {
        EnsureRegistered();
        window.FlowDirection = LanguageService.Instance.FlowDirection;
        Windows.Add(window);
        window.Closed += (_, _) => Windows.Remove(window);
    }

    /// <summary>Whether this text has no right-to-left letters, so it reads correctly only laid out left to right.</summary>
    public static bool IsLeftToRightText(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return false;

        foreach (var c in text)
        {
            if (c is >= '\u0590' and <= '\u08FF' or >= '\uFB1D' and <= '\uFDFF' or >= '\uFE70' and <= '\uFEFC' or '\u200F')
                return false;
        }
        return true;
    }

    private static void EnsureRegistered()
    {
        if (_registered)
            return;
        _registered = true;

        LanguageService.Instance.LanguageChanged += (_, _) =>
        {
            // Done at once on the UI thread so the screens have turned before the new labels arrive.
            if (Dispatcher.UIThread.CheckAccess())
                ApplyToWindows();
            else
                Dispatcher.UIThread.Post(ApplyToWindows);
        };

        TextBlock.TextProperty.Changed.AddClassHandler<TextBlock>((block, _) => UpdateText(block));
        Visual.FlowDirectionProperty.Changed.AddClassHandler<TextBlock>((block, _) => UpdateText(block));
        // A page kept from an earlier visit comes back after a language change, so its text is checked again.
        Control.LoadedEvent.AddClassHandler<TextBlock>((block, _) => UpdateText(block));
        Run.TextProperty.Changed.AddClassHandler<Run>((run, _) =>
        {
            if (run.GetLogicalAncestors().OfType<TextBlock>().FirstOrDefault() is { } block)
                UpdateText(block);
        });

        TemplatedControl.TemplateAppliedEvent.AddClassHandler<TextBox>((box, e) =>
        {
            box.SetValue(PresenterProperty, e.NameScope.Find<TextPresenter>("PART_TextPresenter"));
            UpdateTextBox(box);
        });
        TextBox.TextProperty.Changed.AddClassHandler<TextBox>((box, _) => UpdateTextBox(box));
        Visual.FlowDirectionProperty.Changed.AddClassHandler<TextBox>((box, _) => UpdateTextBox(box));

        PathIcon.DataProperty.Changed.AddClassHandler<PathIcon>((icon, _) => KeepIconDirection(icon));
    }

    private static void ApplyToWindows()
    {
        var direction = LanguageService.Instance.FlowDirection;
        foreach (var window in Windows.ToList())
        {
            window.FlowDirection = direction;
            foreach (var block in window.GetVisualDescendants().OfType<TextBlock>())
                UpdateText(block);
        }
    }

    private static void UpdateText(TextBlock block)
    {
        if (!block.GetValue(KeptLeftToRightProperty) && block.FlowDirection != FlowDirection.RightToLeft)
            return;

        // The parent on screen decides whether the text is mirrored, so it also decides which way the text around it runs.
        if (block.GetVisualParent() is not { } parent)
            return;

        KeepLeftToRight(block, parent.FlowDirection == FlowDirection.RightToLeft && IsLeftToRightText(TextOf(block)));
    }

    private static string? TextOf(TextBlock block) =>
        block.Inlines is { Count: > 0 } inlines ? inlines.Text : block.Text;

    private static void UpdateTextBox(TextBox box)
    {
        if (box.GetValue(PresenterProperty) is not { } presenter)
            return;
        if (!presenter.GetValue(KeptLeftToRightProperty) && box.FlowDirection != FlowDirection.RightToLeft)
            return;

        KeepLeftToRight(presenter, box.FlowDirection == FlowDirection.RightToLeft && IsLeftToRightText(box.Text));
    }

    /// <summary>
    /// Lays the text out left to right, or hands it back to the direction around it. The start and end alignments
    /// are swapped with it, so the text stays on the side the right-to-left layout put it.
    /// </summary>
    private static void KeepLeftToRight(Visual text, bool keep)
    {
        if (text.GetValue(KeptLeftToRightProperty) == keep)
            return;

        if (keep)
        {
            text.SetValue(KeptLeftToRightProperty, true);
            var alignment = text.GetValue(TextBlock.TextAlignmentProperty);
            text.SetValue(Visual.FlowDirectionProperty, FlowDirection.LeftToRight);
            if (alignment is TextAlignment.Start or TextAlignment.End)
            {
                text.SetValue(TextBlock.TextAlignmentProperty, alignment == TextAlignment.Start ? TextAlignment.End : TextAlignment.Start);
                text.SetValue(AlignmentSwappedProperty, true);
            }
            return;
        }

        text.ClearValue(KeptLeftToRightProperty);
        text.ClearValue(Visual.FlowDirectionProperty);
        if (text.GetValue(AlignmentSwappedProperty))
        {
            text.ClearValue(TextBlock.TextAlignmentProperty);
            text.ClearValue(AlignmentSwappedProperty);
        }
    }

    private static void KeepIconDirection(PathIcon icon)
    {
        _unmirroredShapes ??= UnmirroredIcons.Select(Geometry.Parse).Select(g => (g.Bounds, g.ContourLength)).ToList();

        // Each icon is parsed afresh wherever it is used, so it is recognised by its outline rather than by the instance.
        var keep = icon.Data is { } data
                   && _unmirroredShapes.Any(shape => Near(shape.Bounds, data.Bounds) && Math.Abs(shape.Length - data.ContourLength) < 0.01);

        if (keep)
        {
            icon.SetValue(Visual.FlowDirectionProperty, FlowDirection.LeftToRight);
            icon.SetValue(KeptLeftToRightProperty, true);
        }
        else if (icon.GetValue(KeptLeftToRightProperty))
        {
            icon.ClearValue(Visual.FlowDirectionProperty);
            icon.ClearValue(KeptLeftToRightProperty);
        }
    }

    private static bool Near(Rect a, Rect b) =>
        Math.Abs(a.X - b.X) < 0.01 && Math.Abs(a.Y - b.Y) < 0.01
        && Math.Abs(a.Width - b.Width) < 0.01 && Math.Abs(a.Height - b.Height) < 0.01;
}
