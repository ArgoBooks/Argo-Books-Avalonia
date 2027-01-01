using ArgoBooks.ViewModels;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;

namespace ArgoBooks.FeedScreens;

/// <summary>What a screen gets: ways to put a page, a window or a strip in front of the app.</summary>
internal sealed class ScreenContext(AppSession session, bool isDark)
{
    public Window Window => session.Window;

    /// <summary>The company file the app has open, as the business the screen shows.</summary>
    public ArgoBooks.Core.Data.CompanyData Data => App.CompanyManager!.CompanyData!;

    /// <summary>Makes the open company one of the design's three businesses.</summary>
    public void Use(SampleBusiness business) => session.Dress(business);

    public bool IsDark => isDark;

    /// <summary>The app shell's view model, for opening the app's own windows, such as <c>Shell.SettingsModalViewModel</c>.</summary>
    public AppShellViewModel Shell => session.Shell;

    /// <summary>Goes to one of the app's own pages, such as "Expenses", as the sidebar would.</summary>
    public void ShowAppPage(string pageName) => session.ShowAppPage(pageName);

    /// <summary>Adds a view of windows to the app's window layer above the page.</summary>
    public T AddModals<T>(T modals) where T : Control => session.AddModals(modals);

    /// <summary>Runs after the picture is taken, to close an app window the screen opened through its own view model.</summary>
    public void OnDone(Action cleanUp) => session.OnDone(cleanUp);

    public Task WaitAsync(int milliseconds) => Task.Delay(milliseconds);

    /// <summary>Every visible control of this type, front-most last.</summary>
    public IEnumerable<T> All<T>() where T : Visual =>
        Window.GetVisualDescendants().OfType<T>().Where(v => v.IsEffectivelyVisible);

    /// <summary>The front-most visible piece of text that reads exactly this.</summary>
    public TextBlock Text(string text) =>
        All<TextBlock>().LastOrDefault(t => t.Bounds.Width > 0 && TextOf(t) == text)
        ?? throw new InvalidOperationException($"Nothing on screen says \"{text}\".");

    /// <summary>Clicks the middle of the front-most text that reads exactly this, as a mouse would.</summary>
    public void Click(string text)
    {
        var block = Text(text);
        var at = block.TranslatePoint(new Point(block.Bounds.Width / 2, block.Bounds.Height / 2), Window)
                 ?? throw new InvalidOperationException($"\"{text}\" is not on screen.");
        Window.MouseMove(at);
        Window.MouseDown(at, MouseButton.Left);
        Window.MouseUp(at, MouseButton.Left);
    }

    /// <summary>Scrolls every visible scroll area inside <paramref name="within"/> (or the whole window) to its end.</summary>
    public void ScrollToEnd(Visual? within = null)
    {
        foreach (var scroller in (within ?? Window).GetVisualDescendants().OfType<ScrollViewer>().Where(v => v.IsEffectivelyVisible))
            scroller.Offset = new Vector(scroller.Offset.X, Math.Max(0, scroller.Extent.Height - scroller.Viewport.Height));
    }

    /// <summary>Scrolls the area holding this text until the text is at its top.</summary>
    public void ScrollTo(string text)
    {
        var block = Text(text);
        var scroller = block.FindAncestorOfType<ScrollViewer>() ?? throw new InvalidOperationException($"\"{text}\" is not in a scroll area.");
        var top = block.TranslatePoint(default, scroller.Content as Visual ?? scroller)?.Y ?? 0;
        scroller.Offset = new Vector(scroller.Offset.X, Math.Max(0, top - 16));
    }

    public static string TextOf(TextBlock block) =>
        block.Text ?? (block.Inlines == null ? "" : string.Concat(block.Inlines.OfType<Run>().Select(r => r.Text)));
}
