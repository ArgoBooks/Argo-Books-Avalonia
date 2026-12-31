using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Services.Accountants;

namespace ArgoBooks.Services;

/// <summary>Accountant mode on this computer: the licence, the client list, the practice's books and the plan each opened company gets.</summary>
public sealed class AccountantMode
{
    /// <summary>The largest logo kept in the client list, so the list stays small.</summary>
    private const int MaxLogoBytes = 200 * 1024;

    private readonly AccountantStore _store;
    private readonly Func<string?> _licenceKey;
    private readonly Func<string> _deviceId;
    private readonly Func<DateTime> _utcNow;
    private Task? _loading;

    public AccountantMode(AccountantStore store, IAccountantServer server, Func<string?> licenceKey, Func<string> deviceId,
        Func<DateTime>? utcNow = null)
    {
        _store = store;
        Server = server;
        _licenceKey = licenceKey;
        _deviceId = deviceId;
        _utcNow = utcNow ?? (() => DateTime.UtcNow);
    }

    public IAccountantServer Server { get; }

    public AccountantState State { get; private set; } = new();

    /// <summary>Whether the accountant licence is on this computer, set each time the plan is applied.</summary>
    public bool IsActive { get; set; }

    public bool IsLoaded { get; private set; }

    public bool IsVerified => State.Standing == AccountantStanding.Verified;

    public string? LicenceKey => _licenceKey();

    public string DeviceId => _deviceId();

    public DateTime UtcNow => _utcNow();

    /// <summary>Raised on the thread that changed the state, after the client list, standing or practice books change.</summary>
    public event EventHandler? Changed;

    /// <summary>Opens an accountant's copy picked by the accountant; set by the copy-file feature, and the client list hides its button until then.</summary>
    public Func<Task>? OpenCopy { get; set; }

    /// <summary>Opens an accountant's copy at a path; set by the copy-file feature.</summary>
    public Func<string, Task>? OpenCopyFile { get; set; }

    /// <summary>Reads the saved state once; the key-stretching decrypt runs off the UI thread.</summary>
    public Task LoadAsync() => _loading ??= LoadCoreAsync();

