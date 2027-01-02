using ArgoBooks.Mobile.UI.Controls;
using ArgoBooks.Mobile.UI.Navigation;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using ArgoBooks.Mobile.UI.Localization;

namespace ArgoBooks.Mobile.UI.Shell;

/// <summary>The four tabs, each with its own back stack, over the bottom bar with the raised Scan button in the middle.</summary>
public sealed class ShellView : Grid
{
    private readonly Navigator _navigator;
    private readonly PageStackHost[] _stacks = new PageStackHost[4];
    private readonly bool[] _started = new bool[4];
    private readonly NavItem[] _items;
    private readonly Panel _tabs = new();
    private readonly Border _bar;

    internal ShellView(Navigator navigator)
    {
        _navigator = navigator;
        RowDefinitions = new RowDefinitions("*,Auto");
        for (var i = 0; i < _stacks.Length; i++)
        {
            _stacks[i] = new PageStackHost { IsVisible = false };
            _tabs.Children.Add(_stacks[i]);
        }
        Children.Add(_tabs);
        SafeArea.SetInsets(_tabs, new Thickness(0, 0, 0, CaptureRise));

        _items =
        [
            new NavItem { Label = "Home".Translate(), Icon = Icons.NavHome, ActiveIcon = Icons.NavHomeActive },
            new NavItem { Label = "Transactions".Translate(), Icon = Icons.NavTransactions, ActiveIcon = Icons.NavTransactionsActive },
            new NavItem { Label = "Invoices".Translate(), Icon = Icons.NavInvoices, ActiveIcon = Icons.NavInvoicesActive },
            new NavItem { Label = "More".Translate(), Icon = Icons.NavMore, ActiveIcon = Icons.NavMore }
        ];
        for (var i = 0; i < _items.Length; i++)
        {
            var tab = (ShellTab)i;
            _items[i].Click += (_, _) => _navigator.TabTapped(tab);
        }

        Capture = new CaptureButton
        {
            VerticalAlignment = VerticalAlignment.Top,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, -34, 0, 0)
        };
        Capture.Click += (_, _) => _navigator.Open(Routes.Scan);
        Capture.LongPressed += (_, _) => _navigator.Open(Routes.QuickAdd);
        var scanLabel = new TextBlock
        {
            Text = "Scan".Translate(),
            Classes = { "label", "regular" },
            FontWeight = FontWeight.Medium,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 40, 0, 0),
            IsHitTestVisible = false
        };
        scanLabel.Bind(TextBlock.ForegroundProperty, this.GetResourceObservable("TextSecondaryBrush"));

        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*,*,*,*"), Height = 64 };
        AddAt(row, _items[0], 0);
        AddAt(row, _items[1], 1);
        AddAt(row, scanLabel, 2);
        AddAt(row, Capture, 2);
        AddAt(row, _items[2], 3);
        AddAt(row, _items[3], 4);

        _bar = new Border
        {
            BorderThickness = new Thickness(0, 1, 0, 0),
            Child = new SafeAreaDecorator { Edges = SafeEdges.Bottom | SafeEdges.Left | SafeEdges.Right, Child = row }
        };
        _bar.Bind(Border.BackgroundProperty, this.GetResourceObservable("SurfaceBrush"));
        _bar.Bind(Border.BorderBrushProperty, this.GetResourceObservable("DividerBrush"));
        _bar.SizeChanged += (_, _) => BarHeightChanged?.Invoke(this, EventArgs.Empty);
        SetRow(_bar, 1);
        Children.Add(_bar);
    }

    public CaptureButton Capture { get; }

    public ShellTab CurrentTab { get; private set; } = ShellTab.Home;

    public PageStackHost Current => _stacks[(int)CurrentTab];

    /// <summary>How far the capture button rises above the bar; tab pages see it as their bottom inset.</summary>
    public const double CaptureRise = 34;

    public double BarHeight => _bar.Bounds.Height > 0 ? _bar.Bounds.Height : 64 + SafeArea.GetInsets(this).Bottom;

    public event EventHandler? BarHeightChanged;

    /// <summary>The number on the Scan button: receipts saved on the phone and still waiting to send.</summary>
    public int WaitingCount
    {
        get => Capture.BadgeCount;
        set => Capture.BadgeCount = value;
    }

    public PageStackHost Stack(ShellTab tab)
    {
        EnsureStarted(tab);
        return _stacks[(int)tab];
    }

    public void SwitchTab(ShellTab tab)
    {
        EnsureStarted(tab);
        var previous = CurrentTab;
        CurrentTab = tab;
        for (var i = 0; i < _stacks.Length; i++)
        {
            _stacks[i].IsVisible = i == (int)tab;
            _items[i].IsActive = i == (int)tab;
        }
        if (previous != tab && Motion.Enabled)
        {
            var shown = _stacks[(int)tab];
            shown.Opacity = 0;
            shown.Transitions ??= [new Avalonia.Animation.DoubleTransition { Property = OpacityProperty, Duration = Motion.Short, Easing = Motion.Standard }];
            Avalonia.Threading.Dispatcher.UIThread.Post(() => shown.Opacity = 1, Avalonia.Threading.DispatcherPriority.Render);
        }
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        // The bar pads the gesture area itself; what covers a tab page's bottom edge is the capture button rising above the bar.
        if (change.Property == SafeArea.InsetsProperty)
        {
            var insets = SafeArea.GetInsets(this);
            SafeArea.SetInsets(_tabs, new Thickness(insets.Left, insets.Top, insets.Right, CaptureRise));
        }
    }

    private void EnsureStarted(ShellTab tab)
    {
        var index = (int)tab;
        if (_started[index])
            return;
        _started[index] = true;
        _stacks[index].SetRoot(_navigator.CreateTabRoot(tab), RouteRequest.Parse(Navigator.RouteFor(tab)));
    }

    private static void AddAt(Grid grid, Control child, int column)
    {
        SetColumn(child, column);
        grid.Children.Add(child);
    }
}
