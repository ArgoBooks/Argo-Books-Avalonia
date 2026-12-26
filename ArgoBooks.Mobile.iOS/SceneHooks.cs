using System.Runtime.InteropServices;
using ArgoBooks.Mobile.iOS.Services;
using Avalonia.iOS;
using ObjCRuntime;
using UIKit;

namespace ArgoBooks.Mobile.iOS;

/// <summary>Opens the screen a Home Screen quick action asks for, which iOS tells only the window's scene delegate about.</summary>
internal static unsafe class SceneHooks
{
    private const string ObjC = "/usr/lib/libobjc.dylib";

    private static IntPtr _originalWillConnect;

    [DllImport(ObjC)]
    private static extern IntPtr class_getInstanceMethod(IntPtr cls, IntPtr selector);

    [DllImport(ObjC)]
    private static extern IntPtr method_getImplementation(IntPtr method);

    [DllImport(ObjC)]
    private static extern IntPtr method_setImplementation(IntPtr method, IntPtr implementation);

    [DllImport(ObjC)]
    private static extern byte class_addMethod(IntPtr cls, IntPtr selector, IntPtr implementation, string types);

    /// <summary>Teaches Avalonia's scene delegate the two quick action calls it doesn't answer itself.</summary>
    public static void Install()
    {
        try
        {
            var type = typeof(IAvaloniaAppDelegate).Assembly.GetType("Avalonia.iOS.AvaloniaSceneDelegate");
            if (type is null)
            {
                Log.Warn("Quick actions are off: Avalonia's scene delegate was not found.");
                return;
            }
            var cls = Class.GetHandle(type);

            var perform = (IntPtr)(delegate* unmanaged<IntPtr, IntPtr, IntPtr, IntPtr, IntPtr, void>)&PerformAction;
            class_addMethod(cls, Selector.GetHandle("windowScene:performActionForShortcutItem:completionHandler:"), perform, "v@:@@@?");

            var willConnect = class_getInstanceMethod(cls, Selector.GetHandle("scene:willConnectToSession:options:"));
            if (willConnect != IntPtr.Zero)
            {
                _originalWillConnect = method_getImplementation(willConnect);
                method_setImplementation(willConnect, (IntPtr)(delegate* unmanaged<IntPtr, IntPtr, IntPtr, IntPtr, IntPtr, void>)&WillConnect);
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"Quick actions are off: {ex.Message}");
        }
    }

    // A quick action that launches the app arrives with the new window, not as its own call.
    [UnmanagedCallersOnly]
    private static void WillConnect(IntPtr self, IntPtr selector, IntPtr scene, IntPtr session, IntPtr options)
    {
        ((delegate* unmanaged<IntPtr, IntPtr, IntPtr, IntPtr, IntPtr, void>)_originalWillConnect)(self, selector, scene, session, options);
        try
        {
            if (Runtime.GetNSObject<UISceneConnectionOptions>(options)?.ShortcutItem is { } item)
                Open(item);
        }
        catch (Exception ex)
        {
            Log.Warn($"A quick action could not be opened: {ex.Message}");
        }
    }

    [UnmanagedCallersOnly]
    private static void PerformAction(IntPtr self, IntPtr selector, IntPtr scene, IntPtr item, IntPtr completion)
    {
        var handled = false;
        try
        {
            if (Runtime.GetNSObject<UIApplicationShortcutItem>(item) is { } shortcut)
                handled = Open(shortcut);
        }
        catch (Exception ex)
        {
            Log.Warn($"A quick action could not be opened: {ex.Message}");
        }

        if (completion == IntPtr.Zero)
            return;
        // A block keeps its function 16 bytes in, after its class pointer and two 4-byte fields.
        var invoke = Marshal.ReadIntPtr(completion, 16);
        ((delegate* unmanaged<IntPtr, byte, void>)invoke)(completion, handled ? (byte)1 : (byte)0);
    }

    private static bool Open(UIApplicationShortcutItem item)
    {
        if (item.UserInfo?["link"]?.ToString() is not { } link || !Uri.TryCreate(link, UriKind.Absolute, out var uri))
            return false;
        IosApp.OpenLink(uri);
        return true;
    }
}
