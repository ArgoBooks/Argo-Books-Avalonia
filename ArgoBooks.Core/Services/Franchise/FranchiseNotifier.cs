using System.Globalization;
using System.Text;
using ArgoBooks.Core.Models.Franchise;
using ArgoBooks.Core.Services.Accountants;

namespace ArgoBooks.Core.Services.Franchise;

/// <summary>One location's email about the brand fund's year: what it paid in and what the fund spent.</summary>
public sealed record BrandFundNotice(string Email, string LocationTitle, decimal Contributed);

/// <summary>The emails head office sends locations through Argo's website, behind an interface so tests can give their own answers.</summary>
public interface IFranchiseNotifier
{
    /// <summary>Emails a location that its month's report has not arrived.</summary>
    /// <exception cref="AccountantTransferException">The website refused the email or could not be reached.</exception>
    Task RemindAsync(string licenceKey, string deviceId, FranchiseTemplate template, FranchiseLocation location, DateTime month, DateTime due,
        CancellationToken cancellationToken = default);

    /// <summary>Emails every location the brand fund's spending for the year, with what each one paid in; returns how many were sent.</summary>
    /// <exception cref="AccountantTransferException">The website refused the emails or could not be reached.</exception>
    Task<int> SendBrandFundAsync(string licenceKey, string deviceId, FranchiseTemplate template, BrandFundReport report, BrandFundYear year,
        IReadOnlyList<BrandFundNotice> notices, CancellationToken cancellationToken = default);
}

/// <summary>Posts head office's reminders and brand fund reports to the website's franchise endpoint, which emails them from Argo's address with head office's reports address to reply to.</summary>
public sealed class FranchiseNotifier(HttpClient? httpClient = null) : IFranchiseNotifier
{
    private static readonly HttpClient SharedClient = new() { Timeout = TimeSpan.FromSeconds(60) };
    private const string Endpoint = ApiConfig.BaseUrl + "/api/franchise/notify.php";

    private readonly HttpClient _http = httpClient ?? SharedClient;

    public Task RemindAsync(string licenceKey, string deviceId, FranchiseTemplate template, FranchiseLocation location, DateTime month, DateTime due,
        CancellationToken cancellationToken = default) =>
        PostAsync(new Dictionary<string, object?>
        {
            ["action"] = "reminder",
            ["license_key"] = licenceKey,
            ["device_id"] = deviceId,
            ["company_id"] = template.HeadOffice.CompanyId,
            ["system_name"] = template.SystemName,
            ["reply_to"] = template.HeadOffice.ReportsEmail,
            ["to_email"] = location.Email,
            ["location"] = location.Title,
            ["month"] = month.ToString("yyyy-MM", CultureInfo.InvariantCulture),
            ["due"] = due.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
        }, cancellationToken);

    public async Task<int> SendBrandFundAsync(string licenceKey, string deviceId, FranchiseTemplate template, BrandFundReport report, BrandFundYear year,
        IReadOnlyList<BrandFundNotice> notices, CancellationToken cancellationToken = default)
    {
        var answer = await PostAsync(new Dictionary<string, object?>
        {
            ["action"] = "brand_fund",
            ["license_key"] = licenceKey,
            ["device_id"] = deviceId,
            ["company_id"] = template.HeadOffice.CompanyId,
            ["system_name"] = template.SystemName,
            ["reply_to"] = template.HeadOffice.ReportsEmail,
            ["year"] = report.Year,
            ["opening"] = Money(year.Opening),
            ["collected"] = Money(year.Collected),
            ["spent"] = Money(year.Spent),
            ["closing"] = Money(year.Closing),
            ["spending"] = report.Spending.Select(s => new Dictionary<string, string> { ["purpose"] = s.Purpose, ["amount"] = Money(s.Amount) }).ToList(),
            ["locations"] = notices.Select(n => new Dictionary<string, string> { ["email"] = n.Email, ["location"] = n.LocationTitle, ["contributed"] = Money(n.Contributed) }).ToList()
        }, cancellationToken);
        return answer.TryGetProperty("sent", out var sent) && sent.ValueKind == JsonValueKind.Number ? sent.GetInt32() : notices.Count;
    }

    private static string Money(decimal amount) => amount.ToString("0.00", CultureInfo.InvariantCulture);

    private async Task<JsonElement> PostAsync(Dictionary<string, object?> body, CancellationToken cancellationToken)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, Endpoint)
            {
                Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json")
            };
            using var response = await _http.SendAsync(request, cancellationToken);
            var text = await response.Content.ReadAsStringAsync(cancellationToken);
            JsonElement answer;
            try
            {
                using var document = JsonDocument.Parse(text);
                answer = document.RootElement.Clone();
            }
            catch (JsonException ex)
            {
                throw new AccountantTransferException(null, ((int)response.StatusCode).ToString(CultureInfo.InvariantCulture), ex);
            }
            if (!(answer.TryGetProperty("success", out var ok) && ok.ValueKind == JsonValueKind.True))
                throw new AccountantTransferException(
                    answer.TryGetProperty("message", out var m) && m.ValueKind == JsonValueKind.String ? m.GetString() : null,
                    answer.TryGetProperty("errorCode", out var c) && c.ValueKind == JsonValueKind.String ? c.GetString() : null);
            return answer;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !cancellationToken.IsCancellationRequested)
        {
            throw new AccountantTransferException(null, null, ex);
        }
    }
}
