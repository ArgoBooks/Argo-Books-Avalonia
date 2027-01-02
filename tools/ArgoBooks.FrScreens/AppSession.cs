using System.Reflection;
using System.Text.Json.Nodes;
using ArgoBooks.Controls;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.French;
using ArgoBooks.Core.EInvoicing.Routes;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Platform;
using ArgoBooks.Core.Services;
using ArgoBooks.Modals;
using ArgoBooks.Services;
using ArgoBooks.ViewModels;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using Microsoft.Win32;

namespace ArgoBooks.FrScreens;

/// <summary>The real app, running without a window on the sample company, dressed as the design's plumbing firm in Lyon.</summary>
internal sealed class AppSession
{
    private const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;

    private readonly List<Control> _added = [];
    private readonly List<Action> _cleanUps = [];
    private Panel _modalLayer = null!;
    private SidebarViewModel _sidebar = null!;

    private AppSession(Window window) => Window = window;

    public Window Window { get; }

    public AppShellViewModel Shell { get; private set; } = null!;

    private static MainWindowViewModel MainWindow => (MainWindowViewModel)typeof(App).GetField("_mainWindowViewModel", Any)!.GetValue(null)!;

    /// <summary>Opens the sample company in the app the way a person would, then makes it the design's plumbing firm.</summary>
    public static async Task<AppSession> StartAsync(Window window)
    {
        var session = new AppSession(window);
        await Task.Delay(300);
        window.WindowState = WindowState.Normal;
        window.Width = 1600;
        window.Height = 900;
        window.SetRenderScaling(1.5);
        await Task.Delay(500);

        for (var i = 0; i < 600 && session.Find("Explore Sample Company") == null; i++)
            await Task.Delay(100);
        for (var i = 0; i < 3000 && (App.NavigationService?.CurrentPageName != PageNames.Dashboard || App.CompanyManager?.IsCompanyOpen != true); i++)
        {
            // A click made while the welcome screen is still busy is ignored on a loaded machine, so it is repeated.
            if (i % 200 == 0 && session.Find("Opening sample company...") == null && session.Find("Explore Sample Company") is { } explore)
            {
                var at = explore.TranslatePoint(new Point(explore.Bounds.Width / 2, explore.Bounds.Height / 2), window)!.Value;
                window.MouseMove(at);
                window.MouseDown(at, MouseButton.Left);
                window.MouseUp(at, MouseButton.Left);
            }
            await Task.Delay(100);
        }
        if (App.CompanyManager?.IsCompanyOpen != true)
            throw new InvalidOperationException("The sample company did not open within five minutes.");
        for (var i = 0; i < 600 && session.Find("Opening sample company...") != null; i++)
            await Task.Delay(100);
        await Task.Delay(1500);

        session.Shell = (AppShellViewModel)typeof(App).GetField("_appShellViewModel", Any)!.GetValue(null)!;
        session._sidebar = session.Shell.SidebarViewModel;
        MainWindow.SampleBannerDismissed = true;
        session.Shell.UpgradeModalViewModel.IsOpen = false;
        session.MakeFrench();

        session._modalLayer = window.GetVisualDescendants().OfType<SalesTaxModals>().First().Parent as Panel
                              ?? throw new InvalidOperationException("The app's window layer was not found.");
        return session;
    }

    /// <summary>Moves the pointer off the window, so no button or row under it is drawn in its hover colour.</summary>
    public void ParkPointer() => Window.MouseMove(new Point(-20, -20));

    /// <summary>Turns French e-invoicing on for this run only and fills the company in as the plumbing firm, so every page behind the screens shows euros and French invoices.</summary>
    private void MakeFrench()
    {
        // French e-invoicing is drawn before its release, so the tool turns the switch on for its own run only.
        typeof(EInvoicingRelease).GetProperty(nameof(EInvoicingRelease.France))!.SetValue(null, true);
        // Every platform call gets the tool's own answer, and the outbox stays still, so nothing leaves the machine or changes the sample.
        typeof(FrenchPlatformApis).GetProperty("Override", Any)!
            .SetValue(null, (Func<EInvoiceRouteContext, IFrenchPlatformApi?>)(_ => new StandInPlatform()));
        typeof(App).GetMethod("StopEInvoiceOutbox", Any)!.Invoke(null, null);
        // The sample company hides the E-invoicing settings, so the run treats it as a file of the firm's own inside the sandbox.
        typeof(CompanyManager).GetProperty(nameof(CompanyManager.CurrentFilePath))!
            .SetValue(App.CompanyManager, Path.Combine(AppContext.BaseDirectory, "sandbox-appdata", "Plomberie Fourviere.argo"));
        typeof(App).GetMethod("SyncSampleCompanyState", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, null);
        Shell.SetPlanStatus(PlanTier.Premium);
        var data = App.CompanyManager!.CompanyData!;
        data.Settings.Localization.Currency = "EUR";
        data.Settings.Localization.DateFormat = "DD/MM/YYYY";
        CurrencyService.NotifyCurrencyChanged();
        UseBusiness(SampleBusiness.Lyon);
    }

    /// <summary>Makes the open company one of the design's two businesses, with its invoices, statuses and supplier invoices as of the screens' day.</summary>
    public void UseBusiness(SampleBusiness business)
    {
        var data = App.CompanyManager!.CompanyData!;
        SampleFrance.Apply(data, business);
        MainWindow.CurrentCompanyName = data.Settings.Company.Name;
        Shell.SetCompanyInfo(data.Settings.Company.Name, null, null);
        Shell.ApplyFeatureVisibility(data.Settings);
    }

