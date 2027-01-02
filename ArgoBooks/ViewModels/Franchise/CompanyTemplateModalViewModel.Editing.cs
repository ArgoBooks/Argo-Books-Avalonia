using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using ArgoBooks.Core.Models.Franchise;
using ArgoBooks.Core.Services.Franchise;
using ArgoBooks.Localization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>One province's rate while a tax code is edited.</summary>
public partial class TemplateRateEdit(string province, string name, string rate) : ObservableObject
{
    public string Province { get; } = province;

    public string Name { get; } = name;

    [ObservableProperty]
    private string _rate = rate;
}

/// <summary>Editing the template: head office changes a copy, and saving puts it in the books as one step, as a new version once the old one has been handed out.</summary>
public partial class CompanyTemplateModalViewModel
{
    private enum EditKind
    {
        None,
        Account,
        Menu,
        TaxCode,
        Layout,
        Fee
    }

    private FranchiseTemplate? _draft;
    private string _savedJson = string.Empty;
    private EditKind _editing;
    private int _editIndex = -1;

    /// <summary>Raised once the template is saved, so the pages reload.</summary>
    public event EventHandler? Saved;

    [ObservableProperty] private bool _isEditing;
    [ObservableProperty] private bool _isEditingAccount;
    [ObservableProperty] private bool _isEditingMenu;
    [ObservableProperty] private bool _isEditingTaxCode;
    [ObservableProperty] private bool _isEditingLayout;
    [ObservableProperty] private bool _isEditingFee;
    [ObservableProperty] private string _editTitle = string.Empty;
    [ObservableProperty] private bool _canRemove;
    [ObservableProperty] private string _editError = string.Empty;
    [ObservableProperty] private bool _hasEditError;
    [ObservableProperty] private string _saveError = string.Empty;
    [ObservableProperty] private bool _hasSaveError;

    [ObservableProperty] private string _editNumber = string.Empty;
    [ObservableProperty] private string _editName = string.Empty;
    [ObservableProperty] private string? _editKindChoice;
    [ObservableProperty] private bool _editCounts;
    [ObservableProperty] private string _editReason = string.Empty;
    [ObservableProperty] private string? _editTaxCode;
    [ObservableProperty] private string _editSize = string.Empty;
    [ObservableProperty] private string? _editAccount;
    [ObservableProperty] private string _editPrice = string.Empty;
    [ObservableProperty] private bool _editFixedPrice;
    [ObservableProperty] private string _editUsedFor = string.Empty;
    [ObservableProperty] private string _editAccounts = string.Empty;
    [ObservableProperty] private string _editTotalOf = string.Empty;
    [ObservableProperty] private bool _editIsTotal;
    [ObservableProperty] private bool _editShowShare;
    [ObservableProperty] private string? _editBasis;
    [ObservableProperty] private string _editRate = string.Empty;
    [ObservableProperty] private bool _editTaxApplies = true;
    [ObservableProperty] private string _editPurpose = string.Empty;

    public List<TemplateRateEdit> EditRates { get; private set; } = [];

    public List<string> KindChoices { get; } = [KindName(FranchiseAccountKind.Sales), KindName(FranchiseAccountKind.CostOfSales), KindName(FranchiseAccountKind.Expense)];

    public List<string> BasisChoices { get; } = ["Share of gross sales".Translate(), "Same every month".Translate()];

    public List<string> TaxCodeChoices { get; private set; } = [];

    public List<string> SalesAccountChoices { get; private set; } = [];

    public List<string> ExpenseAccountChoices { get; private set; } = [];

    public bool EditIsSales => EditKindChoice == KindChoices[0];

    partial void OnEditKindChoiceChanged(string? value) => OnPropertyChanged(nameof(EditIsSales));

    private void StartDraft(FranchiseTemplate template)
    {
        _savedJson = JsonSerializer.Serialize(template);
        _draft = JsonSerializer.Deserialize<FranchiseTemplate>(_savedJson);
        StopEditing();
        SaveError = string.Empty;
        HasSaveError = false;
    }