    private async Task LoadCoreAsync()
    {
        State = await Task.Run(_store.Load);
        IsLoaded = true;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public async Task SaveAsync()
    {
        await Task.Run(() => _store.SaveAsync(State));
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>The tier the company's features go by on this computer.</summary>
    public PlanTier PlanFor(CompanyData? data, string? filePath)
    {
        if (data == null)
            return PlanTier.Free;

        var companyId = data.Settings.CompanyId;
        var row = AccountantClientList.Find(State, companyId, filePath);
        return AccountantPlan.ForCompany(State.Standing, AccountantPlan.IsPracticeBooks(State, companyId, filePath),
            AccountantPlan.ClientPlan(data, row, _utcNow()));
    }

    public bool IsPracticeBooks(CompanyData? data, string? filePath) =>
        data != null && AccountantPlan.IsPracticeBooks(State, data.Settings.CompanyId, filePath);

    /// <summary>The client's row for a company, or null when it is not on the list.</summary>
    public AccountantClient? ClientFor(CompanyData? data, string? filePath) =>
        data == null ? null : RowFor(data.Settings.CompanyId, filePath);

    private AccountantClient? RowFor(string? companyId, string? filePath) => AccountantClientList.Find(State, companyId, filePath);

    /// <summary>Marks the open company as the practice's own books.</summary>
    public async Task MarkPracticeAsync(CompanyData data, string filePath)
    {
        EnsureCompanyId(data);

        State.PracticeCompanyId = data.Settings.CompanyId;
        State.PracticeFilePath = filePath;
        State.PracticeName = data.Settings.Company.Name;

        // The practice's books are not a client's.
        State.Clients.RemoveAll(c => c.KeptBy == ClientBooksKeeper.Accountant && c.CompanyId == data.Settings.CompanyId);
        await SaveAsync();
    }

    /// <summary>Gives the open company its ID the first time accountant mode needs one, and saves it.</summary>
    public static void EnsureCompanyId(CompanyData data)
    {
        if (!string.IsNullOrWhiteSpace(data.Settings.CompanyId))
            return;
        CompanyIdentity.Ensure(data.Settings);
        _ = App.SaveSettingChangeAsync("the company ID");
    }

    /// <summary>What the client list records about a company file.</summary>
    public static ClientFileFacts FactsOf(CompanyData data, string filePath, string? logoPath, DateTime today) => new(
        data.Settings.CompanyId,
        filePath,
        data.Settings.Company.Name,
        string.IsNullOrWhiteSpace(data.Settings.Company.PayrollContactName) ? data.Settings.Company.Email : data.Settings.Company.PayrollContactName,
        ClientNextDue.For(data, today),
        File.Exists(filePath) ? File.GetLastWriteTimeUtc(filePath) : DateTime.UtcNow,
        ReadLogo(logoPath));

    private static string? ReadLogo(string? logoPath)
    {
        try
        {
            return logoPath != null && File.Exists(logoPath) && new FileInfo(logoPath).Length <= MaxLogoBytes
                ? Convert.ToBase64String(File.ReadAllBytes(logoPath))
                : null;
        }
        catch (IOException)
        {
            return null;
        }
    }

    /// <summary>Adds a company file the accountant keeps, giving it an ID so its row survives the file moving.</summary>
    public async Task<AccountantClient> AddKeptFileAsync(CompanyData data, string filePath, string? logoPath)
    {
        EnsureCompanyId(data);

        var row = AccountantClientList.AddKeptFile(State, FactsOf(data, filePath, logoPath, DateTime.Today), _utcNow());
        await SaveAsync();
        return row;
    }

    /// <summary>Brings the client's row up to date when the accountant opens their file; nothing happens for a company not on the list.</summary>
    public async Task OnCompanyOpenedAsync(CompanyData data, string filePath, string? logoPath)
    {
        if (!IsActive || IsPracticeBooks(data, filePath) || RowFor(data.Settings.CompanyId, filePath) == null)
            return;

        if (AccountantClientList.RefreshFromFile(State, FactsOf(data, filePath, logoPath, DateTime.Today), _utcNow()) != null)
            await SaveAsync();
    }

    /// <summary>Records that the accountant changed a client's books, once they are saved.</summary>
    public async Task OnCompanySavedAsync(CompanyData data, string filePath)
    {
        if (!IsActive || RowFor(data.Settings.CompanyId, filePath) is not { } row)
            return;

        AccountantClientList.RecordChangeByYou(row, _utcNow());
        row.NextDue = null;
        if (ClientNextDue.For(data, DateTime.Today) is { } due)
        {
            row.NextDue = due.Date;
            row.NextDueWhat = StoredText.From(due.What);
            row.NextDueFor = StoredText.From(due.For);
        }
        await SaveAsync();
    }

    /// <summary>Records an accountant's copy the accountant just opened; called by the copy-file feature.</summary>
    public async Task RecordCopyOpenedAsync(CompanyData data, string copyPath, string copyId, DateTime dividingDate, string? logoPath)
    {
        AccountantClientList.RecordCopyOpened(State, FactsOf(data, copyPath, logoPath, DateTime.Today), copyId, dividingDate, _utcNow());
        await SaveAsync();
    }

    /// <summary>Records that the accountant sent a copy's changes back; called by the copy-file feature.</summary>
    public async Task RecordChangesSentAsync(CompanyData data, string copyPath)
    {
        if (RowFor(data.Settings.CompanyId, copyPath) is not { } row)
            return;
        AccountantClientList.RecordChangesSent(row, _utcNow());
        await SaveAsync();
    }

    public async Task RemoveClientAsync(AccountantClient row)
    {
        State.Clients.Remove(row);
        await SaveAsync();
    }

    /// <summary>Asks the website for the standing, figures and each client's status, and saves what comes back.</summary>
    /// <returns>False when the website could not be reached.</returns>
    public async Task<bool> RefreshFromServerAsync(CancellationToken cancellationToken = default)
    {
        if (!IsActive || LicenceKey is not { Length: > 0 } key)
            return false;

        var status = await Server.GetStatusAsync(key, DeviceId, cancellationToken);
        var clients = await Server.GetClientStatusAsync(key, DeviceId, cancellationToken);
        if (status == null && clients == null)
            return false;

        if (status != null)
        {
            State.Standing = status.Standing;
            State.Profile = status.Profile;
        }
        if (clients != null)
            AccountantClientList.ApplyServerStatus(State, clients, _utcNow());

        State.StatusCheckedAt = _utcNow();
        await SaveAsync();
        return true;
    }

    /// <summary>Sends a client's key to the website, which ties it to this company file, and keeps the plan it covers.</summary>
    public async Task<AttachKeyResult> AttachKeyAsync(AccountantClient row, string clientKey)
    {
        if (LicenceKey is not { Length: > 0 } key || row.CompanyHash is not { Length: > 0 } hash)
            return new AttachKeyResult(false, null, null, null);

        var result = await Server.AttachClientKeyAsync(key, clientKey.Trim().ToUpperInvariant(), hash, row.Name, row.CompanyId);
        if (result.Success)
        {
            row.Plan = result.Plan ?? "premium";
            row.PlanValidUntil = result.PlanValidUntil;
            await SaveAsync();

            // The pass goes into the client's file itself when it is open, so it keeps its plan on any computer with the accountant licence.
            if (result.PlanPass is { Length: > 0 } pass && App.CompanyManager?.CompanyData is { } data
                && row.CompanyId is { Length: > 0 } companyId && data.Settings.CompanyId == companyId && data.Settings.PlanPass != pass)
            {
                data.Settings.PlanPass = pass;
                await App.SaveSettingChangeAsync("the client's plan pass");
            }
        }
        return result;
    }

    public async Task<bool> RemindAsync(AccountantClient row) =>
        LicenceKey is { Length: > 0 } key && row.CompanyHash is { Length: > 0 } hash && await Server.RemindClientAsync(key, hash);

    public async Task<bool> SetRewardModeAsync(AccountantRewardMode mode)
    {
        if (LicenceKey is not { Length: > 0 } key || !await Server.SetRewardModeAsync(key, mode))
            return false;

        State.Profile.RewardMode = mode;
        await SaveAsync();
        return true;
    }

    public async Task SetOpenClientListAtStartAsync(bool open)
    {
        if (State.OpenClientListAtStart == open)
            return;
        State.OpenClientListAtStart = open;
        await SaveAsync();
    }

    /// <summary>Keeps the details the sign-up sent, so the licence screen has them before the website's first answer.</summary>
    public async Task RecordApplicationAsync(AccountantApplication application, AccountantStanding standing)
    {
        State.Standing = standing;
        State.Profile.Name = application.FullName;
        State.Profile.Firm = application.Firm;
        State.Profile.Email = application.Email;
        State.Profile.Body = application.Body;
        State.Profile.MembershipNumber = application.MembershipNumber;
        State.Profile.Listed = application.ListInDirectory;
        await SaveAsync();
    }
}
