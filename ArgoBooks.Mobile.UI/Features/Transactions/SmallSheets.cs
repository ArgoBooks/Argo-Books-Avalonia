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

/// <summary>A confirmation: one sentence on what happens, then the action and Cancel.</summary>
public sealed class ConfirmSheet : StackPanel, ISheetPage
{
    public ConfirmSheet(ConfirmSheetModel model)
    {
        SheetOptions = new SheetOptions { Title = model.Title, IsTask = true };
        Spacing = 12;
        Children.Add(new TextBlock { Text = model.Message, TextWrapping = TextWrapping.Wrap, Classes = { "body", "secondary" }, Margin = new Thickness(0, 0, 0, 8) });
        var confirm = new Button
        {
            Content = model.ConfirmText,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Theme = Resource(model.IsDestructive ? "DestructiveButton" : "PrimaryButton")
        };
        confirm.Click += (_, _) => MobileApp.Sheets.Close(true);
        var cancel = new Button { Content = model.CancelText, HorizontalAlignment = HorizontalAlignment.Stretch, Theme = Resource("OutlineButton") };
        cancel.Click += (_, _) => MobileApp.Sheets.Close(false);
        Children.Add(confirm);
        Children.Add(cancel);
    }

    public SheetOptions SheetOptions { get; }

    private static ControlTheme? Resource(string key) =>
        Application.Current?.TryFindResource(key, out var value) == true ? value as ControlTheme : null;
}
