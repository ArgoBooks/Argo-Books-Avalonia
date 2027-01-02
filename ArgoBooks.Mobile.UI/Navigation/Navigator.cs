using ArgoBooks.Mobile.UI.Shell;
using Avalonia.Controls;

namespace ArgoBooks.Mobile.UI.Navigation;

/// <summary>Opens routes, keeps one back stack per tab and decides what back does; reach it through MobileApp.Navigator.</summary>
public sealed class Navigator
{
    private readonly AppRoot _root;

    internal Navigator(AppRoot root)
    {
        _root = root;
    }

    public ShellTab CurrentTab => _root.Shell.CurrentTab;

    /// <summary>The page on top: a full-screen page when one is open, else the top of the current tab.</summary>
    public Control? CurrentPage => _root.Modals.Top ?? (_root.InRootMode ? _root.RootStack.Top : _root.Shell.Current.Top);

    /// <summary>Raised after every route opens, with the request as opened.</summary>
    public event EventHandler<RouteRequest>? Navigated;

    /// <summary>Opens a route such as "invoice/42", "transaction/new?kind=expense" or a tab root ("home", "transactions", "invoices", "more").</summary>
    public void Open(string route, object? parameter = null)
    {
        var request = RouteRequest.Parse(route, parameter);
        if (TabFor(request.Path) is { } tab)
        {
            _root.Sheets.CloseAll();
            _root.Modals.Clear();
            if (_root.InRootMode)
                _root.ShowShellMode();
            SwitchTab(tab);
            var stack = _root.Shell.Stack(tab);
            stack.PopToRoot(animate: false);
            stack.NotifyTop(request);
            Navigated?.Invoke(this, request);
            return;
        }

        var (page, kind, full) = Create(request);
        switch (kind)
        {
            case RouteKind.Sheet:
                _ = _root.Sheets.ShowAsync(page, (page as ISheetPage)?.SheetOptions ?? (page.DataContext as ISheetPage)?.SheetOptions);
                break;
            case RouteKind.FullScreen:
                _root.Modals.Push(page, full, _root.Modals.Depth == 0 ? Motion.Rise : Motion.Push);
                break;
            default:
                if (_root.Modals.Depth > 0)
                    _root.Modals.Push(page, full, Motion.Push);
                else if (_root.InRootMode)
                    _root.RootStack.Push(page, full, Motion.Push);
                else
                    _root.Shell.Current.Push(page, full, Motion.Push);
                break;
        }
        _root.UpdateOverlays();
        Navigated?.Invoke(this, full);
    }

    /// <summary>Opens an argobooks:// link such as argobooks://invoice/42.</summary>
    public void Open(Uri uri)
    {
        var route = uri.IsAbsoluteUri ? uri.Host + uri.AbsolutePath + uri.Query : uri.OriginalString;
        Open(route);
    }

    /// <summary>Opens a route as a bottom sheet whatever kind it was registered as, and waits for its result.</summary>
    public Task<object?> ShowSheetAsync(string route, object? parameter = null)
    {
        var (page, _, _) = Create(RouteRequest.Parse(route, parameter));
        return _root.Sheets.ShowAsync(page, (page as ISheetPage)?.SheetOptions ?? (page.DataContext as ISheetPage)?.SheetOptions);
    }

    /// <summary>Pushes a page built by the caller onto the current stack.</summary>
    public void Push(Control page, string? route = null)
    {
        var request = RouteRequest.Parse(route ?? page.GetType().Name);
        if (_root.Modals.Depth > 0)
            _root.Modals.Push(page, request, Motion.Push);
        else if (_root.InRootMode)
            _root.RootStack.Push(page, request, Motion.Push);
        else
            _root.Shell.Current.Push(page, request, Motion.Push);
        _root.UpdateOverlays();
    }

