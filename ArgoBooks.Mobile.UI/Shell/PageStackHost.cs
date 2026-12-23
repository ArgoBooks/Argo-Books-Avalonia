using ArgoBooks.Mobile.UI.Navigation;
using Avalonia.Animation;
using Avalonia.Controls;

namespace ArgoBooks.Mobile.UI.Shell;

/// <summary>One back stack of pages with slide transitions; pages below the top stay alive so going back is instant.</summary>
public class PageStackHost : TransitioningContentControl
{
    private readonly List<(Control Page, RouteRequest Request)> _stack = [];

    public int Depth => _stack.Count;

    public Control? Top => _stack.Count > 0 ? _stack[^1].Page : null;

    public RouteRequest? TopRequest => _stack.Count > 0 ? _stack[^1].Request : null;

    public IReadOnlyList<Control> Pages => _stack.Select(e => e.Page).ToList();

    public event EventHandler? StackChanged;

    protected override Type StyleKeyOverride => typeof(TransitioningContentControl);

    public void SetRoot(Control page, RouteRequest request)
    {
        foreach (var (old, _) in _stack)
            Close(old);
        _stack.Clear();
        _stack.Add((page, request));
        Show(page, null, reversed: false);
        Notify(page, request);
    }

    public void Push(Control page, RouteRequest request, IPageTransition? transition)
    {
        if (Top is { } covered)
            Leave(covered);
        _stack.Add((page, request));
        Show(page, transition, reversed: false);
        Notify(page, request);
    }

    /// <summary>Removes the top page; false when only the root is left.</summary>
    public bool Pop(IPageTransition? transition)
    {
        if (_stack.Count <= 1)
            return false;
        var (popped, _) = _stack[^1];
        _stack.RemoveAt(_stack.Count - 1);
        Close(popped);
        var (page, request) = _stack[^1];
        Show(page, transition, reversed: true);
        Notify(page, request);
        return true;
    }

    public void PopToRoot(bool animate)
    {
        if (_stack.Count <= 1)
            return;
        for (var i = _stack.Count - 1; i >= 1; i--)
            Close(_stack[i].Page);
        _stack.RemoveRange(1, _stack.Count - 1);
        var (page, request) = _stack[0];
        Show(page, animate ? Motion.Push : null, reversed: true);
        Notify(page, request);
    }

    /// <summary>Empties the stack, sliding the last page away.</summary>
    public void Clear(IPageTransition? transition = null)
    {
        if (_stack.Count == 0)
            return;
        foreach (var (page, _) in _stack)
            Close(page);
        _stack.Clear();
        Show(null, transition, reversed: true);
    }

    /// <summary>Hands a request to the page on top again, such as a tab root opened with new arguments.</summary>
    public void NotifyTop(RouteRequest request)
    {
        if (_stack.Count == 0)
            return;
        _stack[^1] = (_stack[^1].Page, request);
        Notify(_stack[^1].Page, request);
    }

    private void Show(Control? page, IPageTransition? transition, bool reversed)
    {
        PageTransition = transition;
        IsTransitionReversed = reversed;
        Content = page;
        StackChanged?.Invoke(this, EventArgs.Empty);
    }

    private static void Notify(Control page, RouteRequest request)
    {
        (page as INavigationAware)?.OnNavigatedTo(request);
        if (!ReferenceEquals(page.DataContext, page))
            (page.DataContext as INavigationAware)?.OnNavigatedTo(request);
    }

    private static void Leave(Control page)
    {
        (page as INavigationAware)?.OnNavigatedFrom();
        if (!ReferenceEquals(page.DataContext, page))
            (page.DataContext as INavigationAware)?.OnNavigatedFrom();
    }

    private static void Close(Control page)
    {
        Leave(page);
        (page as INavigationAware)?.OnClosed();
        if (!ReferenceEquals(page.DataContext, page))
            (page.DataContext as INavigationAware)?.OnClosed();
    }
}
