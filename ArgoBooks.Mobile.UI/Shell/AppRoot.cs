using ArgoBooks.Mobile.UI.Controls;
using ArgoBooks.Mobile.UI.Features.SampleBooks;
using ArgoBooks.Mobile.UI.Navigation;
using ArgoBooks.Mobile.UI.ViewModels;
using ArgoBooks.Shared.Mobile.V2;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Platform;
using Avalonia.Interactivity;
using Avalonia.Media;

namespace ArgoBooks.Mobile.UI.Shell;

/// <summary>The whole app view: tabs or a single root page, then full-screen pages, snackbars, sheets and the lock screen, in that order from the back.</summary>
public sealed class AppRoot : Panel
{
    private readonly Panel _content = new();
    private readonly Panel _stage = new();
    private readonly Panel _lockLayer = new() { IsVisible = false };
    private TopLevel? _topLevel;
    private IInsetsManager? _insets;
    private Thickness? _fixedInsets;
    private bool _attached;
    private BooksObserver? _books;

    public AppRoot()
    {
        Navigator = new Navigator(this);
        Shell = new ShellView(Navigator);
        RootStack = new PageStackHost { IsVisible = false };
        Modals = new PageStackHost { IsHitTestVisible = false };
        Modals.StackChanged += (_, _) => UpdateOverlays();
        Sheets = new SheetHost();
        Snackbars = new SnackbarHost();

        SampleStrip = new SampleBooksStrip();

        _content.Children.Add(Shell);
        _content.Children.Add(RootStack);
        _stage.Children.Add(_content);
        _stage.Children.Add(Modals);
        _stage.Children.Add(Snackbars);
        DockPanel.SetDock(SampleStrip, Dock.Top);
        Children.Add(new DockPanel { Children = { SampleStrip, _stage } });
        Children.Add(Sheets);
        Children.Add(_lockLayer);

        this.Bind(BackgroundProperty, this.GetResourceObservable("PageBackgroundBrush"));
        TopLevel.SetAutoSafeAreaPadding(this, false);
        Shell.BarHeightChanged += (_, _) => UpdateOverlays();
        Shell.SwitchTab(ShellTab.Home);
    }

    public Navigator Navigator { get; }

    public ShellView Shell { get; }

    public PageStackHost RootStack { get; }

    public PageStackHost Modals { get; }

    public SheetHost Sheets { get; }

    public SnackbarHost Snackbars { get; }

    /// <summary>The bar that says the sample books are open, shown above every screen while they are.</summary>
    public SampleBooksStrip SampleStrip { get; }

    public bool InRootMode => RootStack.IsVisible;

    public bool IsLocked => _lockLayer.IsVisible;

    /// <summary>Fixes the insets instead of asking the platform, for the screenshot tool's phone frame.</summary>
    public void UseFixedInsets(Thickness insets)
    {
        _fixedInsets = insets;
        SafeArea.SetInsets(this, insets);
    }

    internal void ShowRootMode(Control page, RouteRequest request)
    {
        RootStack.SetRoot(page, request);
        RootStack.IsVisible = true;
        Shell.IsVisible = false;
        UpdateOverlays();
    }

    internal void ShowShellMode()
    {
        RootStack.Clear();
        RootStack.IsVisible = false;
        Shell.IsVisible = true;
        UpdateOverlays();
    }

    internal void ShowLock(Control page)
    {
        _lockLayer.Children.Clear();
        _lockLayer.Children.Add(page);
        _lockLayer.IsVisible = true;
    }

    internal void HideLock()
    {
        _lockLayer.IsVisible = false;
        _lockLayer.Children.Clear();
    }

    /// <summary>Keeps snackbars just above the bottom bar or FAB and lets touches through the empty full-screen layer.</summary>
    internal void UpdateOverlays()
    {
        var modalOpen = Modals.Depth > 0;
        Modals.IsHitTestVisible = modalOpen;

        var bottom = SafeArea.GetInsets(this).Bottom + 8;
        if (!modalOpen && !InRootMode)
        {
            bottom = Shell.BarHeight + ShellView.CaptureRise + 8;
            if (Shell.Current.Top is TabPage { Fab: not null })
                bottom += 16 + 56;
        }
        Snackbars.Margin = new Thickness(0, 0, 0, bottom);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _attached = true;
        WatchBooks();
        _topLevel = TopLevel.GetTopLevel(this);
        if (_topLevel is null)
            return;
        _topLevel.BackRequested += OnBackRequested;
        _insets = _topLevel.InsetsManager;
        if (_insets is not null && _fixedInsets is null)
        {
            _insets.DisplayEdgeToEdgePreference = true;
            _insets.SafeAreaChanged += OnSafeAreaChanged;
            SafeArea.SetInsets(this, _insets.SafeAreaPadding);
        }
        ActualThemeVariantChanged += OnThemeChanged;
        OnThemeChanged(this, EventArgs.Empty);
        UpdateOverlays();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        if (_topLevel is not null)
            _topLevel.BackRequested -= OnBackRequested;
        if (_insets is not null)
            _insets.SafeAreaChanged -= OnSafeAreaChanged;
        ActualThemeVariantChanged -= OnThemeChanged;
        _topLevel = null;
        _insets = null;
        _attached = false;
        WatchBooks();
    }

    /// <summary>Follows MobileApp.Hub and its current company, so the Scan button counts what waits to send and amounts use the company's currency.</summary>
    internal void WatchBooks()
    {
        _books?.Dispose();
        _books = _attached && MobileApp.Hub is { } hub ? new BooksObserver(OnBooksChanged, hub) : null;
        OnBooksChanged();
    }

    private void OnBooksChanged()
    {
        var books = _books?.Books;
        // Every screen writes money and dates the way the company shown does, so switching company switches them.
        if (books?.Snapshot?.Company is { } company)
            DisplaySettings.Current.ApplyCompany(company);
        Shell.WaitingCount = books?.Pending.Count(p => p.State is PendingState.Ready or PendingState.Sending) ?? 0;
        if (SampleStrip.IsVisible != SampleBooksActions.IsSample(books))
        {
            SampleStrip.IsVisible = !SampleStrip.IsVisible;
            UpdateStageInsets();
        }
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == SafeArea.InsetsProperty)
            UpdateStageInsets();
    }

    // The sample books bar already covers the status bar, so the screens below it start at its edge.
    private void UpdateStageInsets()
    {
        var insets = SafeArea.GetInsets(this);
        if (SampleStrip.IsVisible)
            SafeArea.SetInsets(_stage, new Thickness(insets.Left, 0, insets.Right, insets.Bottom));
        else
            _stage.ClearValue(SafeArea.InsetsProperty);
    }

    private void OnSafeAreaChanged(object? sender, SafeAreaChangedArgs e)
    {
        SafeArea.SetInsets(this, e.SafeAreaPadding);
        UpdateOverlays();
    }

    private void OnThemeChanged(object? sender, EventArgs e)
    {
        if (_insets is not null && this.TryFindResource("PageBackgroundColor", ActualThemeVariant, out var value) && value is Color color)
            _insets.SystemBarColor = color;
    }

    private void OnBackRequested(object? sender, RoutedEventArgs e)
    {
        if (Navigator.Back() || MobileApp.RequestLeave())
            e.Handled = true;
    }
}
