using System.Collections.ObjectModel;
using ArgoBooks.Controls;
using ArgoBooks.Core.Services.Accountants;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>One of the counts above the client list or on the licence screen.</summary>
public sealed record AccountantCount(string Number, string Label);

/// <summary>One of the filters above the client list.</summary>
public sealed partial class AccountantFilterPill(ClientListFilter filter, string label) : ObservableObject
{
    public ClientListFilter Filter { get; } = filter;

    public string Label { get; } = label;

    [ObservableProperty]
    private bool _isSelected;
}

/// <summary>One client in the accountant's client list, in the words it is shown with.</summary>
public sealed class AccountantClientRow
{
    public AccountantClientRow(AccountantClientsModalViewModel list, AccountantClient client, DateTime today, DateTime nowUtc)
    {
        List = list;
        Client = client;
        Name = string.IsNullOrWhiteSpace(client.Name) ? "Unnamed company".Translate() : client.Name;
        Initial = Name[..1].ToUpperInvariant();
        Owner = client.Owner ?? string.Empty;
        Logo = ReadLogo(client.Logo);
        KeptBy = AccountantText.KeptBy(client.KeptBy);
        Holder = AccountantText.Holder(client.Holder);
        HolderVariant = AccountantText.HolderVariant(client.Holder);
        HolderDetail = AccountantText.HolderDetail(client);
        DueDate = client.NextDue is { } due ? AccountantText.Day(due) : "Nothing due".Translate();
        DueWhat = DueLine(client);
        var tone = AccountantClientList.ToneOf(client.NextDue, today);
        IsDueSoon = tone == DueTone.Soon;
        IsDueNear = tone == DueTone.Near;
        LastChange = client.LastChange is { } changed ? AccountantText.Day(changed.ToLocalTime()) : string.Empty;
        LastChangeBy = AccountantText.LastChangeBy(client);
        IsPremium = AccountantClientList.IsPremium(client, nowUtc);
        IsInvited = client.Holder == ClientBooksHolder.Invited;
        CanOpen = IsInvited || (client.FilePath != null && File.Exists(client.FilePath));
        HasFile = client.FilePath != null && File.Exists(client.FilePath);
        CanAttachKey = client.KeptBy == ClientBooksKeeper.Accountant;
    }

    /// <summary>The list the row is in, whose commands the row's menu runs, since a menu does not sit inside the list on screen.</summary>
    public AccountantClientsModalViewModel List { get; }

    public AccountantClient Client { get; }

    public string Name { get; }

    public string Initial { get; }

    public string Owner { get; }

    public Bitmap? Logo { get; }

    public string KeptBy { get; }

    public string Holder { get; }

    public BadgeVariant HolderVariant { get; }

    public bool HolderIsNeutral => HolderVariant == BadgeVariant.Neutral;

    public string HolderDetail { get; }

    public string DueDate { get; }

    public string DueWhat { get; }

    public bool IsDueSoon { get; }

    public bool IsDueNear { get; }

    public string LastChange { get; }

    public string LastChangeBy { get; }

    public bool IsPremium { get; }

    public string PlanText => IsPremium ? "Premium".Translate() : "Free".Translate();

    public BadgeVariant PlanVariant => IsPremium ? BadgeVariant.Primary : BadgeVariant.Neutral;

    public bool IsInvited { get; }

    /// <summary>An invited client has no books to open yet, so the button reminds them instead.</summary>
    public string OpenText => IsInvited ? "Remind".Translate() : "Open".Translate();

    public bool CanOpen { get; }

    public bool HasFile { get; }

    /// <summary>A client's key can only be tied to a file the accountant keeps, since a client's own file carries its plan with it.</summary>
    public bool CanAttachKey { get; }

    private static string DueLine(AccountantClient client)
    {
        var what = AccountantText.Show(client.NextDueWhat);
        var forText = AccountantText.Show(client.NextDueFor);
        return what.Length == 0 ? string.Empty : forText.Length == 0 ? what : "{0}, {1}".TranslateFormat(what, forText);
    }

    private static Bitmap? ReadLogo(string? logo)
    {
        if (string.IsNullOrEmpty(logo))
            return null;
        try
        {
            using var stream = new MemoryStream(Convert.FromBase64String(logo));
            return new Bitmap(stream);
        }
        catch (Exception)
        {
            return null;
        }
    }
}

/// <summary>The accountant's client list: every client's books, who has them, and what is due next.</summary>
public partial class AccountantClientsModalViewModel : ViewModelBase
{
    private CancellationTokenSource? _refresh;

    public AccountantClientsModalViewModel()
    {
        Filters.Add(new AccountantFilterPill(ClientListFilter.All, "All".Translate()) { IsSelected = true });
        Filters.Add(new AccountantFilterPill(ClientListFilter.NeedsAttention, "Needs attention".Translate()));
        Filters.Add(new AccountantFilterPill(ClientListFilter.WithYou, "With you".Translate()));
        Filters.Add(new AccountantFilterPill(ClientListFilter.WaitingForClients, "Waiting for clients".Translate()));
    }

    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    private string _practice = string.Empty;

