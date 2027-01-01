using ArgoBooks.Core.Data;
using ArgoBooks.Core.Services.Payroll;

namespace ArgoBooks.ViewModels;

/// <summary>The Square, Wise and Qonto tabs under Integrations.</summary>
public partial class SettingsModalViewModel
{
    // The countries Square sells its card readers and pays out in.
    private static readonly HashSet<string> SquareCountries = ["CAN", "USA", "GBR", "IRL", "FRA", "ESP", "AUS", "JPN"];

    // The countries Qonto opens business accounts in.
    private static readonly HashSet<string> QontoCountries = ["FRA", "DEU", "ITA", "ESP", "AUT", "BEL", "NLD", "PRT"];

    public SquareFeedViewModel SquareFeed { get; } = new();

    public BankFeedViewModel WiseFeed { get; } = new(BankFeedProvider.Wise);

    public BankFeedViewModel QontoFeed { get; } = new(BankFeedProvider.Qonto);

    public bool IsSquareTabVisible => InCountries(SquareCountries);

    public bool IsQontoTabVisible => InCountries(QontoCountries);

    private static bool InCountries(HashSet<string> countries) =>
        CraFormat.Alpha3Country(App.CompanyManager?.CompanyData?.Settings.Company.Country) is { } code && countries.Contains(code);

    /// <summary>Reads each connection from the company file, as of the moment given.</summary>
    public void LoadFeeds(CompanyData? data, DateTime now)
    {
        if (data == null)
            return;
        foreach (var feed in new FeedConnectionViewModel[] { SquareFeed, WiseFeed, QontoFeed })
        {
            feed.IsReadOnly = IsSampleCompany;
            feed.Refresh(data, now);
        }
        OnPropertyChanged(nameof(IsSquareTabVisible));
        OnPropertyChanged(nameof(IsQontoTabVisible));
    }
}