    public void UseTheme(bool dark) => ThemeService.Instance.SetTheme(dark ? ThemeMode.Dark : ThemeMode.Light);

    public void ShowAppPage(string pageName)
    {
        App.NavigationService!.NavigateTo(pageName);
        _sidebar.SetActivePage(pageName);
    }

    public T AddModals<T>(T modals) where T : Control
    {
        _modalLayer.Children.Add(modals);
        _added.Add(modals);
        return modals;
    }

    public void OnDone(Action cleanUp) => _cleanUps.Add(cleanUp);

    /// <summary>Takes away everything the last screen added, closes the app windows it opened, and goes back to the dashboard.</summary>
    public async Task ResetAsync()
    {
        foreach (var cleanUp in _cleanUps)
            cleanUp();
        _cleanUps.Clear();
        foreach (var control in _added)
            _modalLayer.Children.Remove(control);
        _added.Clear();
        CloseAppWindows();
        ShowAppPage(PageNames.Dashboard);
        await Task.Delay(200);
    }

    public void Save(string path) => Window.CaptureRenderedFrame()!.Save(path, Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);

    // A screen that opens one of the app's own windows and forgets to close it would otherwise show it behind every later screen.
    private void CloseAppWindows()
    {
        foreach (var property in typeof(AppShellViewModel).GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (!property.PropertyType.Name.EndsWith("ViewModel", StringComparison.Ordinal) || property.GetValue(Shell) is not { } dialog)
                continue;
            foreach (var flag in dialog.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                if (flag.PropertyType == typeof(bool) && flag.CanWrite && flag.Name.StartsWith("Is", StringComparison.Ordinal)
                    && flag.Name.EndsWith("Open", StringComparison.Ordinal) && (bool)flag.GetValue(dialog)!)
                    flag.SetValue(dialog, false);
            }
        }
    }

    private TextBlock? Find(string text) =>
        Window.GetVisualDescendants().OfType<TextBlock>()
            .LastOrDefault(t => t.IsEffectivelyVisible && t.Bounds.Width > 0 && ScreenContext.TextOf(t) == text);
}

/// <summary>Keeps the run away from the person's own settings, statistics and link handler.</summary>
internal static class Sandbox
{
    private const string LinkKey = @"Software\Classes\argobooks\shell\open\command";

    private static string? _linkCommand;

    public static void Prepare(string appData)
    {
        if (Directory.Exists(appData))
            Directory.Delete(appData, recursive: true);
        Directory.CreateDirectory(appData);
        var settings = new JsonObject
        {
            ["recentCompanies"] = new JsonArray(),
            ["ui"] = new JsonObject { ["theme"] = "Light", ["language"] = "English", ["sidebarCollapsed"] = false },
            ["tutorial"] = new JsonObject
            {
                ["hasCompletedWelcomeTutorial"] = true, ["hasCompletedAppTour"] = true, ["hasSkippedTutorial"] = true,
                ["showSetupChecklist"] = false, ["showFirstVisitHints"] = false, ["hasShownSourceSurvey"] = true,
                ["isSourceSurveyDismissed"] = true, ["hasAskedExitSurvey"] = true,
                ["firstLaunchDate"] = DateTime.UtcNow.AddMonths(-6).ToString("O"),
            },
            ["updateEmail"] = new JsonObject { ["dismissed"] = true },
            ["reviewPrompt"] = new JsonObject { ["dismissed"] = true },
            ["backups"] = new JsonObject { ["enabled"] = false },
            ["premiumTrialEndShown"] = true,
        };
        File.WriteAllText(Path.Combine(appData, "settings.json"), settings.ToJsonString());

        // The app asks this factory for its settings folder, so swapping the instance moves every settings and statistics file into the sandbox.
        typeof(PlatformServiceFactory).GetField("_instance", BindingFlags.NonPublic | BindingFlags.Static)!
            .SetValue(null, new SandboxPlatformService(appData));

        using var key = Registry.CurrentUser.OpenSubKey(LinkKey);
        _linkCommand = key?.GetValue(null) as string;
    }

    /// <summary>Points the temp folder at the sandbox, so another copy of the app or this tool on the machine never holds this run's sample company open.</summary>
    public static void UseOwnTemp(string temp)
    {
        if (Directory.Exists(temp))
            Directory.Delete(temp, recursive: true);
        Directory.CreateDirectory(temp);
        Environment.SetEnvironmentVariable("TMP", temp);
        Environment.SetEnvironmentVariable("TEMP", temp);
    }

    public static void SilenceTelemetry() =>
        typeof(App).GetProperty(nameof(App.TelemetryManager))!.SetValue(null, null);

    /// <summary>Stops listening for argobooks:// links and puts back the handler the app registers for itself on start.</summary>
    public static void ReleaseLinks()
    {
        ((CancellationTokenSource)typeof(App).GetField("AppLinkListening", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!).Cancel();
        if (_linkCommand == null)
        {
            Registry.CurrentUser.DeleteSubKeyTree(@"Software\Classes\argobooks", throwOnMissingSubKey: false);
            return;
        }
        using var key = Registry.CurrentUser.CreateSubKey(LinkKey);
        if (key.GetValue(null) as string != _linkCommand)
            key.SetValue(null, _linkCommand);
    }

    private sealed class SandboxPlatformService(string appData) : WindowsPlatformService
    {
        public override string GetAppDataPath() => appData;
    }
}
