using CoreFoundation;
using Foundation;
using UIKit;

namespace ArgoBooks.Mobile.iOS.Services;

/// <summary>Runs work on the main thread, where UIKit must be called.</summary>
public static class MainThread
{
    public static void Run(Action action)
    {
        if (NSThread.IsMain)
            action();
        else
            DispatchQueue.MainQueue.DispatchAsync(action);
    }

    public static Task<T> RunAsync<T>(Func<T> func)
    {
        if (NSThread.IsMain)
            return Task.FromResult(func());
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        DispatchQueue.MainQueue.DispatchAsync(() =>
        {
            try
            {
                done.SetResult(func());
            }
            catch (Exception ex)
            {
                done.SetException(ex);
            }
        });
        return done.Task;
    }
}

/// <summary>Finds the screen on top, which system pickers and scanners are shown over.</summary>
public static class Screens
{
    public static UIViewController? Top()
    {
        var window = UIApplication.SharedApplication.ConnectedScenes
            .OfType<UIWindowScene>()
            .OrderBy(s => s.ActivationState == UISceneActivationState.ForegroundActive ? 0 : 1)
            .SelectMany(s => s.Windows)
            .FirstOrDefault(w => w.IsKeyWindow) ?? UIApplication.SharedApplication.ConnectedScenes
            .OfType<UIWindowScene>().SelectMany(s => s.Windows).FirstOrDefault();
        var top = window?.RootViewController;
        while (top?.PresentedViewController is { IsBeingDismissed: false } presented)
            top = presented;
        return top;
    }

    /// <summary>Shows a screen over the app and reports whether there was anything to show it over.</summary>
    public static bool Present(UIViewController controller)
    {
        if (Top() is not { } top)
            return false;
        if (controller.PopoverPresentationController is { } popover && top.View is { } view)
        {
            popover.SourceView = view;
            popover.SourceRect = new CoreGraphics.CGRect(view.Bounds.Width / 2, view.Bounds.Bottom, 0, 0);
        }
        top.PresentViewController(controller, true, null);
        return true;
    }
}

/// <summary>Writes to the iPhone's system log under the app's name.</summary>
public static class Log
{
    private static readonly CoreFoundation.OSLog Logger = new("com.argorobots.argobooks", "app");

    public static void Info(string message) => Logger.Log(OSLogLevel.Info, message);

    public static void Warn(string message) => Logger.Log(OSLogLevel.Error, message);
}
