namespace ArgoBooks.Core.Services.Accountants;

/// <summary>What the accountant's app reads from a client's file when it opens, to bring the client's row up to date.</summary>
/// <param name="FileChangedAt">When the file was last written, which is the last change unless the accountant made it here.</param>
/// <param name="Logo">The company logo as base64, or null when it has none or it is too large to keep.</param>
public sealed record ClientFileFacts(
    string? CompanyId,
    string FilePath,
    string Name,
    string? Owner,
    ClientDue? NextDue,
    DateTime FileChangedAt,
    string? Logo = null);

/// <summary>What the website knows about one client: how they were linked, their plan, and the copies and changes sent through Argo. Dates and names only, never figures.</summary>
public sealed record ClientServerStatus
{
    /// <summary>The client company's ID, hashed.</summary>
    public required string CompanyHash { get; init; }

    public string? CompanyName { get; init; }

    public string? OwnerName { get; init; }

    /// <summary>When the client invited the accountant, for a client who has sent no books yet.</summary>
    public DateTime? InvitedAt { get; init; }

    /// <summary>When the accountant joined through the client's invite, linking them.</summary>
    public DateTime? LinkedAt { get; init; }

    /// <summary>When the client last sent a copy through Argo.</summary>
    public DateTime? CopySentAt { get; init; }

    public string? CopyId { get; init; }

    public DateTime? CopyDividingDate { get; init; }

    /// <summary>When the accountant last sent changes back through Argo.</summary>
    public DateTime? ChangesSentAt { get; init; }

    public DateTime? ChangesAcceptedAt { get; init; }

    /// <summary>The first name of whoever accepted the changes, such as Tom.</summary>
    public string? AcceptedBy { get; init; }

    public string? Plan { get; init; }

    public DateTime? PlanValidUntil { get; init; }
}

/// <summary>The four counts above the client list.</summary>
public sealed record ClientListCounts(int WithYou, int WaitingForClients, int DueSoon, int OnPremium, int Total);

/// <summary>The filters above the client list.</summary>
public enum ClientListFilter
{
    All,
    NeedsAttention,
    WithYou,
    WaitingForClients
}

/// <summary>How close a client's next due date is, which sets the colour it is shown in.</summary>
public enum DueTone
{
    Normal,

    /// <summary>Within 14 days: amber.</summary>
    Near,

    /// <summary>Within 7 days or past: red.</summary>
    Soon
}

/// <summary>Keeps the accountant's client list: adding clients, bringing rows up to date and deciding what needs attention.</summary>
public static class AccountantClientList
{
    /// <summary>Days ahead a due date counts toward "Due in 14 days" and needs attention.</summary>
    public const int DueSoonDays = 14;

    /// <summary>Days a copy can stay with the accountant, or changes stay unaccepted, before the row needs attention.</summary>
    public const int StaleDays = 7;