    private void Reload()
    {
        if (_draft == null || FranchiseHubViewModel.BooksOf(App.CompanyManager?.CompanyData) is not { } books)
            return;
        Load(_draft, ShownProvinces(books));
    }

    private static List<string> ShownProvinces(FranchiseBooks books) => books.Locations.Select(l => l.Province).Distinct().Order().ToList();

    private void Choices(FranchiseTemplate template)
    {
        TaxCodeChoices = [.. template.TaxCodes.Select(c => c.Name).Prepend("None".Translate())];
        SalesAccountChoices = [.. template.Accounts.Where(a => a.Kind == FranchiseAccountKind.Sales).Select(a => $"{a.Number} {a.Name}")];
        ExpenseAccountChoices = [.. template.Accounts.Where(a => a.Kind != FranchiseAccountKind.Sales).Select(a => $"{a.Number} {a.Name}")];
        OnPropertyChanged(nameof(TaxCodeChoices));
        OnPropertyChanged(nameof(SalesAccountChoices));
        OnPropertyChanged(nameof(ExpenseAccountChoices));
    }

    private void Begin(EditKind kind, int index, string title)
    {
        if (!IsHeadOffice || _draft == null)
            return;
        Choices(_draft);
        _editing = kind;
        _editIndex = index;
        EditTitle = title;
        CanRemove = index >= 0;
        EditError = string.Empty;
        HasEditError = false;
        IsEditingAccount = kind == EditKind.Account;
        IsEditingMenu = kind == EditKind.Menu;
        IsEditingTaxCode = kind == EditKind.TaxCode;
        IsEditingLayout = kind == EditKind.Layout;
        IsEditingFee = kind == EditKind.Fee;
        IsEditing = true;
    }

    private void StopEditing()
    {
        _editing = EditKind.None;
        _editIndex = -1;
        IsEditing = IsEditingAccount = IsEditingMenu = IsEditingTaxCode = IsEditingLayout = IsEditingFee = false;
    }

    [RelayCommand]
    private void AddAccount() => EditAccountAt(-1);

    [RelayCommand]
    private void EditAccountRow(TemplateAccountRow? row) => EditAccountAt(row == null ? -1 : Accounts.IndexOf(row));

    private void EditAccountAt(int index)
    {
        if (_draft == null)
            return;
        var account = index >= 0 ? _draft.Accounts[index] : new FranchiseAccount { Kind = FranchiseAccountKind.Expense };
        Begin(EditKind.Account, index, index >= 0 ? "Account {0}".TranslateFormat(account.Number) : "New account".Translate());
        EditNumber = account.Number;
        EditName = account.Name;
        EditKindChoice = KindName(account.Kind);
        EditCounts = account.CountsTowardGrossSales;
        EditReason = account.LeftOutBecause ?? string.Empty;
        EditTaxCode = _draft.TaxCodes.FirstOrDefault(c => c.Key == account.TaxCode)?.Name ?? TaxCodeChoices[0];
    }

    [RelayCommand]
    private void AddMenuItem() => EditMenuAt(-1);

    [RelayCommand]
    private void EditMenuItem(TemplateMenuRow? row) => EditMenuAt(row == null ? -1 : Menu.IndexOf(row));

    private void EditMenuAt(int index)
    {
        if (_draft == null)
            return;
        var item = index >= 0 ? _draft.Menu[index] : new FranchiseMenuItem();
        Begin(EditKind.Menu, index, index >= 0 ? item.Name : "New menu item".Translate());
        EditName = item.Name;
        EditSize = item.Size ?? string.Empty;
        EditAccount = SalesAccountChoices.FirstOrDefault(a => a.StartsWith(item.AccountNumber + " ", StringComparison.Ordinal)) ?? SalesAccountChoices.FirstOrDefault();
        EditPrice = item.Price?.ToString("0.00", CultureInfo.CurrentCulture) ?? string.Empty;
        EditFixedPrice = !item.PriceMayChange;
    }

