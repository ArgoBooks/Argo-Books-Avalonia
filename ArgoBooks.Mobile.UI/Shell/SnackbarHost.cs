using ArgoBooks.Mobile.UI.Navigation;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Transformation;
using Avalonia.Threading;

namespace ArgoBooks.Mobile.UI.Shell;

/// <summary>One short message at a time just above the bottom bar, queued, with an optional action; reach it through MobileApp.Snackbars.</summary>
public sealed class SnackbarHost : Panel
{
    private readonly Queue<Request> _queue = new();
    private Border? _current;
    private DispatcherTimer? _timer;
    private Point? _dragStart;

    public SnackbarHost()
    {
        IsHitTestVisible = false;
        VerticalAlignment = VerticalAlignment.Bottom;
    }

    /// <summary>Shows a message for 4 seconds (6 with an action).</summary>
    public void Show(string message, string? actionText = null, Action? action = null, Geometry? icon = null, TimeSpan? duration = null)
    {
        _queue.Enqueue(new Request(message, actionText, action, icon, duration));
        if (_current is null)
            ShowNext();
    }

    /// <summary>Shows a message and leaves it up (no timer), for screenshots of a snackbar state.</summary>
    public void ShowAndKeep(string message, string? actionText = null, Geometry? icon = null) =>
        Show(message, actionText, null, icon, TimeSpan.MaxValue);

    public void DismissCurrent() => Hide(animate: true);

    private void ShowNext()
    {
        if (_queue.Count == 0)
            return;
        var request = _queue.Dequeue();
        var bar = Build(request);
        _current = bar;
        Children.Add(bar);
        IsHitTestVisible = true;

        if (Motion.Enabled)
        {
            bar.Opacity = 0;
            bar.RenderTransform = TransformOperations.Parse("translateY(16px)");
            bar.Transitions =
            [
                new DoubleTransition { Property = OpacityProperty, Duration = Motion.Exit, Easing = Motion.Decelerate },
                new TransformOperationsTransition { Property = RenderTransformProperty, Duration = Motion.Exit, Easing = Motion.Decelerate }
            ];
            Dispatcher.UIThread.Post(() =>
            {
                bar.Opacity = 1;
                bar.RenderTransform = TransformOperations.Parse("translateY(0px)");
            }, DispatcherPriority.Render);
        }

        var shownFor = request.Duration ?? TimeSpan.FromSeconds(request.ActionText is null ? 4 : 6);
        if (shownFor != TimeSpan.MaxValue)
        {
            _timer = new DispatcherTimer { Interval = shownFor };
            _timer.Tick += (_, _) => Hide(animate: true);
            _timer.Start();
        }
    }

    private void Hide(bool animate)
    {
        _timer?.Stop();
        _timer = null;
        if (_current is not { } bar)
            return;
        _current = null;
        if (animate && Motion.Enabled)
        {
            bar.Opacity = 0;
            DispatcherTimer.RunOnce(() => Finish(bar), Motion.Exit);
        }
        else
        {
            Finish(bar);
        }
    }

    private void Finish(Border bar)
    {
        Children.Remove(bar);
        IsHitTestVisible = _current is not null;
        ShowNext();
    }

    private Border Build(Request request)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), VerticalAlignment = VerticalAlignment.Center };
        if (request.Icon is not null)
        {
            var icon = new PathIcon { Data = request.Icon, Width = 20, Height = 20, Margin = new Thickness(0, 0, 12, 0) };
            icon.Bind(TemplatedControl.ForegroundProperty, this.GetResourceObservable("OnInverseBrush"));
            grid.Children.Add(icon);
        }
        var text = new TextBlock
        {
            Text = request.Message,
            Classes = { "callout" },
            TextWrapping = TextWrapping.Wrap,
            MaxLines = 2,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center
        };
        text.Bind(TextBlock.ForegroundProperty, this.GetResourceObservable("OnInverseBrush"));
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);

        if (request.ActionText is not null)
        {
            var action = new Button
            {
                Content = request.ActionText,
                Margin = new Thickness(8, -8, -8, -8),
                VerticalAlignment = VerticalAlignment.Center
            };
            action.Bind(Button.ThemeProperty, this.GetResourceObservable("SnackbarActionButton"));
            action.Click += (_, _) =>
            {
                request.Action?.Invoke();
                Hide(animate: true);
            };
            Grid.SetColumn(action, 2);
            grid.Children.Add(action);
        }

        var bar = new Border
        {
            Child = grid,
            MinHeight = 48,
            MaxWidth = 560,
            Padding = new Thickness(16, 12),
            Margin = new Thickness(16, 0),
            CornerRadius = new CornerRadius(12),
            VerticalAlignment = VerticalAlignment.Bottom
        };
        bar.Bind(Border.BackgroundProperty, this.GetResourceObservable("InverseSurfaceBrush"));
        bar.Bind(Border.BoxShadowProperty, this.GetResourceObservable("ShadowMenu"));
        bar.PointerPressed += (_, e) =>
        {
            _dragStart = e.GetPosition(this);
            bar.Transitions = null;
        };
        bar.PointerMoved += (_, e) =>
        {
            if (_dragStart is { } start)
                bar.RenderTransform = TransformOperations.Parse($"translateX({(e.GetPosition(this).X - start.X).ToString(System.Globalization.CultureInfo.InvariantCulture)}px)");
        };
        bar.PointerReleased += (_, e) =>
        {
            if (_dragStart is not { } start)
                return;
            _dragStart = null;
            if (Math.Abs(e.GetPosition(this).X - start.X) > bar.Bounds.Width / 3)
                Hide(animate: false);
            else
                bar.RenderTransform = TransformOperations.Parse("translateX(0px)");
        };
        return bar;
    }

    private sealed record Request(string Message, string? ActionText, Action? Action, Geometry? Icon, TimeSpan? Duration);
}
