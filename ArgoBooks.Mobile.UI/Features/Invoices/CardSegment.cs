using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace ArgoBooks.Mobile.UI.Features.Invoices;

/// <summary>Where a row sits in its card, which decides its rounded corners and whether a divider follows it.</summary>
public enum SegmentPosition { Single, First, Middle, Last }

/// <summary>One row of a card that a virtualized list draws row by row, so a group's rows still read as one rounded card with its shadow.</summary>
public class CardSegment : ContentControl
{
    public static readonly StyledProperty<SegmentPosition> PositionProperty =
        AvaloniaProperty.Register<CardSegment, SegmentPosition>(nameof(Position));

    public CardSegment()
    {
        UpdatePosition();
    }

    public SegmentPosition Position
    {
        get => GetValue(PositionProperty);
        set => SetValue(PositionProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == PositionProperty)
            UpdatePosition();
    }

    private void UpdatePosition()
    {
        PseudoClasses.Set(":single", Position == SegmentPosition.Single);
        PseudoClasses.Set(":first", Position == SegmentPosition.First);
        PseudoClasses.Set(":middle", Position == SegmentPosition.Middle);
        PseudoClasses.Set(":last", Position == SegmentPosition.Last);
    }

    /// <summary>The position of item index within a group of count rows.</summary>
    public static SegmentPosition For(int index, int count) =>
        count <= 1 ? SegmentPosition.Single
        : index == 0 ? SegmentPosition.First
        : index == count - 1 ? SegmentPosition.Last
        : SegmentPosition.Middle;
}
