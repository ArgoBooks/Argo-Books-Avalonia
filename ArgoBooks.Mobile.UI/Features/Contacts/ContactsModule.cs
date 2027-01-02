using System.Runtime.CompilerServices;
using ArgoBooks.Mobile.UI.Navigation;

namespace ArgoBooks.Mobile.UI.Features.Contacts;

internal static class ContactsModule
{
    public const string CustomersRoute = "customers";
    public const string SuppliersRoute = "suppliers";
    public const string ProductsRoute = "products";
    public const string QuotesRoute = "quotes";

    [ModuleInitializer]
    internal static void Register()
    {
        Routes.Register(CustomersRoute, _ => new ContactListPage(new CustomersViewModel()), RouteKind.Page, ContactsText.Customers);
        Routes.Register(SuppliersRoute, _ => new ContactListPage(new SuppliersViewModel()), RouteKind.Page, ContactsText.Suppliers);
        Routes.Register(ProductsRoute, _ => new ContactListPage(new ProductsViewModel()), RouteKind.Page, ContactsText.Products);
        Routes.Register(QuotesRoute, _ => new ContactListPage(new QuotesViewModel()), RouteKind.Page, ContactsText.Quotes);
        Routes.Register("customer/{id}", r => new ContactDetailPage(new CustomerViewModel(r.Get("id") ?? string.Empty)), RouteKind.Page, ContactsText.Customer);
        Routes.Register("supplier/{id}", r => new ContactDetailPage(new SupplierViewModel(r.Get("id") ?? string.Empty)), RouteKind.Page, ContactsText.Supplier);
        Routes.Register("product/{id}", r => new ContactDetailPage(new ProductViewModel(r.Get("id") ?? string.Empty)), RouteKind.Page, ContactsText.Product);
        Routes.Register("quote/{id}", r => new ContactDetailPage(new QuoteViewModel(r.Get("id") ?? string.Empty)), RouteKind.Page, ContactsText.Quote);

        ContactsScreens.Register();
    }
}
