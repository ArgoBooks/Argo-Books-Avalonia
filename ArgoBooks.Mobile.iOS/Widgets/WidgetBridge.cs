using System.Runtime.InteropServices;
using ObjCRuntime;

namespace ArgoBooks.Mobile.iOS.Widgets;

/// <summary>Asks the home-screen widgets to redraw, through the small Swift framework the app carries, because WidgetKit has no Objective-C interface.</summary>
public static class WidgetBridge
{
    [DllImport("/usr/lib/libobjc.dylib", EntryPoint = "objc_msgSend")]
    private static extern void Send(IntPtr receiver, IntPtr selector);

    public static void ReloadAll()
    {
        var reloader = Class.GetHandle("ArgoWidgetReloader");
        // A build made without the Swift parts has no widgets to tell.
        if (reloader == IntPtr.Zero)
            return;
        Send(reloader, Selector.GetHandle("reloadAll"));
    }
}
