using ArgoBooks.Mobile.UI.Platform;
using Foundation;
using UIKit;

namespace ArgoBooks.Mobile.iOS.Services;

/// <summary>Hands links, numbers and addresses to other apps through iOS's own URL handling.</summary>
public sealed class IosLauncher : IExternalLauncher
{
    public Task<bool> OpenUrlAsync(string url) => Open(url);

    public Task<bool> DialAsync(string phoneNumber) => Open("tel:" + Digits(phoneNumber));

    public Task<bool> EmailAsync(string address, string? subject = null, string? body = null)
    {
        var query = new List<string>();
        if (subject is not null)
            query.Add("subject=" + Uri.EscapeDataString(subject));
        if (body is not null)
            query.Add("body=" + Uri.EscapeDataString(body));
        return Open("mailto:" + Uri.EscapeDataString(address) + (query.Count > 0 ? "?" + string.Join("&", query) : string.Empty));
    }

    // Messages reads the text after an ampersand, not a question mark.
    public Task<bool> SmsAsync(string phoneNumber, string? body = null) =>
        Open("sms:" + Digits(phoneNumber) + (body is null ? string.Empty : "&body=" + Uri.EscapeDataString(body)));

    public Task<bool> OpenMapsAsync(string address) => Open("https://maps.apple.com/?q=" + Uri.EscapeDataString(address));

    public Task<bool> ShareFileAsync(string path, string mimeType, string? title = null) => MainThread.RunAsync(() =>
    {
        if (!File.Exists(path))
            return false;
        var sheet = new UIActivityViewController([NSUrl.FromFilename(path)], null);
        if (title is not null)
            sheet.SetValueForKey(new NSString(title), new NSString("subject"));
        return Screens.Present(sheet);
    });

    private static async Task<bool> Open(string url)
    {
        if (NSUrl.FromString(url) is not { } link)
            return false;
        try
        {
            return await MainThread.RunAsync(() => UIApplication.SharedApplication.OpenUrlAsync(link, new UIApplicationOpenUrlOptions())).Unwrap();
        }
        catch (Exception ex)
        {
            Log.Warn($"A link could not be opened: {ex.Message}");
            return false;
        }
    }

    private static string Digits(string phoneNumber) =>
        new(phoneNumber.Where(c => char.IsDigit(c) || c is '+' or '*' or '#' or ',').ToArray());
}
