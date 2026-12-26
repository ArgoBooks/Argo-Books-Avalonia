using ArgoBooks.Mobile.UI.Controls;
using ArgoBooks.Mobile.UI.Features.Capture.Logic;
using CommunityToolkit.Mvvm.ComponentModel;

namespace ArgoBooks.Mobile.UI.Features.Capture.Editor;

/// <summary>The mark beside one field and the line under it that says what to look at.</summary>
public sealed partial class FieldState : ObservableObject
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMark), nameof(MarkText), nameof(MarkKind), nameof(IsCheck), nameof(IsNeeded))]
    public partial FieldMark Mark { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMessage))]
    public partial string? Message { get; set; }

    public bool HasMark => Mark != FieldMark.None;

    public bool HasMessage => !string.IsNullOrEmpty(Message);

    public bool IsCheck => Mark == FieldMark.Check;

    public bool IsNeeded => Mark == FieldMark.Needed;

    public string MarkText => Mark == FieldMark.Needed ? Strings.Needed : Strings.Check;

    public PillKind MarkKind => Mark == FieldMark.Needed ? PillKind.Critical : PillKind.Warning;

    public void Set(FieldNote? note)
    {
        Mark = note?.Mark ?? FieldMark.None;
        Message = note?.Message;
    }
}
