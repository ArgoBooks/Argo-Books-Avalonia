using ArgoBooks.Localization;
using ArgoBooks.ViewModels;

namespace ArgoBooks;

/// <summary>The Square banner on the Revenue page, shown by the hourly check.</summary>
public partial class App
{
    private static int _lastSquareNotified;

    /// <summary>Shows what Square has waiting on the Revenue page, with one notification each time the count changes.</summary>
    internal static void ShowSquareBanner(int days, int payouts)
    {
        _revenuePageViewModel?.ShowSquareBanner(days, payouts);
        var count = days + payouts;
        if (count > 0 && count != _lastSquareNotified)
            AddNotification(
                "Square".Translate(),
                "New Square sales are ready to bring in.".Translate(),
                NotificationType.Info,
                () => _ = OpenRevenueImportAsync(revenue => revenue.ReviewSquareFromBannerCommand));
        _lastSquareNotified = count;
    }
}
