using System.Windows.Input;
using ArgoBooks.Mobile.UI.Navigation;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;

namespace ArgoBooks.Mobile.UI.Controls;

/// <summary>A tab's root page: large title that scrolls away, a compact bar after 48 dp, pull to refresh and an optional FAB.</summary>
public class TabPage : ContentControl, IScrollToTop
{
    public static readonly StyledProperty<string?> TitleProperty =
        AvaloniaProperty.Register<TabPage, string?>(nameof(Title));

    /// <summary>Makes the title tappable with a chevron, such as to switch company.</summary>
    public static readonly StyledProperty<ICommand?> TitleCommandProperty =
        AvaloniaProperty.Register<TabPage, ICommand?>(nameof(TitleCommand));

    /// <summary>Beside the title on the right: the sync chip, then the avatar.</summary>
    public static readonly StyledProperty<object?> HeaderTrailingProperty =
        AvaloniaProperty.Register<TabPage, object?>(nameof(HeaderTrailing));

    /// <summary>Content between the title and the body that also scrolls, such as a banner or a segmented control.</summary>
    public static readonly StyledProperty<object?> HeaderContentProperty =
        AvaloniaProperty.Register<TabPage, object?>(nameof(HeaderContent));

    public static readonly StyledProperty<object?> FabProperty =
        AvaloniaProperty.Register<TabPage, object?>(nameof(Fab));

    /// <summary>Runs on pull to refresh; awaited when it is an async command.</summary>
    public static readonly StyledProperty<ICommand?> RefreshCommandProperty =
        AvaloniaProperty.Register<TabPage, ICommand?>(nameof(RefreshCommand));

    /// <summary>False when the content scrolls by itself (a virtualized list); the title then stays put.</summary>
    public static readonly StyledProperty<bool> ScrollContentProperty =
        AvaloniaProperty.Register<TabPage, bool>(nameof(ScrollContent), true);

    private ScrollViewer? _scroll;
    private RefreshContainer? _refresh;
    private double _lastOffset;

    // Feature pages subclass TabPage in XAML, so they all share its template.
    protected override Type StyleKeyOverride => typeof(TabPage);

    public string? Title
    {
        get => GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    public ICommand? TitleCommand
    {
        get => GetValue(TitleCommandProperty);
        set => SetValue(TitleCommandProperty, value);
    }

    public object? HeaderTrailing
    {
        get => GetValue(HeaderTrailingProperty);
        set => SetValue(HeaderTrailingProperty, value);
    }

    public object? HeaderContent
    {
        get => GetValue(HeaderContentProperty);
        set => SetValue(HeaderContentProperty, value);
    }

    public object? Fab
    {
        get => GetValue(FabProperty);
        set => SetValue(FabProperty, value);
    }

    public ICommand? RefreshCommand
    {
        get => GetValue(RefreshCommandProperty);
        set => SetValue(RefreshCommandProperty, value);
    }

    public bool ScrollContent
    {
        get => GetValue(ScrollContentProperty);
        set => SetValue(ScrollContentProperty, value);
    }

    public ScrollViewer? ScrollViewer => _scroll;

    public bool ScrollToTop()
    {
        if (_scroll is null || _scroll.Offset.Y <= 0)
            return false;
        _scroll.Offset = new Vector(_scroll.Offset.X, 0);
        return true;
    }

    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        base.OnApplyTemplate(e);
        if (_scroll is not null)
            _scroll.ScrollChanged -= OnScrollChanged;
        if (_refresh is not null)
            _refresh.RefreshRequested -= OnRefreshRequested;
        _scroll = e.NameScope.Find<ScrollViewer>("PART_Scroll");
        _refresh = e.NameScope.Find<RefreshContainer>("PART_Refresh");
        if (_scroll is not null)
            _scroll.ScrollChanged += OnScrollChanged;
        if (_refresh is not null)
            _refresh.RefreshRequested += OnRefreshRequested;
        PseudoClasses.Set(":title-command", TitleCommand is not null);
        PseudoClasses.Set(":has-fab", Fab is not null);
        PseudoClasses.Set(":noscroll", !ScrollContent);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == TitleCommandProperty)
            PseudoClasses.Set(":title-command", TitleCommand is not null);
        else if (change.Property == FabProperty)
            PseudoClasses.Set(":has-fab", Fab is not null);
        else if (change.Property == ScrollContentProperty)
            PseudoClasses.Set(":noscroll", !ScrollContent);
    }

    private void OnScrollChanged(object? sender, ScrollChangedEventArgs e)
    {
        if (_scroll is null)
            return;
        var offset = _scroll.Offset.Y;
        PseudoClasses.Set(":scrolled", offset > 48);
        if (Fab is ExtendedFab fab && Math.Abs(offset - _lastOffset) > 4)
            fab.IsExtended = offset < _lastOffset || offset <= 0;
        _lastOffset = offset;
    }

    private void OnRefreshRequested(object? sender, RefreshRequestedEventArgs e) => PullToRefresh.Run(RefreshCommand, e);
}

