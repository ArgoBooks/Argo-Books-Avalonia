using ArgoBooks.Mobile.UI.Controls;
using ArgoBooks.Mobile.UI.Navigation;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace ArgoBooks.Mobile.UI.Features.Transactions;

public partial class TransactionsPage : TabPage
{
    public TransactionsPage() : this(new TransactionsViewModel())
    {
    }

    public TransactionsPage(TransactionsViewModel model)
    {
        DataContext = model;
        AvaloniaXamlLoader.Load(this);
        if (this.FindControl<Banner>("NoticeBanner") is { } banner)
        {
            banner.Dismissed += async (_, _) =>
            {
                await model.DismissNoticeCommand.ExecuteAsync(null);
                // The banner hides itself when closed; the next notice needs it back.
                banner.IsVisible = true;
            };
        }
    }

    public TransactionsViewModel Model => (TransactionsViewModel)DataContext!;

    internal static TransactionsPage Create(RouteRequest request) => new(new TransactionsViewModel());
}
