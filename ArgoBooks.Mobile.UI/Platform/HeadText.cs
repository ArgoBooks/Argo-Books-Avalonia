using System.Globalization;
using ArgoBooks.Mobile.UI.Formatting;
using ArgoBooks.Mobile.UI.Localization;

namespace ArgoBooks.Mobile.UI.Platform;

/// <summary>The words the Android and iPhone projects show, kept here because the translation tool reads only this project.</summary>
public static class HeadText
{
    /// <summary>Loads the language chosen in Settings for a widget or share screen that runs before the app has started.</summary>
    public static void UseAppLanguage(IPreferences preferences)
    {
        if (!MobileApp.HasPlatform)
            PhoneLanguage.Load(preferences);
    }

    public static string WidgetNotPaired => "Open Argo Books and pair it with your computer to see your books here.".Translate();

    public static string WidgetBooksOnTheWay => "Your books are on their way from your computer.".Translate();

    /// <summary>"Updated 9:41" today and "Updated 3 Dec" before, since a widget isn't redrawn often enough for "4 min ago".</summary>
    public static string WidgetUpdated(DateTime utc, bool twentyFourHour)
    {
        var local = DateTime.SpecifyKind(utc, DateTimeKind.Utc).ToLocalTime();
        var today = DateTime.Now.Date;
        var when = local.Date == today
            ? local.ToString(twentyFourHour ? "H:mm" : "h:mm", CultureInfo.InvariantCulture)
            : DateText.Short(DateOnly.FromDateTime(local), DateOnly.FromDateTime(today));
        return "Updated {0}".TranslateFormat(when);
    }

    public static string ShareTakesPhotosAndPdfs => "Argo Books can take photos and PDFs.".Translate();

    public static string QrHint => "Point the camera at the code on your computer".Translate();

    public static string Cancel => "Cancel".Translate();

    public static string ScannerAlreadyOpen => "The scanner is already open.".Translate();

    public static string AndroidScannerCannotRun => "This phone can't run Google's scanner. You can still take a photo or import one.".Translate();

    public static string AndroidScannerNotReady => "The scanner isn't ready on this phone yet. Check your connection, or import a photo for now.".Translate();

    public static string AndroidScanNotSaved => "The scan couldn't be saved on this phone. Check there's free space, then try again.".Translate();

    public static string IosScannerCannotRun => "This iPhone can't run the scanner. You can still import a photo.".Translate();

    public static string IosNoCamera => "Argo Books can't use the camera. Allow it in Settings, or import a photo for now.".Translate();

    public static string IosScanNotSaved => "The scan couldn't be saved on this iPhone. Check there's free space, then try again.".Translate();

    public static string ScannerGettingReady(int? percent) =>
        percent is { } value and > 0 ? "Getting the scanner ready… {0}%".TranslateFormat(value) : "Getting the scanner ready…".Translate();
}
