using ArgoBooks.Mobile.UI.Navigation;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Markup.Xaml;

namespace ArgoBooks.Mobile.UI.Features.Home;

/// <summary>Global search, opened from the search icon in Home's title row.</summary>
public partial class SearchPage : UserControl, INavigationAware
{
    public SearchPage()
    {
        AvaloniaXamlLoader.Load(this);
        if (this.FindControl<TextBox>("Box") is { } box)
            box.KeyDown += OnBoxKeyDown;
    }

    void INavigationAware.OnNavigatedTo(RouteRequest request) => FocusBox();

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        FocusBox();
    }

    // The keyboard comes up with the page, the way a search field in a top bar behaves.
    private void FocusBox()
    {
        if (this.FindControl<TextBox>("Box") is { } box && TopLevel.GetTopLevel(box) is not null)
        {
            box.Focus();
            box.CaretIndex = box.Text?.Length ?? 0;
        }
    }

    private void OnBoxKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && DataContext is SearchViewModel model)
        {
            model.SubmitCommand.Execute(null);
            e.Handled = true;
        }
    }
}