    public static bool SamePath(string a, string b) =>
        string.Equals(Path.GetFullPath(a), Path.GetFullPath(b),
            OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

    /// <summary>The client's row: matched by company ID when both have one, otherwise by its hashed ID, otherwise by the file's path.</summary>
    public static AccountantClient? Find(AccountantState state, string? companyId, string? filePath)
    {
        if (!string.IsNullOrEmpty(companyId))
        {
            if (state.Clients.FirstOrDefault(c => c.CompanyId == companyId) is { } byId)
                return byId;
            var hash = CompanyIdentity.Hash(companyId);
            if (state.Clients.FirstOrDefault(c => c.CompanyId == null && c.CompanyHash == hash) is { } byHash)
                return byHash;
        }

        return string.IsNullOrEmpty(filePath)
            ? null
            : state.Clients.FirstOrDefault(c => c.FilePath != null && SamePath(c.FilePath, filePath)
                                                && (c.CompanyId == null || companyId == null || c.CompanyId == companyId));
    }

    /// <summary>Adds a company file the accountant keeps, or brings its row up to date when it is already on the list.</summary>
    public static AccountantClient AddKeptFile(AccountantState state, ClientFileFacts facts, DateTime now)
    {
        var row = Find(state, facts.CompanyId, facts.FilePath);
        if (row == null)
        {
            row = new AccountantClient { AddedAt = now };
            state.Clients.Add(row);
        }

        row.KeptBy = ClientBooksKeeper.Accountant;
        row.FilePath = facts.FilePath;
        row.Holder = ClientBooksHolder.OnThisComputer;
        row.HolderSince ??= now;
        Apply(row, facts, now);
        return row;
    }

    /// <summary>Brings a row up to date from the client's file the accountant just opened; null when the file is not a client's.</summary>
    public static AccountantClient? RefreshFromFile(AccountantState state, ClientFileFacts facts, DateTime now)
    {
        var row = Find(state, facts.CompanyId, facts.FilePath);
        if (row == null)
            return null;

        Apply(row, facts, now);
        if (row.KeptBy == ClientBooksKeeper.Accountant)
            row.FilePath = facts.FilePath;
        return row;
    }

    private static void Apply(AccountantClient row, ClientFileFacts facts, DateTime now)
    {
        row.CompanyId = facts.CompanyId ?? row.CompanyId;
        if (row.CompanyId != null)
            row.CompanyHash = CompanyIdentity.Hash(row.CompanyId);
        row.Name = facts.Name;
        row.Owner = string.IsNullOrWhiteSpace(facts.Owner) ? row.Owner : facts.Owner;
        row.Logo = facts.Logo;
        row.NextDue = facts.NextDue?.Date;
        row.NextDueWhat = facts.NextDue == null ? null : StoredText.From(facts.NextDue.What);
        row.NextDueFor = facts.NextDue == null ? null : StoredText.From(facts.NextDue.For);

        // A file written after the last change recorded here was changed somewhere else, by the client.
        if (row.LastChange == null || facts.FileChangedAt > row.LastChange.Value.AddSeconds(5))
        {
            row.LastChange = facts.FileChangedAt;
            row.LastChangeByYou = false;
            row.LastChangeBy = null;
        }
    }

    /// <summary>Records that the accountant just saved the client's books.</summary>
    public static void RecordChangeByYou(AccountantClient row, DateTime now)
    {
        row.LastChange = now;
        row.LastChangeByYou = true;
        row.LastChangeBy = null;
    }

    /// <summary>Records an accountant's copy the accountant just opened: the books are with them from now, up to the dividing date.</summary>
    public static AccountantClient RecordCopyOpened(AccountantState state, ClientFileFacts facts, string copyId, DateTime dividingDate, DateTime now)
    {
        var row = Find(state, facts.CompanyId, null);
        if (row == null)
        {
            row = new AccountantClient { AddedAt = now };
            state.Clients.Add(row);
        }

        row.KeptBy = ClientBooksKeeper.Client;
        row.FilePath = facts.FilePath;
        if (row.CopyId != copyId)
        {
            row.CopyId = copyId;
            row.HolderSince = now;
        }
        row.DividingDate = dividingDate;
        row.Holder = ClientBooksHolder.WithYou;
        Apply(row, facts, now);
        return row;
    }

    /// <summary>Records that the accountant sent the copy's changes back.</summary>
    public static void RecordChangesSent(AccountantClient row, DateTime now)
    {
        row.Holder = ClientBooksHolder.WaitingForClient;
        row.HolderSince = now;
        RecordChangeByYou(row, now);
    }

    /// <summary>Merges what the website says about each client into the list, adding clients who invited the accountant.</summary>
    public static void ApplyServerStatus(AccountantState state, IEnumerable<ClientServerStatus> statuses, DateTime now)
    {
        foreach (var status in statuses)
        {
            var row = state.Clients.FirstOrDefault(c => c.CompanyHash == status.CompanyHash);
            if (row == null)
            {
                row = new AccountantClient
                {
                    CompanyHash = status.CompanyHash,
                    Name = status.CompanyName ?? string.Empty,
                    KeptBy = ClientBooksKeeper.Client,
                    Holder = ClientBooksHolder.Invited,
                    HolderSince = status.LinkedAt ?? status.InvitedAt ?? now,
                    AddedAt = now
                };
                state.Clients.Add(row);
            }

            if (string.IsNullOrEmpty(row.Name) && !string.IsNullOrEmpty(status.CompanyName))
                row.Name = status.CompanyName;
            if (string.IsNullOrEmpty(row.Owner) && !string.IsNullOrEmpty(status.OwnerName))
                row.Owner = status.OwnerName;

            if (status.Plan != null || status.PlanValidUntil != null)
            {
                row.Plan = status.Plan;
                row.PlanValidUntil = status.PlanValidUntil;
            }

            if (row.KeptBy == ClientBooksKeeper.Accountant)
                continue;

            ApplyTransfers(row, status);
        }
    }

    /// <summary>Works out who has the books from the newest copy and changes sent through Argo.</summary>
    private static void ApplyTransfers(AccountantClient row, ClientServerStatus status)
    {
        if (status.ChangesAcceptedAt is { } accepted && (status.CopySentAt == null || accepted >= status.CopySentAt))
        {
            row.Holder = ClientBooksHolder.WithClient;
            row.HolderSince = accepted;
            if (row.LastChange == null || accepted > row.LastChange)
            {
                row.LastChange = accepted;
                row.LastChangeByYou = false;
                row.LastChangeBy = status.AcceptedBy;
            }
        }
        else if (status.ChangesSentAt is { } sent && (status.CopySentAt == null || sent >= status.CopySentAt))
        {
            row.Holder = ClientBooksHolder.WaitingForClient;
            row.HolderSince = sent;
        }
        else if (status.CopySentAt is { } copySent)
        {
            row.Holder = ClientBooksHolder.WithYou;
            row.HolderSince = copySent;
            row.CopyId = status.CopyId ?? row.CopyId;
            row.DividingDate = status.CopyDividingDate ?? row.DividingDate;
        }
    }

    /// <summary>Red within 7 days or past, amber within 14.</summary>
    public static DueTone ToneOf(DateTime? due, DateTime today)
    {
        if (due is not { } date)
            return DueTone.Normal;
        var days = (date.Date - today.Date).TotalDays;
        return days <= 7 ? DueTone.Soon : days <= DueSoonDays ? DueTone.Near : DueTone.Normal;
    }

    /// <summary>Whether the client's plan covers their books today.</summary>
    public static bool IsPremium(AccountantClient row, DateTime nowUtc) =>
        !string.IsNullOrEmpty(row.Plan) && (row.PlanValidUntil == null || row.PlanValidUntil >= nowUtc);

    /// <summary>A due date within 14 days, a copy with the accountant for more than 7 days, or changes the client has not accepted after 7 days.</summary>
    public static bool NeedsAttention(AccountantClient row, DateTime today)
    {
        if (row.NextDue is { } due && due.Date <= today.Date.AddDays(DueSoonDays))
            return true;

        var stale = row.HolderSince is { } since && (today.Date - since.Date).TotalDays > StaleDays;
        return stale && row.Holder is ClientBooksHolder.WithYou or ClientBooksHolder.WaitingForClient;
    }

    public static bool Matches(AccountantClient row, ClientListFilter filter, DateTime today) => filter switch
    {
        ClientListFilter.NeedsAttention => NeedsAttention(row, today),
        ClientListFilter.WithYou => row.Holder == ClientBooksHolder.WithYou,
        ClientListFilter.WaitingForClients => row.Holder == ClientBooksHolder.WaitingForClient,
        _ => true
    };

    public static ClientListCounts Counts(AccountantState state, DateTime today, DateTime nowUtc) => new(
        state.Clients.Count(c => c.Holder == ClientBooksHolder.WithYou),
        state.Clients.Count(c => c.Holder == ClientBooksHolder.WaitingForClient),
        state.Clients.Count(c => c.NextDue is { } due && due.Date <= today.Date.AddDays(DueSoonDays)),
        state.Clients.Count(c => IsPremium(c, nowUtc)),
        state.Clients.Count);

    /// <summary>The list in the order it is shown: most urgent due date first, then by name, with clients that have no date last.</summary>
    public static IEnumerable<AccountantClient> Ordered(IEnumerable<AccountantClient> clients) =>
        clients.OrderBy(c => c.NextDue ?? DateTime.MaxValue).ThenBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase);
}