    [RelayCommand]
    private void AddTaxCode() => EditTaxCodeAt(-1);

    [RelayCommand]
    private void EditTaxCodeRow(TemplateTaxRow? row) => EditTaxCodeAt(row == null ? -1 : TaxCodes.IndexOf(row));

    private void EditTaxCodeAt(int index)
    {
        if (_draft == null)
            return;
        var code = index >= 0 ? _draft.TaxCodes[index] : new FranchiseTaxCode();
        Begin(EditKind.TaxCode, index, index >= 0 ? code.Name : "New tax code".Translate());
        EditName = code.Name;
        EditUsedFor = code.UsedFor;
        EditRates = [.. FranchiseTax.Provinces.Select(p => new TemplateRateEdit(p, FranchiseText.ProvinceName(p),
            code.Rates.TryGetValue(p, out var rate) ? rate.ToString("0.###", CultureInfo.CurrentCulture) : string.Empty))];
        OnPropertyChanged(nameof(EditRates));
    }

    [RelayCommand]
    private void AddLayoutLine() => EditLayoutAt(-1);

    [RelayCommand]
    private void EditLayoutLine(TemplateLayoutRow? row) => EditLayoutAt(row == null ? -1 : Layout.IndexOf(row));

    private void EditLayoutAt(int index)
    {
        if (_draft == null)
            return;
        var line = index >= 0 ? _draft.ReportLayout[index] : new FranchiseReportLine();
        Begin(EditKind.Layout, index, index >= 0 ? line.Title : "New report line".Translate());
        EditName = line.Title;
        EditAccounts = string.Join(", ", line.Accounts);
        EditTotalOf = string.Join(", ", line.TotalOf);
        EditIsTotal = line.IsTotal;
        EditShowShare = line.ShowShare;
    }

    [RelayCommand]
    private void AddFee() => EditFeeAt(-1);

    [RelayCommand]
    private void EditFeeRow(TemplateFeeRow? row) => EditFeeAt(row == null ? -1 : Fees.IndexOf(row));

    private void EditFeeAt(int index)
    {
        if (_draft == null)
            return;
        var fee = index >= 0 ? _draft.Fees[index] : new FranchiseFee();
        Begin(EditKind.Fee, index, index >= 0 ? fee.Name : "New fee".Translate());
        EditName = fee.Name;
        EditBasis = BasisChoices[fee.Basis == FeeBasis.PercentOfGrossSales ? 0 : 1];
        EditRate = index >= 0 ? fee.Rate.ToString(fee.Basis == FeeBasis.PercentOfGrossSales ? "0.##" : "0.00", CultureInfo.CurrentCulture) : string.Empty;
        EditAccount = ExpenseAccountChoices.FirstOrDefault(a => a.StartsWith(fee.AccountNumber + " ", StringComparison.Ordinal)) ?? ExpenseAccountChoices.FirstOrDefault();
        EditTaxApplies = fee.SalesTaxApplies;
        EditPurpose = fee.Purpose ?? string.Empty;
    }

    [RelayCommand]
    private void CancelEdit() => StopEditing();

    [RelayCommand]
    private void RemoveEdited()
    {
        if (_draft == null || _editIndex < 0)
            return;
        var problem = _editing switch
        {
            EditKind.Account => RemoveAccount(_draft, _editIndex),
            EditKind.Menu => Remove(_draft.Menu, _editIndex),
            EditKind.TaxCode => RemoveTaxCode(_draft, _editIndex),
            EditKind.Layout => Remove(_draft.ReportLayout, _editIndex),
            EditKind.Fee => Remove(_draft.Fees, _editIndex),
            _ => null
        };
        Finish(problem);
    }

    private static string? Remove<T>(List<T> list, int index)
    {
        list.RemoveAt(index);
        return null;
    }

    private static string? RemoveAccount(FranchiseTemplate template, int index)
    {
        var number = template.Accounts[index].Number;
        if (template.Menu.Any(m => m.AccountNumber == number))
            return "Move the menu items on this account to another one first.".Translate();
        if (template.Fees.Any(f => f.AccountNumber == number))
            return "A fee is booked to this account. Give the fee another account first.".Translate();
        template.Accounts.RemoveAt(index);
        foreach (var line in template.ReportLayout)
            line.Accounts.Remove(number);
        return null;
    }

