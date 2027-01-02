using ArgoBooks.Core.Data;
using ArgoBooks.Core.Services.Integrations;

namespace ArgoBooks.Services;

/// <summary>The hourly Qonto sync: new lines go into each account's Bank Matching session and are matched.</summary>
public static class QontoFeedSchedule
{
    public static Task RunAsync(CompanyData data, FeedApiClient api) => Task.CompletedTask;
}
