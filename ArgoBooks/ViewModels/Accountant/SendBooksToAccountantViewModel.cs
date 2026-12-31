using System.Collections.ObjectModel;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Services.Accountant;
using ArgoBooks.Core.Validation;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>A dividing date in the send window's list, or the choice to pick another date.</summary>
public sealed record DividingDateItem(string Label, DateTime? Date)
{
    public override string ToString() => Label;
}

/// <summary>What the client chose for books to work on, for the app to make and send the copy.</summary>
public sealed record BooksToSend(AccountantContact Accountant, DateTime DividingDate, string Password, bool IncludeReceipts, bool ThroughArgo);

/// <summary>"Books to work on" in Send to Accountant: the accountant, the dividing date, the copy's password, how it travels and the receipts.</summary>
public sealed partial class SendBooksToAccountantViewModel : ViewModelBase
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AccountantInitial), nameof(AccountantShownName), nameof(HasAccountantShown))]
    private string _accountantName = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AccountantDetail))]
    private string _accountantFirm = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AccountantDetail), nameof(AccountantShownName), nameof(HasAccountantShown))]
    private string _accountantEmail = string.Empty;

    [ObservableProperty]
    private bool _accountantVerified;

    /// <summary>Whether the accountant's name, firm and email show as boxes to type in, rather than as the card.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowAccountantCard))]
    private bool _isEditingAccountant;

    public bool ShowAccountantCard => !IsEditingAccountant;

    [RelayCommand]
    private void EditAccountant() => IsEditingAccountant = true;

    public string AccountantShownName => AccountantName.Trim() is { Length: > 0 } name ? name : AccountantEmail.Trim();

    public bool HasAccountantShown => AccountantShownName.Length > 0;

    public string AccountantInitial => AccountantCopyText.Initial(AccountantShownName);

    public string AccountantDetail => string.Join(" · ", new[] { AccountantFirm, AccountantEmail }.Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s.Trim()));

    public ObservableCollection<DividingDateItem> DividingDates { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOtherDate))]
    private DividingDateItem? _selectedDividingDate;

    public bool IsOtherDate => SelectedDividingDate is { Date: null };

    [ObservableProperty]
    private DateTimeOffset? _otherDate;

    [ObservableProperty]
    private string _password = string.Empty;

    [ObservableProperty]
    private string _passwordAgain = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SaveTheFile))]
    private bool _throughArgo = true;

    public bool SaveTheFile
    {
        get => !ThroughArgo;
        set => ThroughArgo = !value;
    }

    [ObservableProperty]
    private bool _includeReceipts = true;

    [ObservableProperty]
    private string _receiptsText = string.Empty;

    [ObservableProperty]
    private string? _emailError;

    [ObservableProperty]
    private string? _passwordError;

    [ObservableProperty]
    private string? _dateError;

    public string DividingLabel => "{0} can change records dated up to".TranslateFormat(Who);

    public string PasswordHint => "At least 8 characters, separate from your company password. Tell {0} the password by phone or text, not in the same email.".TranslateFormat(Who);

    public string ThroughArgoDetail => "{0} gets a download link by email. Argo's server holds only the locked file, for 14 days.".TranslateFormat(Who);

    public string LockText => "While {0} has your books, records dated on or before {1} can't be changed or deleted. You can still add new ones, and everything after that date works as normal."
        .TranslateFormat(Who, ChosenDate() is { } date ? DateFormatService.Format(date) : "the date you choose".Translate());

    private string Who => AccountantShownName.Length > 0 ? AccountantShownName : "Your accountant".Translate();

    partial void OnAccountantNameChanged(string value) => WhoChanged();

    partial void OnAccountantEmailChanged(string value)
    {
        EmailError = null;
        WhoChanged();
    }

    partial void OnSelectedDividingDateChanged(DividingDateItem? value)
    {
        DateError = null;
        OnPropertyChanged(nameof(LockText));
    }

    partial void OnOtherDateChanged(DateTimeOffset? value)
    {
        DateError = null;
        OnPropertyChanged(nameof(LockText));
    }

    partial void OnPasswordChanged(string value) => PasswordError = null;

    partial void OnPasswordAgainChanged(string value) => PasswordError = null;

    private void WhoChanged()
    {
        OnPropertyChanged(nameof(DividingLabel));
        OnPropertyChanged(nameof(PasswordHint));
        OnPropertyChanged(nameof(ThroughArgoDetail));
        OnPropertyChanged(nameof(LockText));
    }

    /// <summary>Fills the section from the open company: its accountant, the offered dividing dates and its receipts.</summary>
    public void Load(CompanyData data, DateTime today)
    {
        var company = data.Settings.Company;
        AccountantName = company.AccountantName ?? string.Empty;
        AccountantFirm = company.AccountantFirm ?? string.Empty;
        AccountantEmail = company.AccountantEmail ?? string.Empty;
        AccountantVerified = company.AccountantVerified;
        IsEditingAccountant = !HasAccountantShown;

        DividingDates.Clear();
        foreach (var choice in OfferedDates(data, today))
            DividingDates.Add(choice);
        DividingDates.Add(new DividingDateItem("Another date...".Translate(), null));
        SelectedDividingDate = DividingDates[0];
        OtherDate = new DateTimeOffset(today.Date.AddDays(-1));

        Password = string.Empty;
        PasswordAgain = string.Empty;
        ThroughArgo = true;
        IncludeReceipts = true;
        EmailError = null;
        PasswordError = null;
        DateError = null;
        ReceiptsText = "Include receipts".Translate();
    }

    private static IEnumerable<DividingDateItem> OfferedDates(CompanyData data, DateTime today) =>
        Core.Services.Accountant.DividingDates.Offered(data, today).Select(c => new DividingDateItem(c.Kind switch
        {
            DividingDateKind.EndOfLastFinancialYear => "{0}, the end of your last financial year".TranslateFormat(DateFormatService.Format(c.Date)),
            DividingDateKind.EndOfLastQuarter => "{0}, the end of the last quarter".TranslateFormat(DateFormatService.Format(c.Date)),
            _ => "{0}, the end of last month".TranslateFormat(DateFormatService.Format(c.Date))
        }, c.Date));

    /// <summary>Shows the receipts' count and size once they are loaded.</summary>
    public void ShowReceipts(int count, long bytes) =>
        ReceiptsText = count == 0
            ? "Include receipts (none yet)".Translate()
            : "Include receipts ({0} files, {1})".TranslateFormat(count.ToString("N0"), Utilities.FileSizeText.Format(bytes));

    private DateTime? ChosenDate() => SelectedDividingDate?.Date ?? OtherDate?.Date;

    /// <summary>Checks what was typed and returns the choices, or null with the reason shown beside the field.</summary>
    public BooksToSend? Collect(string? storedEmail)
    {
        EmailError = null;
        PasswordError = null;
        DateError = null;

        var email = AccountantEmail.Trim();
        if (ThroughArgo && email.Length == 0)
            EmailError = "Enter your accountant's email address, or choose Save the file.".Translate();
        else if (email.Length > 0 && !DataValidator.IsValidOrUnchangedEmail(email, storedEmail))
            EmailError = "Enter a valid email address.".Translate();
        if (EmailError != null)
            IsEditingAccountant = true;

        if (ChosenDate() is not { } date)
            DateError = "Choose the last day your accountant may change.".Translate();
        else if (date.Date >= DateTime.Today.AddDays(1))
            DateError = "Choose a day that has already passed.".Translate();

        if (Password.Length < AccountantCopyService.MinimumPasswordLength)
            PasswordError = "Use at least {0} characters.".TranslateFormat(AccountantCopyService.MinimumPasswordLength);
        else if (Password != PasswordAgain)
            PasswordError = "The two passwords are not the same.".Translate();

        if (EmailError != null || DateError != null || PasswordError != null)
            return null;

        var contact = new AccountantContact
        {
            Name = AccountantName.Trim(),
            Firm = AccountantFirm.Trim() is { Length: > 0 } firm ? firm : null,
            Email = email.Length > 0 ? email : null
        };
        return new BooksToSend(contact, ChosenDate()!.Value.Date, Password, IncludeReceipts, ThroughArgo);
    }

    /// <summary>Forgets the typed passwords once the copy is made or the window closes.</summary>
    public void ClearPasswords()
    {
        Password = string.Empty;
        PasswordAgain = string.Empty;
    }
}