    private static string? RemoveTaxCode(FranchiseTemplate template, int index)
    {
        var key = template.TaxCodes[index].Key;
        if (template.Accounts.Any(a => a.TaxCode == key))
            return "Accounts use this tax code. Give them another one first.".Translate();
        template.TaxCodes.RemoveAt(index);
        return null;
    }

    [RelayCommand]
    private void ApplyEdit()
    {
        if (_draft == null)
            return;
        var problem = _editing switch
        {
            EditKind.Account => ApplyAccount(_draft),
            EditKind.Menu => ApplyMenu(_draft),
            EditKind.TaxCode => ApplyTaxCode(_draft),
            EditKind.Layout => ApplyLayout(_draft),
            EditKind.Fee => ApplyFee(_draft),
            _ => null
        };
        Finish(problem);
    }

    private void Finish(string? problem)
    {
        if (problem != null)
        {
            EditError = problem;
            HasEditError = true;
            return;
        }
        StopEditing();
        Reload();
    }

    private static decimal? Number(string text) =>
        decimal.TryParse(text.Trim(), NumberStyles.Number, CultureInfo.CurrentCulture, out var value) ? value : null;

    private static string AccountNumberOf(string? choice) => choice?.Split(' ')[0] ?? string.Empty;

    private string? ApplyAccount(FranchiseTemplate template)
    {
        var number = EditNumber.Trim();
        if (!Regex.IsMatch(number, "^[0-9]{3,6}$"))
            return "An account number is three to six digits.".Translate();
        if (string.IsNullOrWhiteSpace(EditName))
            return "Give the account a name.".Translate();
        if (template.Accounts.Where((_, i) => i != _editIndex).Any(a => a.Number == number))
            return "Another account already has number {0}.".TranslateFormat(number);
        var kind = (FranchiseAccountKind)Math.Max(0, KindChoices.IndexOf(EditKindChoice ?? string.Empty));
        var counts = kind == FranchiseAccountKind.Sales && EditCounts;
        if (kind == FranchiseAccountKind.Sales && !counts && string.IsNullOrWhiteSpace(EditReason))
            return "Say why this account is left out of gross sales; the statement shows it.".Translate();
        var account = _editIndex >= 0 ? template.Accounts[_editIndex] : new FranchiseAccount();
        var oldNumber = account.Number;
        account.Number = number;
        account.Name = EditName.Trim();
        account.Kind = kind;
        account.CountsTowardGrossSales = counts;
        account.LeftOutBecause = kind == FranchiseAccountKind.Sales && !counts ? EditReason.Trim() : null;
        var codeIndex = TaxCodeChoices.IndexOf(EditTaxCode ?? string.Empty);
        account.TaxCode = codeIndex > 0 ? template.TaxCodes[codeIndex - 1].Key : null;
        if (_editIndex < 0)
        {
            template.Accounts.Add(account);
            template.Accounts.Sort((a, b) => string.CompareOrdinal(a.Number, b.Number));
        }
        else if (oldNumber != number)
        {
            foreach (var item in template.Menu.Where(m => m.AccountNumber == oldNumber))
                item.AccountNumber = number;
            foreach (var fee in template.Fees.Where(f => f.AccountNumber == oldNumber))
                fee.AccountNumber = number;
            foreach (var line in template.ReportLayout)
                line.Accounts = [.. line.Accounts.Select(a => a == oldNumber ? number : a)];
        }
        return null;
    }

