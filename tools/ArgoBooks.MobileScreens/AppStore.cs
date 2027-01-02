using ArgoBooks.Mobile.UI.Screens;

namespace ArgoBooks.MobileScreens;

/// <summary>The App Store listing's screenshots: which screens, in listing order, and the folder for each iPhone size.</summary>
internal static class AppStore
{
    // The camera, the Home Screen widgets, the share sheet and Face ID are drawn by iOS itself, so the set shows the app's own screens.
    public static readonly string[] Shots =
    [
        "capture-reading",
        "capture-review",
        "home",
        "invoice-new-filled",
        "invoice-detail",
        "sheet-record-payment",
        "transaction-detail-expense",
        "report-cash-flow",
        "reports",
        "salestax"
    ];

    public static readonly (ScreenDevice Device, string Folder)[] Folders =
    [
        (ScreenDevice.IPhoneLarge, "iphone_6_9_inch_screenshots"),
        (ScreenDevice.IPhoneMedium, "iphone_6_3_inch_screenshots")
    ];
}
