using ArgoBooks.Mobile.UI.Controls;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace ArgoBooks.Mobile.UI.Features.Contacts;

/// <summary>The page every contacts list uses: fixed search and chips over a virtualized list in one card.</summary>
public partial class ContactListPage : DetailPage
{
    public ContactListPage()
    {
        AvaloniaXamlLoader.Load(this);
        var scroll = this.FindControl<ScrollViewer>("ListScroll")!;
        var edge = this.FindControl<Border>("HeaderEdge")!;
        scroll.ScrollChanged += (_, _) => edge.IsVisible = scroll.Offset.Y > 1;
    }

    public ContactListPage(ContactListViewModel model) : this()
    {
        DataContext = model;
    }

    /// <summary>The list's own scroller, which the renderer scrolls to show the edge under the header.</summary>
    public ScrollViewer ListScroller => this.FindControl<ScrollViewer>("ListScroll")!;
}
