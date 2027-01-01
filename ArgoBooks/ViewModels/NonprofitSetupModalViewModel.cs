using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Nonprofit;
using ArgoBooks.Core.Services.Nonprofit;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>Nonprofit setup: the registration receipts print, who signs them and how they are numbered, and how each expense category splits by function.</summary>
public partial class NonprofitSetupModalViewModel : ViewModelBase
{
    public const int OrganizationTab = 0;
    public const int ReceiptsTab = 1;
    public const int FunctionsTab = 2;

    private string _snapshot = string.Empty;

    private static CompanyData? Data => App.CompanyManager?.CompanyData;

    public event EventHandler? Saved;

    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOrganizationTab), nameof(IsReceiptsTab), nameof(IsFunctionsTab))]
    private int _selectedTab;

    public bool IsOrganizationTab => SelectedTab == OrganizationTab;

    public bool IsReceiptsTab => SelectedTab == ReceiptsTab;

    public bool IsFunctionsTab => SelectedTab == FunctionsTab;

    [ObservableProperty]
    private bool _isCanada;

    [ObservableProperty]
    private bool _isUnitedStates;

    [ObservableProperty]
    private bool _isUnitedKingdom;

    [ObservableProperty]
    private string _registrationLabel = string.Empty;

    [ObservableProperty]
    private string _registrationHelp = string.Empty;

    [ObservableProperty]
    private string _registrationNumber = string.Empty;

    [ObservableProperty]
    private string _ein = string.Empty;

    [ObservableProperty]
    private string _nameOnFile = string.Empty;

    [ObservableProperty]
    private string _addressOnFile = string.Empty;

    [ObservableProperty]
    private string _receiptLocality = string.Empty;

    [ObservableProperty]
    private string _signatoryName = string.Empty;

    [ObservableProperty]
    private string _signatoryTitle = string.Empty;

    [ObservableProperty]
    private Bitmap? _signature;

    [ObservableProperty]
    private bool _hasSignature;

    [ObservableProperty]
    private string _receiptPrefix = string.Empty;

    [ObservableProperty]
    private string _nextNumberText = string.Empty;

    [ObservableProperty]
    private string _minimumText = string.Empty;

    [ObservableProperty]
    private string _emailSubject = string.Empty;

    [ObservableProperty]
    private string _emailMessage = string.Empty;

    [ObservableProperty]
    private string _functionsHelp = string.Empty;

    [ObservableProperty]
    private List<FunctionSplitRow> _functions = [];

    public void Open()
    {
        Load();
        SelectedTab = OrganizationTab;
        IsOpen = true;
    }

    public void Open(int tab)
    {
        Load();
        SelectedTab = tab;
        IsOpen = true;
    }

    private void Load()
    {
        if (Data is not { } data)
            return;
        var company = data.Settings.Company;
        var setup = company.Nonprofit ?? new NonprofitSetup();
        var country = NonprofitPack.CountryOf(company.Country);
        IsCanada = country is NonprofitCountry.Canada or NonprofitCountry.Other;
        IsUnitedStates = country == NonprofitCountry.UnitedStates;
        IsUnitedKingdom = country == NonprofitCountry.UnitedKingdom;
        RegistrationLabel = country switch
        {
            NonprofitCountry.Canada => "Charitable registration number".Translate(),
            NonprofitCountry.UnitedKingdom => "Registered charity number".Translate(),
            _ => "Registration number".Translate()
        };
        RegistrationHelp = country switch
        {
            NonprofitCountry.Canada => "As on your CRA registration letter: 9 digits, RR and 4 digits. Every official receipt prints it.".Translate(),
            NonprofitCountry.UnitedKingdom => "From the Charity Commission's register. Gift Aid declarations print it.".Translate(),
            _ => "Printed on every receipt.".Translate()
        };
        RegistrationNumber = setup.RegistrationNumber ?? string.Empty;
        Ein = setup.Ein ?? string.Empty;
        NameOnFile = setup.NameOnFile ?? company.Name;
        AddressOnFile = setup.AddressOnFile ?? string.Join("\n", new[]
        {
            company.Address,
            string.Join(" ", new[] { string.Join(", ", new[] { company.City, company.ProvinceState }.Where(s => !string.IsNullOrWhiteSpace(s))), company.PostalCode }
                .Where(s => !string.IsNullOrWhiteSpace(s)))
        }.Where(s => !string.IsNullOrWhiteSpace(s)));
        ReceiptLocality = setup.ReceiptLocality ?? company.City ?? string.Empty;
        SignatoryName = setup.SignatoryName ?? string.Empty;
        SignatoryTitle = setup.SignatoryTitle ?? string.Empty;
        var signature = NonprofitSignature.Load(data);
        Signature = signature == null ? null : new Bitmap(new MemoryStream(signature));
        HasSignature = Signature != null;
        ReceiptPrefix = setup.ReceiptPrefix ?? string.Empty;
        NextNumberText = setup.NextReceiptNumber.ToString(CultureInfo.CurrentCulture);
        MinimumText = setup.MinimumToReceipt?.ToString("0.00", CultureInfo.CurrentCulture) ?? string.Empty;
        EmailSubject = setup.EmailSubject ?? string.Empty;
        EmailMessage = setup.EmailMessage ?? string.Empty;

        FunctionsHelp = country switch
        {
            NonprofitCountry.UnitedStates => "The statement of activities shows expenses by function, as Form 990's Part IX does. Direct costs of an event come off the event's revenue instead.".Translate(),
            NonprofitCountry.UnitedKingdom => "The Statement of Financial Activities shows charitable activities apart from raising funds.".Translate(),
            _ => "The T3010 asks how much went on charitable programs (line 5000), management and administration (5010) and fundraising (5020).".Translate()
        };
        var used = data.Expenses.Select(e => data.GetProduct(e.LineItems.FirstOrDefault()?.ProductId ?? string.Empty)?.CategoryId).ToHashSet();
        Functions = data.Categories.Where(c => c.Type == CategoryType.Expense && used.Contains(c.Id))
            .Select(c => new FunctionSplitRow(c.Id, c.Name, setup.Functions.FirstOrDefault(f => f.CategoryId == c.Id) ?? new ExpenseFunctionSplit { CategoryId = c.Id }, IsUnitedStates))
            .ToList();
        _snapshot = Snapshot();
    }

    private string Snapshot() => string.Join("|", RegistrationNumber, Ein, NameOnFile, AddressOnFile, ReceiptLocality, SignatoryName, SignatoryTitle,
        ReceiptPrefix, NextNumberText, MinimumText, EmailSubject, EmailMessage,
        string.Join(";", Functions.Select(f => $"{f.Program}/{f.Management}/{f.Fundraising}/{f.IsEventDirectCost}")));

    [RelayCommand]
    private async Task RequestCloseAsync()
    {
        if (Snapshot() != _snapshot && !await ConfirmDiscardEditsAsync())
            return;
        IsOpen = false;
    }

    [RelayCommand]
    private void Save()
    {
        if (Data is not { } data)
            return;
        var setup = data.Settings.Company.Nonprofit ??= new NonprofitSetup();
        static string? Text(string value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        setup.RegistrationNumber = Text(RegistrationNumber);
        setup.Ein = Text(Ein);
        setup.NameOnFile = Text(NameOnFile);
        setup.AddressOnFile = Text(AddressOnFile);
        setup.ReceiptLocality = Text(ReceiptLocality);
        setup.SignatoryName = Text(SignatoryName);
        setup.SignatoryTitle = Text(SignatoryTitle);
        setup.ReceiptPrefix = Text(ReceiptPrefix);
        setup.NextReceiptNumber = int.TryParse(NextNumberText, NumberStyles.Integer, CultureInfo.CurrentCulture, out var next) && next > 0 ? next : 1;
        setup.MinimumToReceipt = decimal.TryParse(MinimumText, NumberStyles.Number, CultureInfo.CurrentCulture, out var minimum) && minimum > 0 ? minimum : null;
        setup.EmailSubject = Text(EmailSubject);
        setup.EmailMessage = Text(EmailMessage);
        setup.Functions = Functions.Select(f => f.ToSplit()).ToList();
        IsOpen = false;
        Saved?.Invoke(this, EventArgs.Empty);
    }
}

