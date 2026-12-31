using System.Globalization;
using System.Text;

namespace ArgoBooks.Core.Services.Accountants;

/// <summary>The website pages accountant mode links to.</summary>
public static class AccountantUrls
{
    public const string Find = ApiConfig.BaseUrl + "/accountants/find/";
    public const string Programme = ApiConfig.BaseUrl + "/accountants/";

    /// <summary>The accountant dashboard, where the earnings, computers and directory listing are managed.</summary>
    public const string Dashboard = ApiConfig.BaseUrl + "/community/affiliate/";

    public const string Terms = ApiConfig.BaseUrl + "/legal/accountant-terms.php";

    /// <summary>The short referral link as it is shown and shared, such as argorobots.com/a/shahco.</summary>
    public static string ReferralLink(string code) => "argorobots.com/a/" + code.ToLowerInvariant();

    public static string ReferralUrl(string code) => "https://" + ReferralLink(code);

    /// <summary>Where a client goes to buy with an accountant's code: the website's checkout link for that code, taking the plan and billing cycle chosen in the app.</summary>
    public static string Checkout(string? serverUrl, string code, string plan, bool yearly)
    {
        var url = serverUrl is { Length: > 0 } && serverUrl.StartsWith(ApiConfig.BaseUrl + "/", StringComparison.OrdinalIgnoreCase)
            ? serverUrl
            : ApiConfig.BaseUrl + "/a/" + Uri.EscapeDataString(code.ToLowerInvariant()) + "?to=checkout&via=code";
        return url + (url.Contains('?') ? "&" : "?") + "billing=" + (yearly ? "yearly" : "monthly") + "&plan=" + Uri.EscapeDataString(plan);
    }
}

/// <summary>Talks to the website's accountant endpoints over HTTPS, posting JSON and reading JSON back.</summary>
public sealed class AccountantServerClient(HttpClient? httpClient = null, IErrorLogger? errorLogger = null) : IAccountantServer
{
    private static readonly HttpClient SharedClient = new() { Timeout = TimeSpan.FromSeconds(30) };
    private const string Base = ApiConfig.BaseUrl + "/api/accountant/";

    private readonly HttpClient _http = httpClient ?? SharedClient;

    public async Task<AccountantApplyResult> ApplyAsync(AccountantApplication application, string deviceId, CancellationToken cancellationToken = default)
    {
        var answer = await PostAsync("apply.php", new Dictionary<string, object?>
        {
            ["full_name"] = application.FullName,
            ["firm"] = application.Firm,
            ["email"] = application.Email,
            ["phone"] = application.Phone,
            ["country"] = application.Country,
            ["region"] = application.Region,
            ["city"] = application.City,
            ["body"] = application.Body,
            ["membership_number"] = application.MembershipNumber,
            ["website"] = application.Website,
            ["list_in_directory"] = application.ListInDirectory,
            ["agrees_to_terms"] = application.AgreesToTerms,
            ["invite_code"] = application.InviteCode,
            ["device_id"] = deviceId
        }, cancellationToken);

        return answer == null
            ? new AccountantApplyResult(false, null, AccountantStanding.Pending, null)
            : new AccountantApplyResult(Bool(answer.Value, "success"), Str(answer.Value, "license_key"),
                AccountantStandings.FromServer(Str(answer.Value, "status")), Str(answer.Value, "message"));
    }

    public async Task<AccountantStatus?> GetStatusAsync(string licenceKey, string deviceId, CancellationToken cancellationToken = default)
    {
        var answer = await PostAsync("status.php", new Dictionary<string, object?> { ["license_key"] = licenceKey, ["device_id"] = deviceId }, cancellationToken);
        return answer is { } json && Bool(json, "success") ? ReadStatus(json) : null;
    }

