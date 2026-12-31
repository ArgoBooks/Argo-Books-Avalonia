namespace ArgoBooks.Core.Services.Accountants;

/// <summary>The sign-up form, as it goes to the website.</summary>
public sealed record AccountantApplication
{
    public required string FullName { get; init; }
    public required string Firm { get; init; }
    public required string Email { get; init; }
    public string? Phone { get; init; }
    public required string Country { get; init; }
    public string? Region { get; init; }
    public string? City { get; init; }

    /// <summary>The professional body's name, or null for a bookkeeper with none.</summary>
    public string? Body { get; init; }

    /// <summary>The membership number, or for a bookkeeper with no body the business registration number.</summary>
    public required string MembershipNumber { get; init; }

    public string? Website { get; init; }
    public bool ListInDirectory { get; init; }
    public bool AgreesToTerms { get; init; }

    /// <summary>The invite code from a client's invitation, which links that client once the accountant joins.</summary>
    public string? InviteCode { get; init; }
}

/// <summary>The website's answer to a sign-up: the accountant's licence key on success, which works straight away while membership is checked.</summary>
public sealed record AccountantApplyResult(bool Success, string? LicenceKey, AccountantStanding Standing, string? Message);

/// <summary>The licence screen's figures as the website sends them.</summary>
public sealed record AccountantStatus(AccountantStanding Standing, AccountantProfile Profile);

/// <summary>A client's invitation to their accountant.</summary>
public sealed record AccountantInvite
{
    public required string CompanyHash { get; init; }
    public required string CompanyName { get; init; }
    public string? OwnerName { get; init; }
    public required string AccountantName { get; init; }
    public required string AccountantEmail { get; init; }
    public string? Note { get; init; }

    /// <summary>The client's own Premium key, when they have one, so the website can tell the accountant the client already pays.</summary>
    public string? ClientLicenceKey { get; init; }
}

public sealed record AccountantInviteResult(bool Success, string? InviteCode, string? Message);

/// <summary>The accountant a client is linked with, as the website knows them.</summary>
public sealed record LinkedAccountant(string Name, string? Firm, string? Email, bool Verified, string? Code);

/// <summary>What an accountant's code gives a client at checkout, as that accountant chose.</summary>
public enum AccountantOffer
{
    None,
    FreeMonth,
    HalfPriceFirstYear
}

/// <summary>An accountant's code the website recognised, with who it belongs to, what it gives and the checkout link that credits them.</summary>
public sealed record AccountantCodeResult(string Code, string Name, string? Firm, AccountantOffer Offer, string? CheckoutUrl = null);

/// <summary>The website's answer to attaching a client's key to a company file the accountant keeps, with the signed plan pass for that file.</summary>
public sealed record AttachKeyResult(bool Success, string? Plan, DateTime? PlanValidUntil, string? Message, string? PlanPass = null);

/// <summary>Everything accountant mode asks the website, behind an interface so tests can give their own answers.</summary>
public interface IAccountantServer
{
    Task<AccountantApplyResult> ApplyAsync(AccountantApplication application, string deviceId, CancellationToken cancellationToken = default);

    /// <summary>The accountant's standing, counts, earnings and listing, or null when the website could not be reached.</summary>
    Task<AccountantStatus?> GetStatusAsync(string licenceKey, string deviceId, CancellationToken cancellationToken = default);

    /// <summary>What the website knows about each client: links, plans, and copies and changes sent through Argo; null when it could not be reached.</summary>
    Task<IReadOnlyList<ClientServerStatus>?> GetClientStatusAsync(string licenceKey, string deviceId, CancellationToken cancellationToken = default);

    Task<bool> SetRewardModeAsync(string licenceKey, AccountantRewardMode mode, CancellationToken cancellationToken = default);

    Task<AttachKeyResult> AttachClientKeyAsync(string licenceKey, string clientKey, string companyHash, string companyName, string? companyId = null,
        CancellationToken cancellationToken = default);

    /// <summary>Emails an invited client that their accountant is ready for their books.</summary>
    Task<bool> RemindClientAsync(string licenceKey, string companyHash, CancellationToken cancellationToken = default);

    Task<AccountantInviteResult> InviteAsync(AccountantInvite invite, CancellationToken cancellationToken = default);

    /// <summary>The accountant linked to a company, or null when there is none or the website could not be reached.</summary>
    Task<LinkedAccountant?> GetLinkedAccountantAsync(string companyHash, CancellationToken cancellationToken = default);

    /// <summary>The accountant a code belongs to, or null when the website knows no such code.</summary>
    Task<AccountantCodeResult?> LookUpCodeAsync(string code, CancellationToken cancellationToken = default);
}
