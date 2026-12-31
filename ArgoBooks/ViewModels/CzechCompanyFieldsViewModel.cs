using ArgoBooks.Core.Models.Czech;
using ArgoBooks.Core.Services.Czech;
using ArgoBooks.Localization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace ArgoBooks.ViewModels;

/// <summary>Edit Company's Czechia section: the IČO, the register entry and the account QR Platba codes pay.</summary>
public partial class CzechCompanyFieldsViewModel : ObservableObject
{
    private CompanyCzech? _loaded;

    // Errors on a box still being typed into wait until the owner saves.
    private bool _checked;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IcoError), nameof(HasChanges))]
    private string _ico = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasChanges))]
    private string _registerEntry = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(BankAccountError), nameof(Iban), nameof(HasChanges))]
    private string _bankAccount = "";

    public string? IcoError => (_checked || CzechIds.CleanIco(Ico).Length >= 8) && !string.IsNullOrWhiteSpace(Ico) && !CzechIds.IsIco(Ico)
        ? CzechIds.IcoMessage.Translate()
        : null;

    public string? BankAccountError => _checked && !string.IsNullOrWhiteSpace(BankAccount) && CzechBankAccounts.Parse(BankAccount) == null
        ? CzechBankAccounts.AccountMessage.Translate()
        : null;

    /// <summary>The account's IBAN, shown in a grey tag inside the box once the account reads.</summary>
    public string? Iban => CzechBankAccounts.Parse(BankAccount) is { } account ? CzechBankAccounts.Grouped(CzechBankAccounts.Iban(account)) : null;

    public bool HasErrors => IcoError != null || BankAccountError != null;

    public bool HasChanges => !Equals(ToSave(), _loaded);

    /// <summary>Fills the section from the company's saved details. A business with no register entry yet starts with the trade register's wording.</summary>
    public void Load(CompanyCzech? czech)
    {
        _checked = false;
        _loaded = czech;
        Ico = czech?.Ico ?? "";
        RegisterEntry = czech?.RegisterEntry ?? CzechIds.TradeRegisterEntry;
        BankAccount = czech?.BankAccount ?? "";
        _loaded = czech?.RegisterEntry == null ? ToSave() : czech;
        RaiseErrors();
    }

    /// <summary>Shows every error and says whether the section can be saved.</summary>
    public bool Validate()
    {
        _checked = true;
        RaiseErrors();
        return !HasErrors;
    }

    /// <summary>The details to save, keeping the flat tax set in its own window.</summary>
    public CompanyCzech? ToSave()
    {
        var czech = new CompanyCzech
        {
            Ico = CzechIds.CleanIco(Ico) is { Length: > 0 } ico ? ico : null,
            RegisterEntry = string.IsNullOrWhiteSpace(RegisterEntry) ? null : RegisterEntry.Trim(),
            BankAccount = CzechBankAccounts.Parse(BankAccount)?.ToString() ?? (string.IsNullOrWhiteSpace(BankAccount) ? null : BankAccount.Trim()),
            FlatTax = _loaded?.FlatTax
        };
        return czech == new CompanyCzech() ? null : czech;
    }

    private void RaiseErrors()
    {
        OnPropertyChanged(nameof(IcoError));
        OnPropertyChanged(nameof(BankAccountError));
    }
}
