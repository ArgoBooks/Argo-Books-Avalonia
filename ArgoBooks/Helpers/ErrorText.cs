using ArgoBooks.Core.Models.Telemetry;
using ArgoBooks.Core.Services;
using ArgoBooks.Localization;

namespace ArgoBooks.Helpers;

/// <summary>
/// The text shown for a failure. One caused by the user's computer or connection, such as a full
/// drive or a file open in another program, gets a sentence saying what to do, since the system's
/// own wording names error codes and paths. Any other failure keeps its own message.
/// </summary>
public static class ErrorText
{
    public static string For(Exception ex) => EnvironmentFailure.Classify(ex) switch
    {
        { Code: "DiskFull" } => "The drive is full. Free up some space, then try again.".Translate(),
        { Code: "FileLocked" } => "The file is open in another program. Close it there, then try again.".Translate(),
        { Code: "AccessDenied" } => "Argo Books doesn't have permission to use that file or folder. Try a folder you own, such as Documents.".Translate(),
        { Code: "DriveUnavailable" } => "The drive is no longer available. Reconnect it, or choose another location.".Translate(),
        { Category: ErrorCategory.Network } => "Argo Books couldn't reach the server. Check your internet connection, then try again.".Translate(),
        _ => ex.Message
    };
}