/// <summary>Runs a page's refresh command for a pull, keeping the spinner until an async command finishes.</summary>
internal static class PullToRefresh
{
    public static async void Run(ICommand? refresh, RefreshRequestedEventArgs e)
    {
        var deferral = e.GetDeferral();
        try
        {
            switch (refresh)
            {
                case CommunityToolkit.Mvvm.Input.IAsyncRelayCommand asyncCommand:
                    await asyncCommand.ExecuteAsync(null);
                    break;
                case { } command when command.CanExecute(null):
                    command.Execute(null);
                    break;
            }
        }
        finally
        {
            deferral.Complete();
        }
    }
}

/// <summary>A pushed page: 56 dp bar with back (or close for full-screen flows), title and actions; scrolling content; an optional sticky footer, FAB and pull to refresh.</summary>
public class DetailPage : ContentControl
{
    public static readonly StyledProperty<string?> TitleProperty =
        AvaloniaProperty.Register<DetailPage, string?>(nameof(Title));

    public static readonly StyledProperty<object?> ActionsProperty =
        AvaloniaProperty.Register<DetailPage, object?>(nameof(Actions));

    /// <summary>The sticky action bar at the bottom, such as a Save button.</summary>
    public static readonly StyledProperty<object?> FooterProperty =
        AvaloniaProperty.Register<DetailPage, object?>(nameof(Footer));

    /// <summary>Shows a close cross instead of the back arrow, for full-screen flows.</summary>
    public static readonly StyledProperty<bool> ShowCloseProperty =
        AvaloniaProperty.Register<DetailPage, bool>(nameof(ShowClose));

    /// <summary>What back or close does; the Navigator's back when left empty.</summary>
    public static readonly StyledProperty<ICommand?> BackCommandProperty =
        AvaloniaProperty.Register<DetailPage, ICommand?>(nameof(BackCommand));

    public static readonly StyledProperty<bool> ScrollContentProperty =
        AvaloniaProperty.Register<DetailPage, bool>(nameof(ScrollContent), true);

    /// <summary>An ExtendedFab over the bottom right, folding to a circle while scrolling down; not for pages with a Footer.</summary>
    public static readonly StyledProperty<object?> FabProperty =
        AvaloniaProperty.Register<DetailPage, object?>(nameof(Fab));

    /// <summary>Runs on pull to refresh; awaited when it is an async command. Pull to refresh is off while it is empty.</summary>
    public static readonly StyledProperty<ICommand?> RefreshCommandProperty =
        AvaloniaProperty.Register<DetailPage, ICommand?>(nameof(RefreshCommand));

    private ScrollViewer? _scroll;
    private RefreshContainer? _refresh;
    private double _lastOffset;

