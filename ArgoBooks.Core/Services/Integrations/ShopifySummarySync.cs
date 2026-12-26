using System.Security.Cryptography;
using System.Text;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Telemetry;
using ArgoBooks.Core.Services.SalesTax;

namespace ArgoBooks.Core.Services.Integrations;

/// <summary>Sends the books summary to the store's Overview a few seconds after the books change, and only when it says something new.</summary>
public sealed class ShopifySummarySync
{
    private static readonly TimeSpan Debounce = TimeSpan.FromSeconds(5);

    private readonly ShopifyApiClient _client;
    private readonly Func<CompanyData?> _company;
    private readonly IErrorLogger? _log;
    private readonly SalesTaxRulesService? _rules;
    private readonly Func<DateTime> _today;
    private readonly Func<TimeSpan, CancellationToken, Task> _delay;

    private readonly object _gate = new();
    private readonly SemaphoreSlim _sending = new(1, 1);
    private CancellationTokenSource? _scheduled;
    private string? _lastSent;

    public ShopifySummarySync(
        ShopifyApiClient client,
        Func<CompanyData?> company,
        IErrorLogger? log = null,
        SalesTaxRulesService? rules = null,
        Func<DateTime>? today = null,
        Func<TimeSpan, CancellationToken, Task>? delay = null)
    {
        _client = client;
        _company = company;
        _log = log;
        _rules = rules;
        _today = today ?? (() => DateTime.Today);
        _delay = delay ?? Task.Delay;
    }

    /// <summary>Sends the summary once the books have been quiet for five seconds; each call restarts the wait.</summary>
    public void Schedule()
    {
        CancellationToken token;
        lock (_gate)
        {
            _scheduled?.Cancel();
            _scheduled?.Dispose();
            _scheduled = new CancellationTokenSource();
            token = _scheduled.Token;
        }

        _ = WaitThenFlushAsync(token);
    }

    /// <summary>Sends the summary now when Shopify is connected and it differs from the last one sent; a failure is logged and tried again next time.</summary>
    public async Task FlushAsync()
    {
        await _sending.WaitAsync();
        try
        {
            CompanyData? data = _company();
            var shopify = data?.Settings.Integrations.Shopify;
            if (data == null || shopify is not { Connected: true } || string.IsNullOrEmpty(shopify.ConnectionToken))
            {
                return;
            }

            string token = shopify.ConnectionToken;
            ShopifySummaryPayload summary = ShopifyBooksSummary.Build(data, _today(), _rules ?? SalesTaxRulesService.Shared);
            string hash = HashOf(token, summary);
            if (hash == _lastSent)
            {
                return;
            }

            await _client.SendSummaryAsync(token, summary);
            _lastSent = hash;
        }
        catch (Exception ex)
        {
            _log?.LogWarning($"The books summary could not be sent to Shopify: {ex.Message}", nameof(ShopifySummarySync), ErrorCategory.Network);
        }
        finally
        {
            _sending.Release();
        }
    }

    private async Task WaitThenFlushAsync(CancellationToken token)
    {
        try
        {
            await _delay(Debounce, token);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        await FlushAsync();
    }

    // The time it was made changes on every build, so it is left out and an unchanged summary hashes the same.
    private static string HashOf(string token, ShopifySummaryPayload summary)
    {
        string json = JsonSerializer.Serialize(summary with { GeneratedAt = default });
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token + "\n" + json)));
    }
}