    internal static AccountantStatus ReadStatus(JsonElement json) => new(
        AccountantStandings.FromServer(Str(json, "status")),
        new AccountantProfile
        {
            Name = Str(json, "name"),
            Firm = Str(json, "firm"),
            Email = Str(json, "email"),
            Body = Str(json, "body"),
            MembershipNumber = Str(json, "membership_number"),
            VerifiedOn = Date(json, "verified_on"),
            Code = Str(json, "code"),
            PayoutEmail = Str(json, "payout_email"),
            RewardMode = Str(json, "reward_mode") == "give_to_clients" ? AccountantRewardMode.GiveToClients : AccountantRewardMode.PayMe,
            ClientsLinked = Int(json, "clients_linked"),
            ClientsOnPremium = Int(json, "clients_on_premium"),
            ReferredCustomers = Int(json, "referred_customers"),
            Earned = Money(json, "earned"),
            Paid = Money(json, "paid"),
            SavedByClients = Money(json, "saved_by_clients"),
            NextPayout = Date(json, "next_payout"),
            ComputersInUse = Int(json, "devices_used"),
            Listed = Bool(json, "listed"),
            Listing = Str(json, "listing")
        });

    public async Task<IReadOnlyList<ClientServerStatus>?> GetClientStatusAsync(string licenceKey, string deviceId, CancellationToken cancellationToken = default)
    {
        var answer = await PostAsync("transfer/status.php", new Dictionary<string, object?> { ["license_key"] = licenceKey, ["device_id"] = deviceId }, cancellationToken);
        return answer is { } json && Bool(json, "success") ? ReadClients(json) : null;
    }

    internal static IReadOnlyList<ClientServerStatus> ReadClients(JsonElement json)
    {
        if (!json.TryGetProperty("clients", out var clients) || clients.ValueKind != JsonValueKind.Array)
            return [];

        return clients.EnumerateArray()
            .Where(c => Str(c, "company_hash") is { Length: > 0 })
            .Select(c => new ClientServerStatus
            {
                CompanyHash = Str(c, "company_hash")!,
                CompanyName = Str(c, "company_name"),
                OwnerName = Str(c, "owner_name"),
                InvitedAt = Date(c, "invited_at"),
                LinkedAt = Date(c, "linked_at"),
                CopySentAt = Date(c, "copy_sent_at"),
                CopyId = Str(c, "copy_id"),
                CopyDividingDate = Date(c, "copy_dividing_date"),
                ChangesSentAt = Date(c, "changes_sent_at"),
                ChangesAcceptedAt = Date(c, "changes_accepted_at"),
                AcceptedBy = Str(c, "accepted_by"),
                Plan = Str(c, "plan"),
                PlanValidUntil = Date(c, "plan_valid_until")
            })
            .ToList();
    }

    public async Task<bool> SetRewardModeAsync(string licenceKey, AccountantRewardMode mode, CancellationToken cancellationToken = default)
    {
        var answer = await PostAsync("reward.php", new Dictionary<string, object?>
        {
            ["license_key"] = licenceKey,
            ["reward_mode"] = mode == AccountantRewardMode.GiveToClients ? "give_to_clients" : "pay_me"
        }, cancellationToken);
        return answer is { } json && Bool(json, "success");
    }

    public async Task<AttachKeyResult> AttachClientKeyAsync(string licenceKey, string clientKey, string companyHash, string companyName,
        string? companyId = null, CancellationToken cancellationToken = default)
    {
        var answer = await PostAsync("attach-key.php", new Dictionary<string, object?>
        {
            ["license_key"] = licenceKey,
            ["client_key"] = clientKey,
            ["company_hash"] = companyHash,
            ["company_id"] = companyId,
            ["company_name"] = companyName
        }, cancellationToken);

        return answer is { } json
            ? new AttachKeyResult(Bool(json, "success"), Str(json, "plan"), Date(json, "plan_valid_until"), Str(json, "message"), Str(json, "plan_pass"))
            : new AttachKeyResult(false, null, null, null);
    }

    public async Task<bool> RemindClientAsync(string licenceKey, string companyHash, CancellationToken cancellationToken = default)
    {
        var answer = await PostAsync("remind.php", new Dictionary<string, object?> { ["license_key"] = licenceKey, ["company_hash"] = companyHash }, cancellationToken);
        return answer is { } json && Bool(json, "success");
    }

