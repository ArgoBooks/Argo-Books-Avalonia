#if DEBUG
using System;
using System.IO;

namespace ArgoBooks.Mobile.Services;

/// <summary>A test sync server set with `adb shell setprop debug.argobooks.server http://10.0.2.2:PORT`, read in Debug builds only.</summary>
internal static class DebugServer
{
    private const string Property = "debug.argobooks.server";

    /// <summary>The address set on the device, or null when none is set.</summary>
    public static string? Read()
    {
        try
        {
            // Apps can't read system properties through the public API, but they can run getprop.
            using var process = Java.Lang.Runtime.GetRuntime()!.Exec(["getprop", Property])!;
            using var reader = new StreamReader(process.InputStream!);
            var value = reader.ReadToEnd().Trim().TrimEnd('/');
            process.WaitFor();
            if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) || (uri.Scheme != "http" && uri.Scheme != "https"))
                return null;
            Android.Util.Log.Info("ArgoBooks", $"Debug build syncs with {value}");
            return value;
        }
        catch (Exception ex)
        {
            Android.Util.Log.Warn("ArgoBooks", $"The debug server property could not be read: {ex.Message}");
            return null;
        }
    }
}
#endif