    // Feature pages subclass DetailPage in XAML, so they all share its template.
    protected override Type StyleKeyOverride => typeof(DetailPage);

    public string? Title
    {
        get => GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    public object? Actions
    {
        get => GetValue(ActionsProperty);
        set => SetValue(ActionsProperty, value);
    }

    public object? Footer
    {
        get => GetValue(FooterProperty);
        set => SetValue(FooterProperty, value);
    }

    public bool ShowClose
    {
        get => GetValue(ShowCloseProperty);
        set => SetValue(ShowCloseProperty, value);
    }

    public ICommand? BackCommand
    {
        get => GetValue(BackCommandProperty);
        set => SetValue(BackCommandProperty, value);
    }

    public bool ScrollContent
    {
        get => GetValue(ScrollContentProperty);
        set => SetValue(ScrollContentProperty, value);
    }

    public object? Fab
    {
        get => GetValue(FabProperty);
        set => SetValue(FabProperty, value);
    }

    public ICommand? RefreshCommand
    {
        get => GetValue(RefreshCommandProperty);
        set => SetValue(RefreshCommandProperty, value);
    }

    public ScrollViewer? ScrollViewer => _scroll;

    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        base.OnApplyTemplate(e);
        if (_scroll is not null)
            _scroll.ScrollChanged -= OnScrollChanged;
        if (_refresh is not null)
            _refresh.RefreshRequested -= OnRefreshRequested;
        _scroll = e.NameScope.Find<ScrollViewer>("PART_Scroll");
        _refresh = e.NameScope.Find<RefreshContainer>("PART_Refresh");
        if (_scroll is not null)
            _scroll.ScrollChanged += OnScrollChanged;
        if (_refresh is not null)
            _refresh.RefreshRequested += OnRefreshRequested;
        UpdateRefresh();
        if (e.NameScope.Find<Button>("PART_Back") is { } back)
            back.Click += (_, _) =>
            {
                if (BackCommand is { } command)
                {
                    if (command.CanExecute(null))
                        command.Execute(null);
                }
                else if (ShowClose)
                    MobileApp.Navigator.CloseModal();
                else
                    MobileApp.Navigator.Back();
            };
        PseudoClasses.Set(":close", ShowClose);
        PseudoClasses.Set(":noscroll", !ScrollContent);
        PseudoClasses.Set(":has-footer", Footer is not null);
        PseudoClasses.Set(":has-fab", Fab is not null);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ShowCloseProperty)
            PseudoClasses.Set(":close", ShowClose);
        else if (change.Property == ScrollContentProperty)
            PseudoClasses.Set(":noscroll", !ScrollContent);
        else if (change.Property == FooterProperty)
            PseudoClasses.Set(":has-footer", Footer is not null);
        else if (change.Property == FabProperty)
            PseudoClasses.Set(":has-fab", Fab is not null);
        else if (change.Property == RefreshCommandProperty)
            UpdateRefresh();
    }

    // A page with nothing to refresh hides the pull spinner, since the container has no switch of its own.
    private void UpdateRefresh()
    {
        if (_refresh is null)
            return;
        _refresh.Visualizer ??= new RefreshVisualizer();
        _refresh.Visualizer.IsVisible = RefreshCommand is not null;
    }

    private void OnScrollChanged(object? sender, ScrollChangedEventArgs e)
    {
        if (_scroll is null)
            return;
        var offset = _scroll.Offset.Y;
        PseudoClasses.Set(":scrolled", offset > 1);
        if (Fab is ExtendedFab fab && Math.Abs(offset - _lastOffset) > 4)
            fab.IsExtended = offset < _lastOffset || offset <= 0;
        _lastOffset = offset;
    }

    private void OnRefreshRequested(object? sender, RefreshRequestedEventArgs e)
    {
        if (RefreshCommand is null)
        {
            e.GetDeferral().Complete();
            return;
        }
        PullToRefresh.Run(RefreshCommand, e);
    }
}
