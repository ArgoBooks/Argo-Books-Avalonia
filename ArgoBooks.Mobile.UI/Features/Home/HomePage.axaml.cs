using System.ComponentModel;
using ArgoBooks.Mobile.UI.Controls;
using ArgoBooks.Mobile.UI.Navigation;
using ArgoBooks.Mobile.UI.ViewModels;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using ArgoBooks.Mobile.UI.Localization;

namespace ArgoBooks.Mobile.UI.Features.Home;

public partial class HomePage : TabPage, INavigationAware
{
    private HomeViewModel? _model;
    private double _savedOffset;

    public HomePage()
    {
        AvaloniaXamlLoader.Load(this);
        DataContextChanged += (_, _) => Watch(DataContext as HomeViewModel);
    }

    /// <summary>Where the waiting-to-send strip starts, less the compact bar, for renders that scroll to it.</summary>
    public double OutboxTop => OffsetOf("OutboxStrip");

    /// <summary>Where the cash flow card starts, less the compact bar.</summary>
    public double CashFlowTop => OffsetOf("CashFlowSection");

    void INavigationAware.OnNavigatedFrom() => _savedOffset = ScrollViewer?.Offset.Y ?? 0;

    void INavigationAware.OnNavigatedTo(RouteRequest request)
    {
        // A page pushed over Home takes it out of the window, so its place in the scroll is put back once it is laid out again.
        if (_savedOffset <= 0)
            return;
        var offset = _savedOffset;
        Dispatcher.UIThread.Post(() =>
        {
            if (ScrollViewer is { } scroller && scroller.Offset.Y < 1)
                scroller.Offset = new Vector(0, offset);
        }, DispatcherPriority.Loaded);
    }

    /// <summary>Scrolls once the page has its full height, as a thumb would.</summary>
    public void ScrollOnceLaidOut(Func<double> offset)
    {
        LayoutUpdated += Once;

        void Once(object? sender, EventArgs e)
        {
            if (ScrollViewer is not { } scroller || scroller.Extent.Height <= scroller.Viewport.Height)
                return;
            LayoutUpdated -= Once;
            scroller.Offset = new Vector(0, Math.Min(offset(), scroller.Extent.Height - scroller.Viewport.Height));
        }
    }

    private double OffsetOf(string name)
    {
        if (this.FindControl<Control>(name) is not { } target || ScrollViewer?.Content is not Visual content)
            return 0;
        var top = target.TranslatePoint(default, content)?.Y ?? 0;
        return Math.Max(0, top - 112);
    }

    private void Watch(HomeViewModel? model)
    {
        if (_model is not null)
            _model.PropertyChanged -= OnModelChanged;
        _model = model;
        if (model is not null)
            model.PropertyChanged += OnModelChanged;
        ShowNotice();
    }

    private void OnModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(HomeViewModel.Notice))
            ShowNotice();
    }

    // A new banner for each notice, so one closed earlier never hides the next.
    private void ShowNotice()
    {
        if (this.FindControl<Panel>("NoticeHost") is not { } host)
            return;
        host.Children.Clear();
        if (_model is not { Notice: { } notice } model)
            return;
        var banner = new Banner
        {
            Text = notice.Text,
            Icon = notice.Icon,
            Kind = notice.Tone,
            ActionText = notice.ActionText,
            CanDismiss = notice.CanDismiss,
            Command = model.NoticeActionCommand
        };
        banner.Dismissed += (_, _) => model.DismissNotice(notice);
        host.Children.Add(banner);
    }
}
