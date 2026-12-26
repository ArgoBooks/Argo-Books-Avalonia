using ArgoBooks.Mobile.UI.Controls;
using ArgoBooks.Mobile.UI.Navigation;
using ArgoBooks.Mobile.UI.Shell;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;

namespace ArgoBooks.Mobile.UI.Features.Transactions;

/// <summary>The All tab's add button: an expense or revenue.</summary>
public sealed class AddChoiceSheet : StackPanel, ISheetPage
{
    public AddChoiceSheet()
    {
        Margin = new Thickness(-16, 0, -16, 0);
        Add(Icons.ShoppingBag, "Add expense", "Type in a purchase or bill", Routes.NewExpense);
        Add(Icons.Payments, "Add revenue", "Record money that came in", Routes.NewRevenue);
    }

    public SheetOptions SheetOptions { get; } = new() { Title = "Add" };

    private void Add(Geometry icon, string title, string subtitle, string route)
    {
        var row = new ListRow { Title = title, Subtitle = subtitle, Icon = icon, IconTint = -1, HorizontalAlignment = HorizontalAlignment.Stretch };
        row.Click += (_, _) => MobileApp.Sheets.Close(route);
        Children.Add(row);
    }
}

