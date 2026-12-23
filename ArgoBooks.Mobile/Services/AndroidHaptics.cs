using System;
using Android.Views;
using ArgoBooks.Mobile.UI.Platform;
using MauiPlatform = Microsoft.Maui.ApplicationModel.Platform;

namespace ArgoBooks.Mobile.Services;

/// <summary>Vibration feedback through the window, which follows the phone's own touch feedback setting.</summary>
public sealed class AndroidHaptics : IHaptics
{
    public void Perform(HapticKind kind) =>
        MauiPlatform.CurrentActivity?.Window?.DecorView?.PerformHapticFeedback(Feedback(kind));

    private static FeedbackConstants Feedback(HapticKind kind)
    {
        if (OperatingSystem.IsAndroidVersionAtLeast(30))
        {
            if (kind == HapticKind.Confirm)
                return FeedbackConstants.Confirm;
            if (kind == HapticKind.Reject)
                return FeedbackConstants.Reject;
        }

        return kind switch
        {
            HapticKind.Tick => FeedbackConstants.ClockTick,
            HapticKind.LongPress or HapticKind.Reject => FeedbackConstants.LongPress,
            HapticKind.Confirm => FeedbackConstants.ContextClick,
            _ => FeedbackConstants.VirtualKey,
        };
    }
}