    /// <summary>Does what the Android back gesture does; false means there was nothing left and the app should leave.</summary>
    public bool Back()
    {
        if (_root.IsLocked)
            return false;
        if (_root.Sheets.IsOpen)
        {
            _root.Sheets.CloseTop(null, fromBack: true);
            return true;
        }
        if (CurrentPage is { } top && AsksToHandleBack(top))
            return true;
        if (_root.Modals.Depth > 0)
        {
            if (!_root.Modals.Pop(Motion.Push))
                _root.Modals.Clear();
            _root.UpdateOverlays();
            return true;
        }
        if (_root.InRootMode)
            return _root.RootStack.Pop(Motion.Push);
        if (_root.Shell.Current.Pop(Motion.Push))
        {
            _root.UpdateOverlays();
            return true;
        }
        if (CurrentTab != ShellTab.Home)
        {
            SwitchTab(ShellTab.Home);
            return true;
        }
        return false;
    }

    /// <summary>Closes the full-screen flow on top, all its pages at once.</summary>
    public void CloseModal()
    {
        _root.Modals.Clear();
        _root.UpdateOverlays();
    }

    public void PopToRoot()
    {
        if (_root.Modals.Depth > 0)
            _root.Modals.Clear();
        else
            _root.Shell.Current.PopToRoot(animate: true);
        _root.UpdateOverlays();
    }

    public void SwitchTab(ShellTab tab)
    {
        _root.Shell.SwitchTab(tab);
        _root.UpdateOverlays();
    }

    /// <summary>Shows one page with no tabs, for onboarding and pairing; ShowShell goes back to the tabs.</summary>
    public void ShowRoot(string route, object? parameter = null)
    {
        var (page, _, full) = Create(RouteRequest.Parse(route, parameter));
        _root.Sheets.CloseAll();
        _root.Modals.Clear();
        _root.ShowRootMode(page, full);
    }

    public void ShowShell(string? route = null)
    {
        _root.ShowShellMode();
        if (route is not null)
            Open(route);
    }

    /// <summary>Covers everything with the "lock" route until Unlock is called.</summary>
    public void Lock()
    {
        var (page, _, _) = Create(RouteRequest.Parse(Routes.Lock));
        _root.ShowLock(page);
    }

    public void Unlock() => _root.HideLock();

    public bool IsLocked => _root.IsLocked;

    internal void TabTapped(ShellTab tab)
    {
        if (tab != CurrentTab)
        {
            SwitchTab(tab);
            return;
        }
        var stack = _root.Shell.Current;
        if (stack.Top is IScrollToTop scroller && scroller.ScrollToTop())
            return;
        if (stack.Depth > 1)
            stack.PopToRoot(animate: true);
        _root.UpdateOverlays();
    }

    internal Control CreateTabRoot(ShellTab tab)
    {
        var request = RouteRequest.Parse(RouteFor(tab));
        var match = Routes.Match(request.Path);
        if (match is { } m)
            return m.Definition.Create(request.WithMatch(m.Definition.Pattern, m.Values));
        return PlaceholderPage.ForTab(tab);
    }

    internal static string RouteFor(ShellTab tab) => tab switch
    {
        ShellTab.Transactions => Routes.Transactions,
        ShellTab.Invoices => Routes.Invoices,
        ShellTab.More => Routes.More,
        _ => Routes.Home
    };

    private static ShellTab? TabFor(string path) => path.ToLowerInvariant() switch
    {
        Routes.Home => ShellTab.Home,
        Routes.Transactions => ShellTab.Transactions,
        Routes.Invoices => ShellTab.Invoices,
        Routes.More => ShellTab.More,
        _ => null
    };

    private static (Control Page, RouteKind Kind, RouteRequest Request) Create(RouteRequest request)
    {
        if (Routes.Match(request.Path) is { } match)
        {
            var full = request.WithMatch(match.Definition.Pattern, match.Values);
            return (match.Definition.Create(full), match.Definition.Kind, full);
        }
        var fullScreen = request.Path.StartsWith("capture/", StringComparison.OrdinalIgnoreCase)
            || request.Path.EndsWith("/new", StringComparison.OrdinalIgnoreCase)
            || request.Path is Routes.Onboarding or Routes.Lock;
        return (PlaceholderPage.ForRoute(request, fullScreen), fullScreen ? RouteKind.FullScreen : RouteKind.Page, request);
    }

    private static bool AsksToHandleBack(Control page) =>
        (page is IBackAware a && a.OnBackRequested()) || (page.DataContext is IBackAware b && b.OnBackRequested());
}
