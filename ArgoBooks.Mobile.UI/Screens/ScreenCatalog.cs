using ArgoBooks.Mobile.UI.Navigation;
using ArgoBooks.Mobile.UI.Platform;
using ArgoBooks.Mobile.UI.Platform.Fakes;
using ArgoBooks.Mobile.UI.Shell;
using ArgoBooks.Shared.Mobile.V2;
using ArgoBooks.Shared.Sync;
using ArgoBooks.Shared.Sync.V2;
using Avalonia;
using Avalonia.Controls;

namespace ArgoBooks.Mobile.UI.Screens;

public sealed record ScreenDefinition(string Name, Func<ScreenContext, Control> Build, string? Description);

/// <summary>Every screen the screenshot tool can render; features register theirs from a module initializer in their own folder.</summary>
public static class ScreenCatalog
{
    private static readonly object Gate = new();
    private static readonly List<ScreenDefinition> Definitions = [];

    /// <summary>Adds a screen such as "home" or "home-offline"; the builder returns the whole phone view, usually ctx.Shell(route).</summary>
    public static void Register(string name, Func<ScreenContext, Control> build, string? description = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        lock (Gate)
        {
            Definitions.RemoveAll(d => string.Equals(d.Name, name, StringComparison.OrdinalIgnoreCase));
            Definitions.Add(new ScreenDefinition(name, build, description));
        }
    }

    public static IReadOnlyList<ScreenDefinition> All
    {
        get { lock (Gate) return Definitions.OrderBy(d => d.Name, StringComparer.Ordinal).ToList(); }
    }
}

/// <summary>A device the screenshot tool renders at: pixels, density, the insets the real phone reports, and whether it is an iPhone.</summary>
public sealed record ScreenDevice(string Name, int PixelWidth, int PixelHeight, double Scale, Thickness SafeArea, bool IsIPhone = false)
{
    public static ScreenDevice Pixel9a { get; } = new("pixel9a", 1080, 2424, 2.625, new Thickness(0, 40, 0, 24));
    public static ScreenDevice Compact { get; } = new("compact", 1080, 2340, 3.0, new Thickness(0, 32, 0, 24));

    /// <summary>iPhone 17 Pro Max, the App Store's large Dynamic Island size.</summary>
    public static ScreenDevice IPhoneLarge { get; } = new("iphone-6.9", 1320, 2868, 3.0, new Thickness(0, 62, 0, 34), IsIPhone: true);

    /// <summary>iPhone 17 Pro, the App Store's medium Dynamic Island size, which every iPhone listing must have.</summary>
    public static ScreenDevice IPhoneMedium { get; } = new("iphone-6.3", 1206, 2622, 3.0, new Thickness(0, 62, 0, 34), IsIPhone: true);

    public static IReadOnlyList<ScreenDevice> All { get; } = [Pixel9a, Compact];

    public static IReadOnlyList<ScreenDevice> IPhones { get; } = [IPhoneLarge, IPhoneMedium];

    public Size LogicalSize => new(PixelWidth / Scale, PixelHeight / Scale);

    public bool IsCompact => LogicalSize.Width < 400;
}

/// <summary>What a screen builder gets: the sample books, the fake services, the device and theme, and helpers to build the app around a page.</summary>
public sealed class ScreenContext
{
    internal ScreenContext(ScreenDevice device, bool isDark, PhoneSnapshot snapshot, string? fixturePath)
    {
        Device = device;
        IsDark = isDark;
        Snapshot = snapshot;
        FixturePath = fixturePath;
        Books = new FakeBooks(snapshot);
        Hub = new FakeBooksHub(Books);
    }

    public ScreenDevice Device { get; }

    public bool IsDark { get; }

    /// <summary>The sample books: the fixture when it exists, otherwise a small built-in company. Every render shares it, so change a copy.</summary>
    public PhoneSnapshot Snapshot { get; }

    /// <summary>A deep copy of the sample books to change for an empty or unusual state, then hand to Books.SetSnapshot.</summary>
    public PhoneSnapshot CopySnapshot() => SyncJson.Deserialize<PhoneSnapshot>(SyncJson.Serialize(Snapshot));

    public string? FixturePath { get; }

    /// <summary>A fresh fake company for this render, already set as MobileApp.Hub; add pending items or change its status freely.</summary>
    public FakeBooks Books { get; }

    public FakeBooksHub Hub { get; }

    /// <summary>The fixed "now": 9:41 on the sample books' today (23 Dec 2026 in the fixture).</summary>
    public DateTimeOffset Now => MobileApp.Clock.Now;

    public PlatformServices Platform => MobileApp.Platform;

    /// <summary>The fake services behind MobileApp, fresh for each render, to set what a scan, a pick or the connection gives.</summary>
    public FakeDocumentScanner Scanner => (FakeDocumentScanner)MobileApp.DocumentScanner;

    public FakeQrScanner QrScanner => (FakeQrScanner)MobileApp.QrScanner;

    public FakeBiometricUnlock Biometrics => (FakeBiometricUnlock)MobileApp.Biometrics;

    public FakeConnectivity Connectivity => (FakeConnectivity)MobileApp.Connectivity;

    public FakePreferences Preferences => (FakePreferences)MobileApp.Preferences;

    public FakeFilePicker FilePicker => (FakeFilePicker)MobileApp.FilePicker;

    public FakeSharedFileInbox SharedFiles => (FakeSharedFileInbox)MobileApp.SharedFiles;

    /// <summary>Builds the whole app (tabs, bar, hosts) at a route, then lets the screen open sheets or push pages.</summary>
    public AppRoot Shell(string route = Routes.Home, Action<Navigator>? then = null)
    {
        var root = new AppRoot();
        root.UseFixedInsets(Device.SafeArea);
        MobileApp.Attach(root);
        if (!string.Equals(route, Routes.Home, StringComparison.OrdinalIgnoreCase))
            root.Navigator.Open(route);
        then?.Invoke(root.Navigator);
        return root;
    }

    /// <summary>Shows one page full screen with no tabs, as onboarding or a full-screen flow looks.</summary>
    public AppRoot Page(Control page)
    {
        var root = Shell();
        root.ShowRootMode(page, RouteRequest.Parse(page.GetType().Name));
        return root;
    }
}
