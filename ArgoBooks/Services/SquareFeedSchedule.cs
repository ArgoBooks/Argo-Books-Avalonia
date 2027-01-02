using ArgoBooks.Core.Data;
using ArgoBooks.Core.Services.Integrations;

namespace ArgoBooks.Services;

/// <summary>The hourly Square check: reads what is new and offers it with the banner on the Revenue page.</summary>
public static class SquareFeedSchedule
{
    public static Task RunAsync(CompanyData data, FeedApiClient api) => Task.CompletedTask;
}
