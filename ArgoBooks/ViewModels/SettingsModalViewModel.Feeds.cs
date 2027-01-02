using ArgoBooks.Core.Data;
using ArgoBooks.Core.Services;

namespace ArgoBooks.ViewModels;

/// <summary>The Square, Wise and Qonto tabs under Integrations.</summary>
public partial class SettingsModalViewModel
{
    public SquareFeedViewModel SquareFeed { get; } = new();

    public BankFeedViewModel WiseFeed { get; } = new(BankFeedProvider.Wise);

    public BankFeedViewModel QontoFeed { get; } = new(BankFeedProvider.Qonto);

    public bool IsSquareTabVisible => FeedsRelease.IsSquareOfferedTo(App.CompanyManager?.CompanyData);

    public bool IsWiseTabVisible => FeedsRelease.IsWiseOfferedTo(App.CompanyManager?.CompanyData);

    public bool IsQontoTabVisible => FeedsRelease.IsQontoOfferedTo(App.CompanyManager?.CompanyData);

    private IEnumerable<FeedConnectionViewModel> Feeds => [SquareFeed, WiseFeed, QontoFeed];

    /// <summary>Reads each connection from the company file, as of the moment given.</summary>
    public void LoadFeeds(CompanyData? data, DateTime now)
    {
        OnPropertyChanged(nameof(IsSquareTabVisible));
        OnPropertyChanged(nameof(IsWiseTabVisible));
        OnPropertyChanged(nameof(IsQontoTabVisible));
        if (data == null || !FeedsRelease.Ready)
            return;
        foreach (var feed in Feeds)
        {
            feed.IsReadOnly = IsSampleCompany;
            feed.Refresh(data, now);
        }
    }

    private bool FeedSettingsChanged =>
        FeedsRelease.Ready && App.CompanyManager?.CompanyData is { } data && !IsSampleCompany && Feeds.Any(f => f.HasChanges(data));

    private void SaveFeedSettings(CompanyData? data)
    {
        if (data == null || !FeedsRelease.Ready || IsSampleCompany)
            return;
        foreach (var feed in Feeds)
            feed.Apply(data);
    }
}
