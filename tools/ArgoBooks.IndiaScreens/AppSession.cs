using System.Reflection;
using System.Text.Json.Nodes;
using ArgoBooks.Controls;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.India;
using ArgoBooks.Core.Platform;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Localization;
using ArgoBooks.Modals;
using ArgoBooks.Services;
using ArgoBooks.ViewModels;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using Microsoft.Win32;

namespace ArgoBooks.IndiaScreens;

/// <summary>The real app, running without a window on the sample company, dressed as the India design's shop.</summary>
internal sealed class AppSession
{
    private const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
    private const string ScreenPage = "IndiaScreen";

    private readonly List<Control> _added = [];
    private readonly List<Action> _cleanUps = [];
    private readonly Dictionary<SidebarItemModel, string?> _renamed = [];
    private Panel _modalLayer = null!;
    private SidebarViewModel _sidebar = null!;
    private Control? _page;

    private AppSession(Window window) => Window = window;

    public Window Window { get; }

    public AppShellViewModel Shell { get; private set; } = null!;

    /// <summary>Opens the sample company in the app the way a person would, then names it after the design's shop.</summary>
    public static async Task<AppSession> StartAsync(Window window)
    {
        var session = new AppSession(window);
        await Task.Delay(300);
        window.WindowState = WindowState.Normal;
        window.Width = 1600;
        window.Height = 900;
        window.SetRenderScaling(1.5);
        await Task.Delay(500);

        var explore = session.Find("Explore Sample Company") ?? throw new InvalidOperationException("The welcome screen did not show.");
        var at = explore.TranslatePoint(new Point(explore.Bounds.Width / 2, explore.Bounds.Height / 2), window)!.Value;
        window.MouseMove(at);
        window.MouseDown(at, MouseButton.Left);
        window.MouseUp(at, MouseButton.Left);
        // Renders running side by side slow the open down, so this waits for the company itself and not just the page.
        for (var i = 0; i < 1200 && (App.NavigationService?.CurrentPageName != PageNames.Dashboard || App.CompanyManager?.IsCompanyOpen != true); i++)
            await Task.Delay(100);
        if (App.CompanyManager?.IsCompanyOpen != true)
            throw new InvalidOperationException("The sample company did not open within two minutes.");
        for (var i = 0; i < 600 && session.Find("Opening sample company...") != null; i++)
            await Task.Delay(100);
        await Task.Delay(1500);

        session.Shell = (AppShellViewModel)typeof(App).GetField("_appShellViewModel", Any)!.GetValue(null)!;
        session._sidebar = session.Shell.SidebarViewModel;
        App.MainWindowViewModel!.SampleBannerDismissed = true;
        session.Shell.UpgradeModalViewModel.IsOpen = false;
        await session.MakeIndianAsync();

        session._modalLayer = window.GetVisualDescendants().OfType<SalesTaxModals>().First().Parent as Panel
                              ?? throw new InvalidOperationException("The app's window layer was not found.");
        App.NavigationService!.RegisterPage(ScreenPage, () => session._page!);
        return session;
    }

    /// <summary>Makes the sample company the design's shop in Pune, so the app's own pages behind every screen show rupees and GST.</summary>
    private async Task MakeIndianAsync()
    {
        var data = App.CompanyManager!.CompanyData!;
        var company = data.Settings.Company;
        company.Name = IndiaSampleViewModel.CompanyName;
        company.BusinessType = CompanyInfo.SoleProprietorship;
        company.Industry = "Retail";
        company.Country = "India";
        company.ProvinceState = IndiaSampleViewModel.State.IsoCode;
        company.City = IndiaSampleViewModel.City;
        company.Address = IndiaSampleViewModel.AddressLines[0];
        company.Email = "deshmukhhome@gmail.com";
        company.Phone = "+91 98220 41876";
        company.SalesTaxRegistrations = RegistrationSuggestions.For(company.Country, company.ProvinceState, SalesTaxRulesService.Shared);
        foreach (var registration in company.SalesTaxRegistrations)
        {
            registration.Number = IndiaSampleViewModel.Gstin;
            registration.Frequency = SalesTaxFrequency.Monthly;
            registration.YearStartMonth = 4;
            registration.India = new GstRegistrationDetails
            {
                LegalName = IndiaSampleViewModel.Owner,
                TradeName = IndiaSampleViewModel.CompanyName,
                RegisteredFrom = new DateTime(2019, 7, 1)
            };
        }
        company.India = new CompanyIndia
        {
            Pan = IndiaSampleViewModel.Pan,
            Tan = IndiaSampleViewModel.Tan,
            TurnoverLastYear = IndiaSampleViewModel.TurnoverLastYear,
            UpiId = IndiaSampleViewModel.UpiId
        };

        data.Settings.Localization.Currency = "INR";
        data.Settings.Localization.DateFormat = "DD/MM/YYYY";
        await CurrencyService.WarmCompanyRatesAsync(data);
        CurrencyService.NotifyCurrencyChanged();

        App.MainWindowViewModel!.CurrentCompanyName = IndiaSampleViewModel.CompanyName;
        Shell.SetCompanyInfo(IndiaSampleViewModel.CompanyName, null, null);
        Shell.ApplyFeatureVisibility(data.Settings);
        // Renamed once for the whole run, as the design names it for an Indian company with a GST registration.
        if (SidebarItem("SalesTax") is { } salesTax)
            salesTax.Text = "GST Returns".Translate();
    }

    public void UseTheme(bool dark) => ThemeService.Instance.SetTheme(dark ? ThemeMode.Dark : ThemeMode.Light);

    public void ShowPage(Control page, string? sidebarPage, string? sidebarText)
    {
        _page = page;
        App.NavigationService!.NavigateTo(ScreenPage);
        if (sidebarPage == null)
            return;
        _sidebar.SetActivePage(sidebarPage);
        if (sidebarText != null && SidebarItem(sidebarPage) is { } item)
        {
            _renamed.TryAdd(item, item.Text);
            item.Text = sidebarText;
        }
    }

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
        foreach (var (item, text) in _renamed)
            item.Text = text;
        _renamed.Clear();
        CloseAppWindows();
        _page = null;
        ShowAppPage(PageNames.Dashboard);
        await Task.Delay(200);
    }

    public void Save(string path) => Window.CaptureRenderedFrame()!.Save(path, Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);

    private SidebarItemModel? SidebarItem(string pageName) =>
        new[] { _sidebar.MainItems, _sidebar.ExpenseItems, _sidebar.RevenueItems, _sidebar.ImportItems, _sidebar.RentalItems,
                _sidebar.InventoryItems, _sidebar.PayrollItems, _sidebar.TrackingItems }
            .SelectMany(items => items)
            .FirstOrDefault(i => i.PageName == pageName);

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

    public static void SilenceTelemetry() =>
        typeof(App).GetProperty(nameof(App.TelemetryManager))!.SetValue(null, null);

    /// <summary>
    /// Stops listening for argobooks:// links and puts back the handler the app registers for itself on start, so links
    /// keep opening the real Argo Books while this runs and after.
    /// </summary>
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
