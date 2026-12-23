using ArgoBooks.Mobile.UI.Controls;
using Avalonia.Markup.Xaml;

namespace ArgoBooks.Mobile.UI.Features.Contacts;

/// <summary>The page every contacts detail screen uses: header block, contact card, facts, lines, sections and notes.</summary>
public partial class ContactDetailPage : DetailPage
{
    public ContactDetailPage()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public ContactDetailPage(ContactDetailViewModel model) : this()
    {
        DataContext = model;
    }
}
