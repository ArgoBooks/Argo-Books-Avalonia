using System.Text.Json.Serialization;
using ArgoBooks.Core.Services.DueDates;

namespace ArgoBooks.Core.Services.Accountants;

/// <summary>Who keeps a client's books: the client, who runs Argo and sends copies, or the accountant, with whom the file lives.</summary>
public enum ClientBooksKeeper
{
    Client,
    Accountant
}

/// <summary>Who has a client's books right now.</summary>
public enum ClientBooksHolder
{
    /// <summary>The client sent a copy and the accountant has it.</summary>
    WithYou,

    /// <summary>The accountant sent the changes back and the client has not accepted them yet.</summary>
    WaitingForClient,

    /// <summary>The client has the books, with no copy out.</summary>
    WithClient,

    /// <summary>The accountant keeps the file on this computer.</summary>
    OnThisComputer,

    /// <summary>The client invited the accountant and has sent no books yet.</summary>
    Invited
}

/// <summary>Words to show in the accountant's language, kept in English with the values that go into them, as <see cref="DueText"/> is.</summary>
public sealed record StoredText
{
    [JsonPropertyName("text")]
    public string Text { get; init; } = string.Empty;

    /// <summary>True for a name or number shown as it is in every language.</summary>
    [JsonPropertyName("literal")]
    public bool Literal { get; init; }

    [JsonPropertyName("args")]
    public List<StoredText>? Args { get; init; }

    /// <summary>The same words in a form that can be saved, with dates written as 15 Jan.</summary>
    public static StoredText From(DueText text) => new()
    {
        Text = text.English,
        Args = text.Args.Length == 0 ? null : text.Args.Select(FromArg).ToList()
    };

    private static StoredText FromArg(object arg) => arg switch
    {
        DueText text => From(text),
        DateTime date => new StoredText { Text = date.ToString("d MMM", System.Globalization.CultureInfo.InvariantCulture), Literal = true },
        _ => new StoredText { Text = arg.ToString() ?? string.Empty, Literal = true }
    };
}

/// <summary>One client in the accountant's client list, as it is kept on the accountant's computer.</summary>
public sealed class AccountantClient
{
    [JsonPropertyName("id")]
    public string Id { get; init; } = Guid.NewGuid().ToString("N");

    /// <summary>The client company's ID, once a file or copy of it has been opened here.</summary>
    [JsonPropertyName("companyId")]
    public string? CompanyId { get; set; }

    /// <summary>The hashed company ID the website knows the client by, which is all a client who has only invited has.</summary>
    [JsonPropertyName("companyHash")]
    public string? CompanyHash { get; set; }

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("owner")]
    public string? Owner { get; set; }

    /// <summary>The company's logo, small enough to keep here, as base64.</summary>
    [JsonPropertyName("logo")]
    public string? Logo { get; set; }

    [JsonPropertyName("keptBy")]
    public ClientBooksKeeper KeptBy { get; set; }

    /// <summary>The company file the accountant keeps, or the latest accountant's copy.</summary>
    [JsonPropertyName("filePath")]
    public string? FilePath { get; set; }

    [JsonPropertyName("copyId")]
    public string? CopyId { get; set; }

    /// <summary>The last day the accountant may change in the copy.</summary>
    [JsonPropertyName("dividingDate")]
    public DateTime? DividingDate { get; set; }

    [JsonPropertyName("holder")]
    public ClientBooksHolder Holder { get; set; }

    /// <summary>When the books reached whoever has them now, such as the day the copy arrived.</summary>
    [JsonPropertyName("holderSince")]
    public DateTime? HolderSince { get; set; }

    [JsonPropertyName("nextDue")]
    public DateTime? NextDue { get; set; }

    [JsonPropertyName("nextDueWhat")]
    public StoredText? NextDueWhat { get; set; }

    [JsonPropertyName("nextDueFor")]
    public StoredText? NextDueFor { get; set; }

    [JsonPropertyName("lastChange")]
    public DateTime? LastChange { get; set; }

    /// <summary>True when the accountant made the last change.</summary>
    [JsonPropertyName("lastChangeByYou")]
    public bool LastChangeByYou { get; set; }

    /// <summary>The client's name on a change the client accepted, such as Tom.</summary>
    [JsonPropertyName("lastChangeBy")]
    public string? LastChangeBy { get; set; }

    /// <summary>The client's plan string, such as premium, or null on the free plan.</summary>
    [JsonPropertyName("plan")]
    public string? Plan { get; set; }

    /// <summary>The day the client's Premium covers the books to, which is their paid-through date plus 14 days.</summary>
    [JsonPropertyName("planValidUntil")]
    public DateTime? PlanValidUntil { get; set; }

    [JsonPropertyName("addedAt")]
    public DateTime AddedAt { get; set; } = DateTime.UtcNow;
}

