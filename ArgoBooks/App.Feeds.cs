using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Integrations;
using ArgoBooks.Services;

namespace ArgoBooks;

/// <summary>Asks Square and Qonto for what is new every hour while a company is open.</summary>
public partial class App
{
    private static Avalonia.Threading.DispatcherTimer? _feedTimer;
    private static bool _feedRunning;

    private static void WireFeedSchedule()
    {
        CompanyManager!.CompanyOpened += (_, _) => StartFeedSchedule();
        CompanyManager.CompanyClosed += (_, _) => StopFeedSchedule();
    }

    private static void StartFeedSchedule()
    {
        StopFeedSchedule();
        if (!FeedsRelease.Ready)
            return;
        _feedTimer = new Avalonia.Threading.DispatcherTimer { Interval = TimeSpan.FromHours(1) };
        _feedTimer.Tick += (_, _) => _ = RunFeedScheduleAsync();
        _feedTimer.Start();
        _ = RunFeedScheduleAsync();
    }

    private static void StopFeedSchedule()
    {
        _feedTimer?.Stop();
        _feedTimer = null;
    }

    /// <summary>One scheduled pass: Square offers new days on the Revenue page, Qonto brings new lines into Bank Matching.</summary>
    public static async Task RunFeedScheduleAsync()
    {
        var data = CompanyManager?.CompanyData;
        if (_feedRunning || !FeedsRelease.Ready || data == null || CompanyManager!.IsSampleCompany || SharedHttpClient is not { } http)
            return;

        _feedRunning = true;
        try
        {
            var api = new FeedApiClient(http);
            if (data.Settings.Integrations.Square.Connected)
                await SquareFeedSchedule.RunAsync(data, api);
            if (CompanyManager?.CompanyData == data && data.Settings.Integrations.Qonto.Connected)
                await QontoFeedSchedule.RunAsync(data, api);
        }
        catch (Exception ex)
        {
            ErrorLogger?.LogError(ex, Core.Models.Telemetry.ErrorCategory.Network, "Scheduled Square or Qonto sync");
        }
        finally
        {
            _feedRunning = false;
        }
    }
}