    public async Task<AccountantInviteResult> InviteAsync(AccountantInvite invite, CancellationToken cancellationToken = default)
    {
        var answer = await PostAsync("invite.php", new Dictionary<string, object?>
        {
            ["company_hash"] = invite.CompanyHash,
            ["company_name"] = invite.CompanyName,
            ["owner_name"] = invite.OwnerName,
            ["accountant_name"] = invite.AccountantName,
            ["accountant_email"] = invite.AccountantEmail,
            ["note"] = invite.Note,
            ["client_license_key"] = invite.ClientLicenceKey
        }, cancellationToken);

        return answer is { } json
            ? new AccountantInviteResult(Bool(json, "success"), Str(json, "invite_code"), Str(json, "message"))
            : new AccountantInviteResult(false, null, null);
    }

    public async Task<LinkedAccountant?> GetLinkedAccountantAsync(string companyHash, CancellationToken cancellationToken = default)
    {
        var answer = await PostAsync("linked.php", new Dictionary<string, object?> { ["company_hash"] = companyHash }, cancellationToken);
        return answer is { } json && Bool(json, "success") && Bool(json, "linked") && Str(json, "name") is { Length: > 0 } name
            ? new LinkedAccountant(name, Str(json, "firm"), Str(json, "email"), Bool(json, "verified"), Str(json, "code"))
            : null;
    }

    public async Task<AccountantCodeResult?> LookUpCodeAsync(string code, CancellationToken cancellationToken = default)
    {
        var answer = await PostAsync("code.php", new Dictionary<string, object?> { ["code"] = code }, cancellationToken);
        return answer is { } json ? ReadCode(json) : null;
    }

    internal static AccountantCodeResult? ReadCode(JsonElement json)
    {
        if (!Bool(json, "success") || Str(json, "name") is not { Length: > 0 } name)
            return null;

        var offer = Str(json, "offer") switch
        {
            "half_price_first_year" or "half_price" => AccountantOffer.HalfPriceFirstYear,
            _ => AccountantOffer.FreeMonth
        };
        return new AccountantCodeResult(Str(json, "code") ?? string.Empty, name, Str(json, "firm"), offer, Str(json, "checkout_url"));
    }

    /// <summary>Posts the body and returns the answer, or null when the website could not be reached or did not answer with JSON.</summary>
    private async Task<JsonElement?> PostAsync(string endpoint, Dictionary<string, object?> body, CancellationToken cancellationToken)
    {
        try
        {
            using var content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
            using var response = await _http.PostAsync(Base + endpoint, content, cancellationToken);
            var text = await response.Content.ReadAsStringAsync(cancellationToken);
            using var document = JsonDocument.Parse(text);
            return document.RootElement.Clone();
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            errorLogger?.LogWarning($"Accountant endpoint {endpoint} failed: {ex.Message}");
            return null;
        }
    }

    private static string? Str(JsonElement json, string name) =>
        json.ValueKind == JsonValueKind.Object && json.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static bool Bool(JsonElement json, string name) =>
        json.ValueKind == JsonValueKind.Object && json.TryGetProperty(name, out var value)
        && (value.ValueKind == JsonValueKind.True || (value.ValueKind == JsonValueKind.Number && value.GetInt32() != 0));

    private static int Int(JsonElement json, string name) =>
        json.ValueKind == JsonValueKind.Object && json.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number
            ? value.GetInt32()
            : 0;

    private static decimal Money(JsonElement json, string name)
    {
        if (json.ValueKind != JsonValueKind.Object || !json.TryGetProperty(name, out var value))
            return 0;
        return value.ValueKind switch
        {
            JsonValueKind.Number => value.GetDecimal(),
            JsonValueKind.String when decimal.TryParse(value.GetString(), NumberStyles.Number, CultureInfo.InvariantCulture, out var parsed) => parsed,
            _ => 0
        };
    }

    private static DateTime? Date(JsonElement json, string name) =>
        Str(json, name) is { Length: > 0 } text
        && DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var date)
            ? date
            : null;
}