    private string? ApplyMenu(FranchiseTemplate template)
    {
        if (string.IsNullOrWhiteSpace(EditName))
            return "Give the item a name.".Translate();
        if (string.IsNullOrEmpty(EditAccount))
            return "Choose the sales account the item is sold on.".Translate();
        decimal? price = null;
        if (!string.IsNullOrWhiteSpace(EditPrice))
        {
            price = Number(EditPrice);
            if (price is null or < 0m)
                return "Enter the price as an amount, or leave it empty for any amount.".Translate();
        }
        if (EditFixedPrice && price == null)
            return "A price head office sets needs an amount.".Translate();
        var item = _editIndex >= 0 ? template.Menu[_editIndex] : new FranchiseMenuItem();
        item.Name = EditName.Trim();
        item.Size = string.IsNullOrWhiteSpace(EditSize) ? null : EditSize.Trim();
        item.AccountNumber = AccountNumberOf(EditAccount);
        item.Price = price;
        item.PriceMayChange = !EditFixedPrice;
        if (_editIndex < 0)
            template.Menu.Add(item);
        return null;
    }

    private string? ApplyTaxCode(FranchiseTemplate template)
    {
        if (string.IsNullOrWhiteSpace(EditName))
            return "Give the tax code a name.".Translate();
        var rates = new Dictionary<string, decimal>();
        foreach (var rate in EditRates)
        {
            if (string.IsNullOrWhiteSpace(rate.Rate))
                continue;
            if (Number(rate.Rate) is not { } value || value < 0m || value > 30m)
                return "Enter {0}'s rate as a percent.".TranslateFormat(rate.Name);
            rates[rate.Province] = value;
        }
        if (rates.Count == 0)
            return "Enter the rate for at least one province.".Translate();
        var code = _editIndex >= 0 ? template.TaxCodes[_editIndex] : new FranchiseTaxCode { Key = Key(EditName, template.TaxCodes.Select(c => c.Key)) };
        code.Name = EditName.Trim();
        code.UsedFor = EditUsedFor.Trim();
        code.Rates = rates;
        if (_editIndex < 0)
            template.TaxCodes.Add(code);
        return null;
    }

    private string? ApplyLayout(FranchiseTemplate template)
    {
        if (string.IsNullOrWhiteSpace(EditName))
            return "Give the line a title.".Translate();
        var title = EditName.Trim();
        if (template.ReportLayout.Where((_, i) => i != _editIndex).Any(l => l.Title == title))
            return "Another line already has that title.".Translate();
        var accounts = Items(EditAccounts);
        var totalOf = Items(EditTotalOf);
        if (EditIsTotal)
        {
            var titles = template.ReportLayout.Select(l => l.Title).ToHashSet();
            if (totalOf.Count == 0 || totalOf.Any(t => !titles.Contains(t.TrimStart('-'))))
                return "A total adds up lines above it, by their titles; put a minus before one to take it off.".Translate();
        }
        else if (accounts.Count == 0 || accounts.Any(a => a != ReportLayoutFigures.Refunds && template.Account(a) == null))
        {
            return "List the account numbers the line adds up, or \"refunds\".".Translate();
        }
        var line = _editIndex >= 0 ? template.ReportLayout[_editIndex] : new FranchiseReportLine();
        line.Title = title;
        line.IsTotal = EditIsTotal;
        line.Accounts = EditIsTotal ? [] : accounts;
        line.TotalOf = EditIsTotal ? totalOf : [];
        line.ShowShare = EditShowShare;
        if (_editIndex < 0)
            template.ReportLayout.Add(line);
        return null;
    }

    private string? ApplyFee(FranchiseTemplate template)
    {
        if (string.IsNullOrWhiteSpace(EditName))
            return "Give the fee a name.".Translate();
        var basis = BasisChoices.IndexOf(EditBasis ?? string.Empty) == 1 ? FeeBasis.Monthly : FeeBasis.PercentOfGrossSales;
        if (Number(EditRate) is not { } rate || rate < 0m || basis == FeeBasis.PercentOfGrossSales && rate > 100m)
            return basis == FeeBasis.PercentOfGrossSales ? "Enter the fee as a percent of gross sales.".Translate() : "Enter the fee's monthly amount.".Translate();
        if (string.IsNullOrEmpty(EditAccount))
            return "Choose the account the fee is booked to in each location.".Translate();
        var fee = _editIndex >= 0 ? template.Fees[_editIndex] : new FranchiseFee { Key = Key(EditName, template.Fees.Select(f => f.Key)) };
        fee.Name = EditName.Trim();
        fee.Basis = basis;
        fee.Rate = rate;
        fee.AccountNumber = AccountNumberOf(EditAccount);
        fee.SalesTaxApplies = EditTaxApplies;
        fee.Purpose = string.IsNullOrWhiteSpace(EditPurpose) ? null : EditPurpose.Trim();
        if (_editIndex < 0)
            template.Fees.Add(fee);
        return null;
    }