    [ObservableProperty]
    private string _searchText = string.Empty;

    [ObservableProperty]
    private ClientListFilter _filter = ClientListFilter.All;

    [ObservableProperty]
    private string _referralLink = string.Empty;

    [ObservableProperty]
    private bool _hasReferralLink;

    [ObservableProperty]
    private bool _canOpenCopy;

    [ObservableProperty]
    private bool _isRefreshing;

    /// <summary>The line shown when the website could not be reached, so the accountant knows the list may be behind.</summary>
    [ObservableProperty]
    private string? _offlineText;

    [ObservableProperty]
    private bool _isEmpty;

    [ObservableProperty]
    private bool _hasNoMatches;

    /// <summary>The row whose Premium key is being attached, which shows the key box under the list.</summary>
    [ObservableProperty]
    private AccountantClientRow? _attachingRow;

    [ObservableProperty]
    private string _attachKey = string.Empty;

    [ObservableProperty]
    private string? _attachError;

    [ObservableProperty]
    private bool _isAttaching;

    public bool IsAttachOpen => AttachingRow != null;

    public string AttachTitle => AttachingRow == null ? string.Empty : "Attach {0}'s Premium key".TranslateFormat(AttachingRow.Name);

    partial void OnAttachingRowChanged(AccountantClientRow? value)
    {
        OnPropertyChanged(nameof(IsAttachOpen));
        OnPropertyChanged(nameof(AttachTitle));
    }

    public ObservableCollection<AccountantCount> Counts { get; } = [];

    public ObservableCollection<AccountantFilterPill> Filters { get; } = [];

    public ObservableCollection<AccountantClientRow> Clients { get; } = [];

    private static AccountantMode? Mode => App.AccountantMode;

    partial void OnSearchTextChanged(string value) => Rebuild();

    partial void OnFilterChanged(ClientListFilter value)
    {
        foreach (var pill in Filters)
            pill.IsSelected = pill.Filter == value;
        Rebuild();
    }

    /// <summary>Shows the list from what this computer knows, then brings it up to date from the website.</summary>
    public void Open()
    {
        if (Mode is not { } mode)
            return;

        AttachingRow = null;
        IsOpen = true;
        mode.Changed -= OnModeChanged;
        mode.Changed += OnModeChanged;
        Rebuild();
        _ = RefreshAsync(mode);
    }

    private async Task RefreshAsync(AccountantMode mode)
    {
        _refresh?.Cancel();
        var cts = _refresh = new CancellationTokenSource();
        IsRefreshing = true;
        try
        {
            await mode.LoadAsync();
            var reached = await mode.RefreshFromServerAsync(cts.Token);
            OfflineText = reached || mode.State.StatusCheckedAt is not { } checkedAt
                ? null
                : "Could not reach Argo. Copies and changes sent since {0} may not show yet.".TranslateFormat(DateFormatService.Format(checkedAt.ToLocalTime()));
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            if (_refresh == cts)
                IsRefreshing = false;
        }
    }

    private void OnModeChanged(object? sender, EventArgs e)
    {
        if (IsOpen)
            Rebuild();
    }

    /// <summary>Redraws the counts and rows from the saved list.</summary>
    public void Rebuild()
    {
        if (Mode is not { } mode)
            return;

        var state = mode.State;
        var today = DateTime.Today;
        var now = mode.UtcNow;

        Practice = state.PracticeName ?? AccountantText.Who(state.Profile);
        var code = state.Profile.Code;
        HasReferralLink = mode.IsVerified && !string.IsNullOrEmpty(code);
        ReferralLink = HasReferralLink ? AccountantUrls.ReferralLink(code!) : string.Empty;
        CanOpenCopy = mode.OpenCopy != null;

        var counts = AccountantClientList.Counts(state, today, now);
        Counts.Clear();
        Counts.Add(new AccountantCount(counts.WithYou.ToString(), "With you".Translate()));
        Counts.Add(new AccountantCount(counts.WaitingForClients.ToString(), "Waiting for clients".Translate()));
        Counts.Add(new AccountantCount(counts.DueSoon.ToString(), "Due in 14 days".Translate()));
        Counts.Add(new AccountantCount(counts.OnPremium.ToString(), "On Premium".Translate()));

        var search = SearchText.Trim();
        var rows = AccountantClientList.Ordered(state.Clients)
            .Where(c => AccountantClientList.Matches(c, Filter, today))
            .Where(c => search.Length == 0
                        || c.Name.Contains(search, StringComparison.CurrentCultureIgnoreCase)
                        || (c.Owner?.Contains(search, StringComparison.CurrentCultureIgnoreCase) ?? false))
            .Select(c => new AccountantClientRow(this, c, today, now))
            .ToList();

        Clients.Clear();
        foreach (var row in rows)
            Clients.Add(row);

        IsEmpty = state.Clients.Count == 0;
        HasNoMatches = !IsEmpty && rows.Count == 0;
    }

