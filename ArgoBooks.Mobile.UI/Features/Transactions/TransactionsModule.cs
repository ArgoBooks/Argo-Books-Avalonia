using System.Runtime.CompilerServices;
using ArgoBooks.Mobile.UI.Navigation;

namespace ArgoBooks.Mobile.UI.Features.Transactions;

/// <summary>The routes this feature owns, for other features to open by name.</summary>
public static class TransactionRoutes
{
    /// <summary>Full-screen photos: the parameter is the list of paths, "?start=n" the one shown first.</summary>
    public const string Viewer = "viewer";

    public static string Segment(TransactionSegment segment) => segment switch
    {
        TransactionSegment.MoneyIn => Routes.Transactions + "?segment=in",
        TransactionSegment.MoneyOut => Routes.Transactions + "?segment=out",
        _ => Routes.Transactions
    };

    public static string AttachReceipt(string transactionId, bool isRevenue) =>
        $"{Routes.Scan}?attachTo={Uri.EscapeDataString(transactionId)}&kind={(isRevenue ? "revenue" : "expense")}";
}

internal static class TransactionsModule
{
    [ModuleInitializer]
    internal static void Register()
    {
        Routes.Register(Routes.Transactions, _ => new TransactionsPage(new TransactionsViewModel()), RouteKind.Page, "Transactions");
        Routes.Register("transaction/{id}", TransactionDetailPage.ForTransaction, RouteKind.Page, "Transaction");
        Routes.Register("pending/{id}", TransactionDetailPage.ForPending, RouteKind.Page, "Transaction");
        Routes.Register(TransactionRoutes.Viewer, ViewerPage.Create, RouteKind.FullScreen, "Photo");
        TransactionsScreens.Register();
    }
}