/// <summary>The accountant's last known licence details, kept so the licence screen and Settings show them offline.</summary>
public sealed class AccountantProfile
{
    [JsonPropertyName("name")]
    public string? Name { get; set; }

    [JsonPropertyName("firm")]
    public string? Firm { get; set; }

    [JsonPropertyName("email")]
    public string? Email { get; set; }

    /// <summary>The professional body, such as CPA Ontario.</summary>
    [JsonPropertyName("body")]
    public string? Body { get; set; }

    [JsonPropertyName("membershipNumber")]
    public string? MembershipNumber { get; set; }

    [JsonPropertyName("verifiedOn")]
    public DateTime? VerifiedOn { get; set; }

    [JsonPropertyName("code")]
    public string? Code { get; set; }

    /// <summary>The PayPal address payouts go to.</summary>
    [JsonPropertyName("payoutEmail")]
    public string? PayoutEmail { get; set; }

    [JsonPropertyName("rewardMode")]
    public AccountantRewardMode RewardMode { get; set; }

    [JsonPropertyName("clientsLinked")]
    public int ClientsLinked { get; set; }

    [JsonPropertyName("clientsOnPremium")]
    public int ClientsOnPremium { get; set; }

    /// <summary>Referred customers: clients who joined through the accountant's link or code.</summary>
    [JsonPropertyName("referredCustomers")]
    public int ReferredCustomers { get; set; }

    [JsonPropertyName("earned")]
    public decimal Earned { get; set; }

    [JsonPropertyName("paid")]
    public decimal Paid { get; set; }

    /// <summary>What the accountant's clients saved under "give it to my clients".</summary>
    [JsonPropertyName("savedByClients")]
    public decimal SavedByClients { get; set; }

    [JsonPropertyName("nextPayout")]
    public DateTime? NextPayout { get; set; }

    [JsonPropertyName("computersInUse")]
    public int ComputersInUse { get; set; }

    [JsonPropertyName("listed")]
    public bool Listed { get; set; }

    /// <summary>The directory listing in one line: city, services and languages.</summary>
    [JsonPropertyName("listing")]
    public string? Listing { get; set; }
}

/// <summary>What the accountant takes for each referred customer.</summary>
public enum AccountantRewardMode
{
    /// <summary>50% of what each client pays in their first year, to PayPal.</summary>
    PayMe,

    /// <summary>Nothing to the accountant; the clients pay half price for their first year.</summary>
    GiveToClients
}

/// <summary>Everything accountant mode keeps on this computer, protected with this computer's key the way the licence is.</summary>
public sealed class AccountantState
{
    [JsonPropertyName("standing")]
    public AccountantStanding Standing { get; set; }

    [JsonPropertyName("profile")]
    public AccountantProfile Profile { get; set; } = new();

    /// <summary>The company marked as the practice's own books.</summary>
    [JsonPropertyName("practiceCompanyId")]
    public string? PracticeCompanyId { get; set; }

    [JsonPropertyName("practiceFilePath")]
    public string? PracticeFilePath { get; set; }

    [JsonPropertyName("practiceName")]
    public string? PracticeName { get; set; }

    [JsonPropertyName("openClientListAtStart")]
    public bool OpenClientListAtStart { get; set; } = true;

    [JsonPropertyName("clients")]
    public List<AccountantClient> Clients { get; set; } = [];

    [JsonPropertyName("statusCheckedAt")]
    public DateTime? StatusCheckedAt { get; set; }
}
