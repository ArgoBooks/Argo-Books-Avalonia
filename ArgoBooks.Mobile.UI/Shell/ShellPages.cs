using System.Runtime.CompilerServices;
using ArgoBooks.Mobile.UI.Controls;
using ArgoBooks.Mobile.UI.Navigation;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;

namespace ArgoBooks.Mobile.UI.Shell;

/// <summary>Stand-in pages for routes no feature has registered yet, so every route opens something.</summary>
public static class PlaceholderPage
{
    public static Control ForTab(ShellTab tab)
    {
        var rows = new StackPanel { Spacing = 0, Margin = new Thickness(0, 4) };
        for (var i = 0; i < 6; i++)
            rows.Children.Add(new SkeletonRow());
        return new TabPage
        {
            Title = Routes.FallbackTitle(Navigator.RouteFor(tab)),
            Content = new StackPanel
            {
                Margin = new Thickness(16, 0),
                Spacing = 12,
                Children = { new ListCard { Content = rows } }
            }
        };
    }

    public static Control ForRoute(RouteRequest request, bool fullScreen) => new DetailPage
    {
        Title = Routes.FallbackTitle(request.Path),
        ShowClose = fullScreen,
        Content = new EmptyState
        {
            Icon = Icons.Inbox,
            Title = "On its way",
            Message = request.Route,
            Margin = new Thickness(16, 64, 16, 16)
        }
    };
}

/// <summary>The long-press menu of the Scan button.</summary>
public sealed class QuickAddSheet : StackPanel, ISheetPage
{
    public QuickAddSheet()
    {
        Spacing = 0;
        Margin = new Thickness(-16, 0, -16, 0);
        Add(Icons.ShoppingBag, "Add expense", "Type in a purchase or bill", Routes.NewExpense, 0);
        Add(Icons.Payments, "Add revenue", "Record money that came in", Routes.NewRevenue, 4);
        Add(Icons.RequestQuote, "New invoice", "Your computer sends it", Routes.NewInvoice, 1);
        Add(Icons.DirectionsCar, "Log a trip", "Distance for mileage", Routes.NewTrip, 5);
        Add(Icons.UploadFile, "Import a photo or PDF", "From your gallery or files", Routes.Import, 2);
    }

    public SheetOptions SheetOptions { get; } = new() { Title = "Add" };

    private void Add(Avalonia.Media.Geometry icon, string title, string subtitle, string route, int tint)
    {
        var row = new ListRow { Title = title, Subtitle = subtitle, Icon = icon, IconTint = -1, HorizontalAlignment = HorizontalAlignment.Stretch };
        row.Click += (_, _) =>
        {
            MobileApp.Sheets.Close();
            MobileApp.Navigator.Open(route);
        };
        Children.Add(row);
    }
}

internal static class ShellModule
{
    [ModuleInitializer]
    internal static void Register()
    {
        Routes.Register(Routes.QuickAdd, _ => new QuickAddSheet(), RouteKind.Sheet);
    }
}
