using ArgoBooks.Mobile.UI.Platform;
using UIKit;

namespace ArgoBooks.Mobile.iOS.Services;

/// <summary>Taps through the iPhone's feedback generators, which follow the phone's own haptics setting.</summary>
public sealed class IosHaptics : IHaptics
{
    public void Perform(HapticKind kind) => MainThread.Run(() =>
    {
        switch (kind)
        {
            case HapticKind.Tick:
                new UISelectionFeedbackGenerator().SelectionChanged();
                break;
            case HapticKind.Confirm:
                new UINotificationFeedbackGenerator().NotificationOccurred(UINotificationFeedbackType.Success);
                break;
            case HapticKind.Reject:
                new UINotificationFeedbackGenerator().NotificationOccurred(UINotificationFeedbackType.Error);
                break;
            case HapticKind.LongPress:
                new UIImpactFeedbackGenerator(UIImpactFeedbackStyle.Medium).ImpactOccurred();
                break;
            default:
                new UIImpactFeedbackGenerator(UIImpactFeedbackStyle.Light).ImpactOccurred();
                break;
        }
    });
}