/// <summary>One expense category's split between programs, management and fundraising.</summary>
public partial class FunctionSplitRow : ObservableObject
{
    private readonly string _categoryId;

    public FunctionSplitRow(string categoryId, string name, ExpenseFunctionSplit split, bool showEventCost)
    {
        _categoryId = categoryId;
        Name = name;
        ShowEventCost = showEventCost;
        _program = split.ProgramPercent.ToString("0", CultureInfo.CurrentCulture);
        _management = split.ManagementPercent.ToString("0", CultureInfo.CurrentCulture);
        _fundraising = split.FundraisingPercent.ToString("0", CultureInfo.CurrentCulture);
        _isEventDirectCost = split.IsEventDirectCost;
    }

    public string Name { get; }

    public bool ShowEventCost { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TotalError))]
    private string _program;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TotalError))]
    private string _management;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TotalError))]
    private string _fundraising;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSplit))]
    private bool _isEventDirectCost;

    public bool IsSplit => !IsEventDirectCost;

    private static decimal Number(string text) => decimal.TryParse(text, NumberStyles.Number, CultureInfo.CurrentCulture, out var n) ? n : 0;

    public string TotalError => IsEventDirectCost || Number(Program) + Number(Management) + Number(Fundraising) == 100 ? string.Empty : "Adds up to {0}%".TranslateFormat(
        (Number(Program) + Number(Management) + Number(Fundraising)).ToString("0", CultureInfo.CurrentCulture));

    public ExpenseFunctionSplit ToSplit() => new()
    {
        CategoryId = _categoryId,
        ProgramPercent = Number(Program),
        ManagementPercent = Number(Management),
        FundraisingPercent = Number(Fundraising),
        IsEventDirectCost = IsEventDirectCost
    };
}