    [RelayCommand]
    private void Close()
    {
        _refresh?.Cancel();
        IsOpen = false;
        AttachingRow = null;
        if (Mode is { } mode)
            mode.Changed -= OnModeChanged;
    }

    [RelayCommand]
    private void SetFilter(ClientListFilter filter) => Filter = filter;

    [RelayCommand]
    private async Task OpenClient(AccountantClientRow? row)
    {
        if (row == null || Mode is not { } mode)
            return;

        if (row.IsInvited)
        {
            await RemindAsync(mode, row);
            return;
        }

        Close();
        await App.OpenAccountantClientAsync(row.Client);
    }

    private static async Task RemindAsync(AccountantMode mode, AccountantClientRow row)
    {
        if (await mode.RemindAsync(row.Client))
            await App.ShowInfoDialogAsync("Reminder sent".Translate(),
                "We emailed {0} that you are ready for their books.".TranslateFormat(row.Name));
        else
            await App.ShowConnectivityErrorAsync();
    }

    [RelayCommand]
    private static void ShowFile(AccountantClientRow? row)
    {
        if (row?.Client.FilePath is not { } path || !File.Exists(path))
            return;
        try
        {
            Core.Platform.FileManager.ShowFile(path);
        }
        catch (Exception ex)
        {
            App.ErrorLogger?.LogWarning($"Could not show a client file: {ex.Message}", "Accountant");
        }
    }

    [RelayCommand]
    private void StartAttachKey(AccountantClientRow? row)
    {
        AttachKey = string.Empty;
        AttachError = null;
        AttachingRow = row;
    }

    [RelayCommand]
    private void CancelAttachKey() => AttachingRow = null;

    [RelayCommand]
    private async Task ConfirmAttachKey()
    {
        if (AttachingRow is not { } row || Mode is not { } mode || IsAttaching)
            return;

        if (string.IsNullOrWhiteSpace(AttachKey))
        {
            AttachError = "Enter the client's Premium key.".Translate();
            return;
        }

        // The website ties the key to the company by its ID, which a file gets the first time it is added here.
        if (string.IsNullOrEmpty(row.Client.CompanyHash))
        {
            AttachError = "Open this client's file once first, then attach the key.".Translate();
            return;
        }

        IsAttaching = true;
        AttachError = null;
        try
        {
            var result = await mode.AttachKeyAsync(row.Client, AttachKey);
            if (result.Success)
            {
                AttachingRow = null;
                App.AddNotification("Premium key attached".Translate(),
                    "{0}'s books now have Premium on this computer.".TranslateFormat(row.Name));
            }
            else
            {
                AttachError = string.IsNullOrWhiteSpace(result.Message)
                    ? "That key could not be attached. Check it and try again.".Translate()
                    : result.Message;
            }
        }
        finally
        {
            IsAttaching = false;
        }
    }

    [RelayCommand]
    private async Task RemoveClient(AccountantClientRow? row)
    {
        if (row == null || Mode is not { } mode)
            return;

        if (!await App.ConfirmDialogAsync("Remove from list".Translate(),
                "Remove {0} from your client list? Their books are not changed.".TranslateFormat(row.Name),
                "Remove".Translate(), "Cancel".Translate()))
            return;

        await mode.RemoveClientAsync(row.Client);
    }

    [RelayCommand]
    private async Task InviteClient() => await ShareReferralLinkAsync(null);

    [RelayCommand]
    private async Task InviteToPremium(AccountantClientRow? row) => await ShareReferralLinkAsync(row);

    /// <summary>Copies a short message with the referral link, ready to paste into an email or text to the client.</summary>
    private async Task ShareReferralLinkAsync(AccountantClientRow? row)
    {
        if (!HasReferralLink || Mode?.State.Profile.Code is not { } code)
        {
            await App.ShowInfoDialogAsync("Referral link".Translate(),
                "Your referral link is ready once we have checked your membership.".Translate());
            return;
        }

        var url = AccountantUrls.ReferralUrl(code);
        var message = row == null
            ? "I use Argo Books for my clients' books. You can get it here: {0}".TranslateFormat(url)
            : "Premium lets me work on your books in Argo Books. You can get it here: {0}".TranslateFormat(url);

        if (await App.CopyToClipboardAsync(message))
            App.AddNotification("Copied".Translate(), "A message with your referral link is ready to paste into an email or text.".Translate());
    }

    [RelayCommand]
    private async Task CopyReferralLink()
    {
        if (Mode?.State.Profile.Code is { } code && await App.CopyToClipboardAsync(AccountantUrls.ReferralUrl(code)))
            App.AddNotification("Copied".Translate(), "Your referral link is on the clipboard.".Translate());
    }

    [RelayCommand]
    private async Task AddClientFile()
    {
        Close();
        await App.AddAccountantClientFileAsync();
    }

    [RelayCommand]
    private async Task OpenCopy()
    {
        if (Mode?.OpenCopy is not { } openCopy)
            return;
        Close();
        await openCopy();
    }

    [RelayCommand]
    private static void OpenLicence() => App.OpenAccountantLicence();
}