    private static List<string> Items(string text) =>
        [.. text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)];

    private static string Key(string name, IEnumerable<string> taken)
    {
        var used = taken.ToHashSet();
        var key = Regex.Replace(name.Trim().ToLowerInvariant(), "[^a-z0-9]+", "-").Trim('-');
        if (key.Length == 0)
            key = "item";
        var candidate = key;
        for (var n = 2; used.Contains(candidate); n++)
            candidate = $"{key}-{n}";
        return candidate;
    }

    /// <summary>Why the template can't be saved as it is, or null when it can.</summary>
    private string? SaveProblem()
    {
        if (!int.TryParse(ReportDueDay.Trim(), NumberStyles.Integer, CultureInfo.CurrentCulture, out var due) || due is < 1 or > 28)
            return "The report due day is a day from 1 to 28.".Translate();
        if (!int.TryParse(PaymentDay.Trim(), NumberStyles.Integer, CultureInfo.CurrentCulture, out var pay) || pay is < 1 or > 28)
            return "The collection day is a day from 1 to 28.".Translate();
        if (pay <= due)
            return "Fees are collected after the report is due, so the collection day comes later.".Translate();
        if (!Regex.IsMatch(ReportsEmail.Trim(), @"^[^@\s]+@[^@\s]+\.[^@\s]+$"))
            return "Enter the address told when a report arrives.".Translate();
        if (_draft is { } template && template.Accounts.All(a => !(a.Kind == FranchiseAccountKind.Sales && a.CountsTowardGrossSales)))
            return "At least one sales account has to count toward gross sales.".Translate();
        return null;
    }

    /// <summary>Puts the edited template in the books, returning false and saying why when it can't be saved.</summary>
    private bool SaveDraft()
    {
        var data = App.CompanyManager?.CompanyData;
        if (_draft == null || data?.Franchise is not { } books)
            return false;
        if (IsEditing)
            ApplyEdit();
        if (IsEditing)
            return false;
        if (SaveProblem() is { } problem)
        {
            SaveError = problem;
            HasSaveError = true;
            return false;
        }
        HasSaveError = false;
        _draft.ReportDueDay = int.Parse(ReportDueDay.Trim(), CultureInfo.CurrentCulture);
        _draft.PaymentDay = int.Parse(PaymentDay.Trim(), CultureInfo.CurrentCulture);
        _draft.HeadOffice.ReportsEmail = ReportsEmail.Trim();
        _draft.RefundsComeOff = RefundsComeOff;
        _draft.SendProfitAndLoss = SendProfitAndLoss;
        _draft.LocationsMayAddBelow = LocationsMayAddBelow;
        if (JsonSerializer.Serialize(_draft) == _savedJson)
            return true;

        var draft = _draft;
        Services.FranchiseSteps.Run(data, "Edit the company template".Translate(), d =>
        {
            var held = d.Franchise!;
            // A template already in locations' hands changes only as a new version, so each location can tell it has an older one.
            if (held.Locations.Any(l => l.TemplateVersion == held.Template.Version))
                draft.Version = held.Template.Version + 1;
            draft.UpdatedAt = FranchiseHubViewModel.Today;
            HeadOfficeBooks.FillHeadOffice(draft, d);
            held.Template = draft;
        });
        StartDraft(data.Franchise!.Template);
        Saved?.Invoke(this, EventArgs.Empty);
        return true;
    }
}
