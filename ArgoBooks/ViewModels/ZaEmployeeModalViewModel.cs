using System.ComponentModel;
using System.Globalization;
using System.Text.Json;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Za;
using ArgoBooks.Core.Models.Payroll.Za.Rates;
using ArgoBooks.Core.Services.Payroll.Za;
using ArgoBooks.Core.Services.Payroll.Za.Rates;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>The South African employee window: details, pay, tax, funds and medical aid, UIF and ETI, and pay from before Argo Books.</summary>
public partial class ZaEmployeeModalViewModel : ViewModelBase, ICompanyWindow
{
    private static readonly HashSet<string> Inputs =
    [
        nameof(FirstNames), nameof(Surname), nameof(IdentityIndex), nameof(IdNumber), nameof(PassportNumber), nameof(PermitNumber), nameof(PassportCountry),
        nameof(DateOfBirth), nameof(TaxNumber), nameof(DateJoined), nameof(IsDirector),
        nameof(FrequencyIndex), nameof(PayTypeIndex), nameof(PayAmount), nameof(HoursPerWeek), nameof(DaysPerWeek), nameof(WorksSundays),
        nameof(MinimumIndex), nameof(OwnMinimum), nameof(PayFrom), nameof(HasCompanyCar), nameof(CarValue), nameof(CarMaintenancePlan),
        nameof(CarMostlyBusiness), nameof(CarEmployeePays),
        nameof(TaxMethodIndex), nameof(ExtraTax), nameof(DirectivePercent), nameof(DirectiveAmount), nameof(DirectiveYearIndex),
        nameof(MedicalIndex), nameof(MedicalPeople), nameof(MedicalContribution), nameof(MedicalEmployer),
        nameof(PaysUif), nameof(EtiEmployedFrom), nameof(EtiMonthsBefore), nameof(EtiConnected), nameof(EtiDomestic),
        nameof(LeaveFrom), nameof(LeaveDays),
    ];

    private readonly ZaPayrollRateService _rates;
    private Employee? _editing;
    private bool _loading;
    private bool _refreshing;
    private int _openRequests;
    private string _snapshot = string.Empty;

    public ZaEmployeeModalViewModel(ZaPayrollRateService? rates = null, DateTime? asOf = null)
    {
        _rates = rates ?? ZaPayrollRateService.Shared;
        AsOf = asOf;
    }

    /// <summary>The day the window works its notes out for; today unless a test sets another.</summary>
    public DateTime? AsOf { get; set; }

    private DateTime Today => (AsOf ?? DateTime.Today).Date;

    /// <summary>Raised after a save or its undo, so the payroll pages reload.</summary>
    public event EventHandler? Saved;

    /// <summary>The wait for the first read of the South African editions, which finishes once the form is filled in.</summary>
    internal Task RatesLoaded { get; private set; } = Task.CompletedTask;

    private static CompanyData? Data => App.CompanyManager?.CompanyData;

    private static ZaPayrollSetup Setup => Data?.Settings.Company.ZaPayroll ?? new ZaPayrollSetup();

    private ZaPayrollRateTable? Rates =>
        _rates.IsLoaded ? _rates.GetForDate(Today) ?? _rates.GetAll().OrderByDescending(t => t.EffectiveFrom).FirstOrDefault() : null;

    #region Window

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    private bool _isOpen;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    private bool _isLoadingRates;

    [ObservableProperty]
    private string _title = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDetailsTab), nameof(IsPayTab), nameof(IsTaxTab), nameof(IsFundsTab), nameof(IsUifEtiTab), nameof(IsBeforeArgoTab))]
    private int _selectedTab;

    public bool IsDetailsTab => SelectedTab == 0;

    public bool IsPayTab => SelectedTab == 1;

    public bool IsTaxTab => SelectedTab == 2;

    public bool IsFundsTab => SelectedTab == 3;

    public bool IsUifEtiTab => SelectedTab == 4;

    public bool IsBeforeArgoTab => SelectedTab == 5;

    public bool IsAdding => _editing == null;

    public void OpenAdd()
    {
        _editing = null;
        Title = "Add employee".Translate();
        Open();
    }

    public void OpenEdit(Employee employee)
    {
        _editing = employee;
        Title = "Edit employee: {0}".TranslateFormat(employee.Name);
        Open();
    }

    private void Open()
    {
        int request = ++_openRequests;
        SelectedTab = 0;
        if (_rates.IsLoaded)
        {
            IsLoadingRates = false;
            if (Fill())
                IsOpen = true;
            return;
        }

        // The first read checks any cached copies, which can take a moment, so the window opens at once and fills in after it.
        IsLoadingRates = true;
        IsOpen = true;
        RatesLoaded = FillOnceReadAsync(request);
    }

    private async Task FillOnceReadAsync(int request)
    {
        try
        {
            await _rates.LoadAsync();
        }
        catch (Exception ex)
        {
            App.ErrorLogger?.LogError(ex, Core.Models.Telemetry.ErrorCategory.UI, "Payroll.LoadZaRates");
        }

        if (request != _openRequests)
            return;
        IsLoadingRates = false;
        if (IsOpen)
            Fill();
    }

    private bool Fill()
    {
        try
        {
            Load(_editing);
            _snapshot = FormSnapshot();
            return true;
        }

        // A form that stopped partway may still hold the last employee's figures, so it closes rather than let Save write them here.
        catch (Exception ex)
        {
            App.ErrorLogger?.LogError(ex, Core.Models.Telemetry.ErrorCategory.UI, "Payroll.FillZaEmployee");
            _loading = false;
            IsOpen = false;
            _ = App.ShowErrorDialogAsync("Couldn't open this employee".Translate(),
                "Their saved details couldn't be read, so the window closed without changing anything.".Translate());
            return false;
        }
    }

    public bool HasChanges => FormSnapshot() != _snapshot;

    [RelayCommand]
    private async Task RequestCloseAsync()
    {
        if (!IsLoadingRates && HasChanges)
        {
            bool confirmed = _editing == null ? await ConfirmDiscardNewAsync() : await ConfirmDiscardEditsAsync();
            if (!confirmed)
                return;
        }

        Close();
    }

    [RelayCommand]
    private void Close() => IsOpen = false;

    public void CloseForCompanyChange()
    {
        _openRequests++;
        _editing = null;
        IsOpen = false;
        Allowances.Clear();
        Loans.Clear();
        RetirementFunds.Clear();
        Unions.Clear();
        BeforeArgoRows.Clear();
        TaxCardLines.Clear();
        EtiMonths.Clear();
        _earlierPays = [];
        _snapshot = string.Empty;
    }

    #endregion

    #region Details

    public IReadOnlyList<ZaChoice<ZaIdentityKind>> Identities { get; } =
    [
        new(ZaIdentityKind.SaId, "South African ID".Translate()), new(ZaIdentityKind.Passport, "Passport".Translate()),
        new(ZaIdentityKind.AsylumSeeker, "Asylum seeker permit".Translate()), new(ZaIdentityKind.Refugee, "Refugee ID".Translate()),
    ];

    public IReadOnlyList<ZaCountryChoice> Countries { get; } = ZaCountryCodes.All
        .Select(c => new ZaCountryChoice(c.Alpha3, CultureInfo.InvariantCulture.TextInfo.ToTitleCase(c.Name.ToLowerInvariant())))
        .ToList();

    public IReadOnlyList<ZaChoice<ZaPostalKind>> PostalKinds { get; } =
    [
        new(ZaPostalKind.SameAsResidential, "Same as home address".Translate()), new(ZaPostalKind.PoBox, "PO Box or Private Bag".Translate()),
        new(ZaPostalKind.Street, "Another street address".Translate()),
    ];

    public IReadOnlyList<ZaChoice<ZaBoxKind>> BoxKinds { get; } =
    [
        new(ZaBoxKind.PoBox, "PO Box".Translate()), new(ZaBoxKind.PrivateBag, "Private Bag".Translate()),
    ];

    public IReadOnlyList<ZaChoice<ZaBankAccountType>> BankTypes { get; } =
    [
        new(ZaBankAccountType.Current, "Cheque or current".Translate()), new(ZaBankAccountType.Savings, "Savings".Translate()),
        new(ZaBankAccountType.Transmission, "Transmission".Translate()), new(ZaBankAccountType.NotElectronic, "Not paid into a bank account".Translate()),
    ];

    public IReadOnlyList<ZaChoice<ZaHolderRelationship>> Holders { get; } =
    [
        new(ZaHolderRelationship.Own, "Own account".Translate()), new(ZaHolderRelationship.Joint, "Joint account".Translate()),
        new(ZaHolderRelationship.ThirdParty, "Someone else's account".Translate()),
    ];

    public string TaxNumberHelp { get; } = "10 digits starting with 0, 1, 2 or 3. Needed on the IRP5 for anyone who pays tax.".Translate();

    [ObservableProperty]
    private string _firstNames = string.Empty;

    [ObservableProperty]
    private string _firstNamesError = string.Empty;

    [ObservableProperty]
    private string _surname = string.Empty;

    [ObservableProperty]
    private string _surnameError = string.Empty;

    [ObservableProperty]
    private string _initials = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasIdNumber), nameof(IdBesideIdentity), nameof(IsPassport), nameof(IsSouthAfricanPassport), nameof(IsAsylumSeeker))]
    private int _identityIndex;

    public bool HasIdNumber => IdBesideIdentity || IsSouthAfricanPassport;

    public bool IdBesideIdentity => Identity is ZaIdentityKind.SaId or ZaIdentityKind.Refugee;

    public bool IsPassport => Identity == ZaIdentityKind.Passport;

    /// <summary>A South African on a passport, whose IRP5 still needs their ID number.</summary>
    public bool IsSouthAfricanPassport => IsPassport && ZaCertificates.IsSouthAfricanPassport(PassportCountry?.Code);

    public bool IsAsylumSeeker => Identity == ZaIdentityKind.AsylumSeeker;

    [ObservableProperty]
    private string _idNumber = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    private string _idNumberError = string.Empty;

    [ObservableProperty]
    private string _idNumberHelp = string.Empty;

    [ObservableProperty]
    private string _passportNumber = string.Empty;

    [ObservableProperty]
    private string _passportNumberError = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasIdNumber), nameof(IsSouthAfricanPassport))]
    private ZaCountryChoice? _passportCountry;

    [ObservableProperty]
    private string _passportCountryError = string.Empty;

    [ObservableProperty]
    private string _permitNumber = string.Empty;

    [ObservableProperty]
    private string _permitNumberError = string.Empty;

    [ObservableProperty]
    private DateTimeOffset? _dateOfBirth;

    [ObservableProperty]
    private string _dateOfBirthError = string.Empty;

    [ObservableProperty]
    private string _taxNumber = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    private string _taxNumberError = string.Empty;

    [ObservableProperty]
    private string _jobTitle = string.Empty;

    [ObservableProperty]
    private string _employeeNumber = string.Empty;

    [ObservableProperty]
    private DateTimeOffset? _dateJoined;

    [ObservableProperty]
    private string _dateJoinedError = string.Empty;

    [ObservableProperty]
    private bool _isDirector;

    [ObservableProperty]
    private string _email = string.Empty;

    [ObservableProperty]
    private string _cell = string.Empty;

    [ObservableProperty]
    private string _unit = string.Empty;

    [ObservableProperty]
    private string _complex = string.Empty;

    [ObservableProperty]
    private string _streetNumber = string.Empty;

    [ObservableProperty]
    private string _street = string.Empty;

    [ObservableProperty]
    private string _suburb = string.Empty;

    [ObservableProperty]
    private string _city = string.Empty;

    [ObservableProperty]
    private string _postalCode = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPoBox), nameof(IsPostalStreet))]
    private int _postalKindIndex;

    public bool IsPoBox => PostalKind == ZaPostalKind.PoBox;

    public bool IsPostalStreet => PostalKind == ZaPostalKind.Street;

    [ObservableProperty]
    private int _boxKindIndex;

    [ObservableProperty]
    private string _boxNumber = string.Empty;

    [ObservableProperty]
    private string _postOffice = string.Empty;

    [ObservableProperty]
    private string _postalUnit = string.Empty;

    [ObservableProperty]
    private string _postalComplex = string.Empty;

    [ObservableProperty]
    private string _postalStreetNumber = string.Empty;

    [ObservableProperty]
    private string _postalStreet = string.Empty;

    [ObservableProperty]
    private string _postalSuburb = string.Empty;

    [ObservableProperty]
    private string _postalCity = string.Empty;

    [ObservableProperty]
    private string _postalPostalCode = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPaidIntoBank))]
    private int _bankTypeIndex;

    public bool IsPaidIntoBank => BankType != ZaBankAccountType.NotElectronic;

    [ObservableProperty]
    private string _bankAccount = string.Empty;

    [ObservableProperty]
    private string _branchCode = string.Empty;

    [ObservableProperty]
    private string _branchCodeError = string.Empty;

    [ObservableProperty]
    private string _bankName = string.Empty;

    [ObservableProperty]
    private string _accountHolder = string.Empty;

    [ObservableProperty]
    private int _holderIndex;

    private ZaIdentityKind Identity => Pick(Identities, IdentityIndex, ZaIdentityKind.SaId);

    private ZaPostalKind PostalKind => Pick(PostalKinds, PostalKindIndex, ZaPostalKind.SameAsResidential);

    private ZaBankAccountType BankType => Pick(BankTypes, BankTypeIndex, ZaBankAccountType.Current);

    private string CleanId => ZaPayText.Digits(IdNumber);

    private string CleanTaxNumber => ZaPayText.Digits(TaxNumber);

    private static T Pick<T>(IReadOnlyList<ZaChoice<T>> choices, int index, T fallback) =>
        index >= 0 && index < choices.Count ? choices[index].Value : fallback;

    private static int IndexOf<T>(IReadOnlyList<ZaChoice<T>> choices, T value) =>
        Math.Max(0, choices.ToList().FindIndex(c => EqualityComparer<T>.Default.Equals(c.Value, value)));

    /// <summary>The employee's pronoun, which a valid South African ID number gives in its seventh digit, as the pay engine reads it: her, his, or else their.</summary>
    private bool HasIdPronoun => Identity == ZaIdentityKind.SaId && ZaIdNumbers.IsValidIdNumber(CleanId);

    private bool IsHer => HasIdPronoun && CleanId[6] < '5';

    private bool IsHis => HasIdPronoun && CleanId[6] >= '5';

    private string FirstName => FirstNames.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? string.Empty;

    private static string InitialsOf(string names) =>
        string.Concat(names.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(n => n.FirstOrDefault(char.IsLetter)).Where(c => c != default)
            .Select(char.ToUpperInvariant));

    // Initials follow the first names until someone types their own.
    partial void OnFirstNamesChanged(string? oldValue, string newValue)
    {
        if (!_loading && (Initials.Length == 0 || Initials == InitialsOf(oldValue ?? string.Empty)))
            Initials = InitialsOf(newValue);
    }

    // A valid ID number holds the date of birth, so it fills the date in.
    partial void OnIdNumberChanged(string value)
    {
        if (!_loading && HasIdNumber && ZaIdNumbers.BirthDate(CleanId, Today) is { } born)
            DateOfBirth = new DateTimeOffset(born);
    }

    partial void OnPassportCountryChanged(ZaCountryChoice? value)
    {
        if (value != null)
            PassportCountryError = string.Empty;
    }

    /// <summary>The checks shown as the numbers are typed, which keep Save disabled until they pass.</summary>
    private void CheckLive()
    {
        string id = CleanId;
        DateTime? born = HasIdNumber ? ZaIdNumbers.BirthDate(id, Today) : null;
        bool idTyped = id.Length >= 13 || id.Any(c => !char.IsDigit(c));
        IdNumberError = !HasIdNumber || id.Length == 0 ? string.Empty
            : born == null ? idTyped ? "This ID number doesn't check out. Check the 13 digits.".Translate() : string.Empty
            : DateOfBirth is { } typed && typed.Date != born.Value ? "This ID number says born {0}.".TranslateFormat(ZaPayText.Date(born.Value))
            : string.Empty;
        IdNumberHelp = born is { } date && IdNumberError.Length == 0 ? "Born {0} (from the ID number)".TranslateFormat(ZaPayText.Date(date)) : string.Empty;

        string tax = CleanTaxNumber;
        bool taxTyped = tax.Length >= 10 || tax.Any(c => !char.IsDigit(c));
        TaxNumberError = taxTyped && !ZaIdNumbers.IsValidTaxNumber(tax) ? "This tax number doesn't check out.".Translate() : string.Empty;
    }

    public bool CanSave => IsOpen && !IsLoadingRates && IdNumberError.Length == 0 && TaxNumberError.Length == 0;

    private static string NextEmployeeNumber(CompanyData? data)
    {
        List<string> numbers = data?.Employees.Select(e => e.EmployeeNumber.Trim()).Where(n => n.Length > 0).ToList() ?? [];
        if (numbers.Count == 0 || numbers.Any(n => !n.All(char.IsDigit) || n.Length > 9))
            return string.Empty;
        int width = numbers.Max(n => n.Length);
        return (numbers.Max(int.Parse) + 1).ToString(CultureInfo.InvariantCulture).PadLeft(width, '0');
    }

    #endregion

    #region Loading

    private void Load(Employee? e)
    {
        _loading = true;
        try
        {
            CompanyData? data = Data;
            ZaPayrollRateTable? rates = Rates;
            ZaEmployee za = e?.Za ?? new ZaEmployee();

            string name = e?.Name.Trim() ?? string.Empty;
            int space = name.IndexOf(' ');
            FirstNames = za.FirstNames ?? (space < 0 ? name : name[..space]);
            Surname = za.Surname ?? (space < 0 ? string.Empty : name[(space + 1)..].Trim());
            Initials = za.Initials ?? InitialsOf(FirstNames);
            IdentityIndex = IndexOf(Identities, za.Identity);
            IdNumber = za.IdNumber ?? string.Empty;
            PassportNumber = za.PassportNumber ?? string.Empty;
            PassportCountry = Countries.FirstOrDefault(c => string.Equals(c.Code, za.PassportCountry, StringComparison.OrdinalIgnoreCase));
            PermitNumber = za.PermitNumber ?? string.Empty;
            DateOfBirth = (za.DateOfBirth ?? (HasIdNumber ? ZaIdNumbers.BirthDate(za.IdNumber, Today) : null)) is { } born ? new DateTimeOffset(born) : null;
            TaxNumber = za.IncomeTaxNumber ?? string.Empty;
            JobTitle = za.JobTitle ?? string.Empty;
            EmployeeNumber = e?.EmployeeNumber ?? NextEmployeeNumber(data);
            DateJoined = e?.StartDate is { } joined ? new DateTimeOffset(joined) : null;
            IsDirector = za.Director;
            Email = za.Email ?? string.Empty;
            Cell = za.CellNumber ?? string.Empty;

            ZaAddress home = za.Residential;
            Unit = home.Unit ?? string.Empty;
            Complex = home.Complex ?? string.Empty;
            StreetNumber = home.StreetNumber ?? string.Empty;
            Street = home.Street ?? string.Empty;
            Suburb = home.Suburb ?? string.Empty;
            City = home.City ?? string.Empty;
            PostalCode = home.PostalCode ?? string.Empty;

            PostalKindIndex = IndexOf(PostalKinds, za.PostalKind);
            ZaPostalAddress postal = za.Postal ?? new ZaPostalAddress();
            BoxKindIndex = IndexOf(BoxKinds, postal.BoxKind);
            BoxNumber = postal.BoxNumber ?? string.Empty;
            PostOffice = postal.PostOffice ?? string.Empty;
            PostalUnit = postal.Unit ?? string.Empty;
            PostalComplex = postal.Complex ?? string.Empty;
            PostalStreetNumber = postal.StreetNumber ?? string.Empty;
            PostalStreet = postal.Street ?? string.Empty;
            PostalSuburb = postal.Suburb ?? string.Empty;
            PostalCity = postal.City ?? string.Empty;
            PostalPostalCode = postal.PostalCode ?? string.Empty;

            BankTypeIndex = IndexOf(BankTypes, e == null ? ZaBankAccountType.Current : za.BankAccountType);
            BankAccount = za.BankAccountNumber ?? string.Empty;
            BranchCode = za.BranchCode ?? string.Empty;
            BankName = za.BankName ?? string.Empty;
            AccountHolder = za.AccountHolder ?? string.Empty;
            HolderIndex = IndexOf(Holders, za.HolderRelationship);

            LoadPay(e, za, rates);
            LoadTax(za);
            LoadFunds(za);
            LoadUifEti(e, za);
            LoadBeforeArgo(za);
            ClearErrors();
        }
        finally
        {
            _loading = false;
        }

        CheckLive();
        Refresh();
    }

    private void ClearErrors()
    {
        FirstNamesError = SurnameError = PassportNumberError = PassportCountryError = PermitNumberError = DateOfBirthError = DateJoinedError = BranchCodeError = string.Empty;
        PayError = HoursError = PayFromError = MinimumError = AllowancesError = CarError = LoansError = string.Empty;
        DirectiveError = ExtraTaxError = FundsError = EtiError = BeforeArgoError = LeaveError = string.Empty;
    }

    #endregion

    #region Working out

    private void Changed()
    {
        if (!_loading)
            Refresh();
    }

    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.PropertyName == nameof(CanSave) || _loading || _refreshing || e.PropertyName == null || !Inputs.Contains(e.PropertyName))
            return;
        CheckLive();
        OnPropertyChanged(nameof(CanSave));
        Refresh();
    }

    /// <summary>Works every note and figure out again from the form as it stands.</summary>
    private void Refresh()
    {
        ZaPayrollRateTable? rates = Rates;
        CompanyData? data = Data;
        if (rates == null || data == null || _refreshing)
            return;

        _refreshing = true;
        try
        {
            ZaPayrollSetup setup = Setup;
            Employee draft = Draft();
            RefreshPay(data, draft, rates);
            ZaPayResult? pay = RefreshTaxCard(data, draft, setup);
            RefreshFunds(draft, pay, rates);
            RefreshUifEti(data, draft, setup, rates);
            RefreshBeforeArgo(data, draft);
        }
        catch (Exception ex)
        {
            App.ErrorLogger?.LogError(ex, Core.Models.Telemetry.ErrorCategory.UI, "Payroll.ZaEmployeeFigures");
        }
        finally
        {
            _refreshing = false;
        }
    }

    #endregion

    #region Saving

    /// <summary>The employee as the form describes them, on the same id, for the working-out between saves.</summary>
    private Employee Draft()
    {
        ZaEmployee za = BuildZa(_editing?.Za is { } saved ? CloneZa(saved) : new ZaEmployee());
        var draft = new Employee
        {
            Id = _editing?.Id ?? "za-draft",
            Name = FullName,
            EmployeeNumber = EmployeeNumber.Trim(),
            Province = string.Empty,
            StartDate = DateJoined?.Date,
            Za = za,
        };
        ApplyPayTo(draft);
        return draft;
    }

    private string FullName => $"{FirstNames.Trim()} {Surname.Trim()}".Trim();

    /// <summary>Writes the form onto the South African details, keeping what the window doesn't show, such as the work number and how they left.</summary>
    private ZaEmployee BuildZa(ZaEmployee za)
    {
        za.FirstNames = FirstNames.Trim();
        za.Surname = Surname.Trim();
        za.Initials = Initials.Trim().ToUpperInvariant();
        za.Identity = Identity;
        za.IdNumber = HasIdNumber && CleanId.Length > 0 ? CleanId : null;
        za.PassportNumber = IsPassport && PassportNumber.Trim().Length > 0 ? PassportNumber.Trim().ToUpperInvariant() : null;
        za.PassportCountry = IsPassport ? PassportCountry?.Code : null;
        za.PermitNumber = IsAsylumSeeker && PermitNumber.Trim().Length > 0 ? PermitNumber.Trim() : null;
        za.DateOfBirth = DateOfBirth?.Date;
        za.IncomeTaxNumber = CleanTaxNumber.Length > 0 ? CleanTaxNumber : null;
        za.Director = IsDirector;
        za.JobTitle = Text(JobTitle);
        za.Email = Text(Email);
        za.CellNumber = Text(ZaPayText.Digits(Cell));
        za.Residential = new ZaAddress
        {
            Unit = Text(Unit), Complex = Text(Complex), StreetNumber = Text(StreetNumber), Street = Text(Street), Suburb = Text(Suburb),
            City = Text(City), PostalCode = Text(PostalCode), Country = za.Residential.Country,
        };
        za.PostalKind = PostalKind;
        za.Postal = PostalKind switch
        {
            ZaPostalKind.PoBox => new ZaPostalAddress
            {
                BoxKind = Pick(BoxKinds, BoxKindIndex, ZaBoxKind.PoBox), BoxNumber = Text(BoxNumber), PostOffice = Text(PostOffice),
                PostalCode = Text(PostalPostalCode), Country = za.Postal?.Country ?? "ZA",
            },
            ZaPostalKind.Street => new ZaPostalAddress
            {
                Unit = Text(PostalUnit), Complex = Text(PostalComplex), StreetNumber = Text(PostalStreetNumber), Street = Text(PostalStreet),
                Suburb = Text(PostalSuburb), City = Text(PostalCity), PostalCode = Text(PostalPostalCode), Country = za.Postal?.Country ?? "ZA",
            },
            _ => null,
        };
        za.BankAccountType = BankType;
        bool bank = IsPaidIntoBank;
        za.BankAccountNumber = bank ? Text(ZaPayText.Digits(BankAccount)) : null;
        za.BranchCode = bank ? Text(ZaPayText.Digits(BranchCode)) : null;
        za.BankName = bank ? Text(BankName) : null;
        za.AccountHolder = bank ? Text(AccountHolder) : null;
        za.HolderRelationship = Pick(Holders, HolderIndex, ZaHolderRelationship.Own);

        BuildPay(za);
        BuildTax(za);
        BuildFunds(za);
        BuildUifEti(za);
        BuildBeforeArgo(za);
        return za;
    }

    private static string? Text(string value) => value.Trim().Length > 0 ? value.Trim() : null;

    private bool Validate()
    {
        ClearErrors();
        CheckLive();
        FirstNamesError = FirstNames.Trim().Length == 0 ? "Enter their first names.".Translate() : string.Empty;
        SurnameError = Surname.Trim().Length == 0 ? "Enter their surname.".Translate() : string.Empty;
        DateJoinedError = DateJoined == null ? "Enter the date they joined.".Translate() : string.Empty;
        if (HasIdNumber && CleanId.Length == 0)
            IdNumberError = "Enter their ID number.".Translate();
        else if (HasIdNumber && !ZaIdNumbers.IsValidIdNumber(CleanId))
            IdNumberError = "This ID number doesn't check out. Check the 13 digits.".Translate();
        PassportNumberError = IsPassport && PassportNumber.Trim().Length == 0 ? "Enter their passport number.".Translate() : string.Empty;
        PassportCountryError = IsPassport && PassportCountry == null ? "Choose the country that issued the passport.".Translate() : string.Empty;
        PermitNumberError = IsAsylumSeeker && PermitNumber.Trim().Length == 0 ? "Enter their asylum seeker permit number.".Translate() : string.Empty;
        DateOfBirthError = !HasIdNumber && DateOfBirth == null ? "Enter their date of birth.".Translate() : string.Empty;
        if (TaxNumberError.Length == 0 && CleanTaxNumber.Length > 0 && !ZaIdNumbers.IsValidTaxNumber(CleanTaxNumber))
            TaxNumberError = "This tax number doesn't check out.".Translate();
        else if (CleanTaxNumber.Length == 0 && Rates is { } rates && AnnualPay() is var annual && annual > TaxThreshold(rates))
            TaxNumberError = "Enter their income tax number. It's needed for anyone paid over {0} a year.".TranslateFormat(ZaPayText.WholeRand(TaxThreshold(rates)));
        string branch = ZaPayText.Digits(BranchCode);
        BranchCodeError = IsPaidIntoBank && branch.Length > 0 && (branch.Length != 6 || !branch.All(char.IsDigit))
            ? "A branch code is 6 digits.".Translate()
            : string.Empty;

        bool details = FirstNamesError.Length + SurnameError.Length + DateJoinedError.Length + IdNumberError.Length + PassportNumberError.Length
            + PassportCountryError.Length + PermitNumberError.Length + DateOfBirthError.Length + TaxNumberError.Length + BranchCodeError.Length == 0;
        bool pay = ValidatePay();
        bool tax = ValidateTax();
        bool funds = ValidateFunds();
        bool eti = ValidateUifEti();
        bool before = ValidateBeforeArgo();
        OnPropertyChanged(nameof(CanSave));

        if (!details)
            SelectedTab = 0;
        else if (!pay)
            SelectedTab = 1;
        else if (!tax)
            SelectedTab = 2;
        else if (!funds)
            SelectedTab = 3;
        else if (!eti)
            SelectedTab = 4;
        else if (!before)
            SelectedTab = 5;
        else
            return true;
        return false;
    }

    // The threshold below which no tax is due rises at 65 and 75, so the income tax number is asked for only above the employee's own.
    private decimal TaxThreshold(ZaPayrollRateTable rates)
    {
        int age = ZaTaxYear.AgeAtYearEnd(DateOfBirth?.Date, ZaTaxYear.For(Today));
        ZaThresholds t = rates.IncomeTax.Thresholds;
        return age >= 75 ? t.From75 : age >= 65 ? t.From65 : t.Under65;
    }

    [RelayCommand(CanExecute = nameof(CanSave))]
    private void Save()
    {
        if (!CanSave || !Validate())
            return;

        CompanyData? data = Data;
        if (data == null)
            return;

        if (_editing == null)
            Add(data);
        else
            Update(_editing);

        App.CompanyManager?.MarkAsChanged();
        IsOpen = false;
        Saved?.Invoke(this, EventArgs.Empty);
    }

    private void Add(CompanyData data)
    {
        var employee = new Employee { Id = new IdGenerator(data).NextEmployeeId(), CreatedAt = DateTime.UtcNow };
        ApplyFormTo(employee);
        data.Employees.Add(employee);

        App.UndoRedoManager.RecordAction(new DelegateAction(
            $"Add employee '{employee.Name}'",
            () =>
            {
                data.Employees.RemoveRecord(employee);
                App.CompanyManager?.MarkAsChanged();
                Saved?.Invoke(this, EventArgs.Empty);
            },
            () =>
            {
                data.Employees.RestoreRecord(employee);
                App.CompanyManager?.MarkAsChanged();
                Saved?.Invoke(this, EventArgs.Empty);
            }));
    }

    // Edits in place so the pay run lines and lists holding the same object stay valid.
    private void Update(Employee employee)
    {
        Employee before = Snapshot(employee);
        ApplyFormTo(employee);
        Employee after = Snapshot(employee);

        HistoryFields.ZaEmployee.Note(before, after);
        App.UndoRedoManager.RecordAction(new DelegateAction(
            $"Edit employee '{employee.Name}'",
            () =>
            {
                Restore(employee, before);
                App.CompanyManager?.MarkAsChanged();
                Saved?.Invoke(this, EventArgs.Empty);
            },
            () =>
            {
                Restore(employee, after);
                App.CompanyManager?.MarkAsChanged();
                Saved?.Invoke(this, EventArgs.Empty);
            }));
    }

    private void ApplyFormTo(Employee employee)
    {
        employee.Za = BuildZa(employee.Za is { } saved ? CloneZa(saved) : new ZaEmployee());
        employee.Name = FullName;
        employee.EmployeeNumber = EmployeeNumber.Trim();
        employee.Province = string.Empty;
        employee.StartDate = DateJoined?.Date;
        ApplyPayTo(employee);
        employee.Address = new Address
        {
            Street = string.Join(' ', new[] { StreetNumber.Trim(), Street.Trim() }.Where(s => s.Length > 0)),
            City = City.Trim(),
            ZipCode = PostalCode.Trim(),
            Country = "South Africa",
        };
        employee.UpdatedAt = DateTime.UtcNow;
    }

    private static ZaEmployee CloneZa(ZaEmployee za) => JsonSerializer.Deserialize<ZaEmployee>(JsonSerializer.Serialize(za))!;

    private static Employee Snapshot(Employee e) => new()
    {
        Name = e.Name,
        EmployeeNumber = e.EmployeeNumber,
        Province = e.Province,
        PayType = e.PayType,
        PayRate = e.PayRate,
        PayFrequency = e.PayFrequency,
        StandardHoursPerWeek = e.StandardHoursPerWeek,
        StartDate = e.StartDate,
        Address = Clone(e.Address),
        Za = e.Za == null ? null : CloneZa(e.Za),
        UpdatedAt = e.UpdatedAt,
    };

    private static void Restore(Employee target, Employee from)
    {
        target.Name = from.Name;
        target.EmployeeNumber = from.EmployeeNumber;
        target.Province = from.Province;
        target.PayType = from.PayType;
        target.PayRate = from.PayRate;
        target.PayFrequency = from.PayFrequency;
        target.StandardHoursPerWeek = from.StandardHoursPerWeek;
        target.StartDate = from.StartDate;
        target.Address = Clone(from.Address);
        target.Za = from.Za == null ? null : CloneZa(from.Za);
        target.UpdatedAt = from.UpdatedAt;
    }

    private static Address Clone(Address a) => new()
    {
        Street = a.Street,
        City = a.City,
        State = a.State,
        ZipCode = a.ZipCode,
        Country = a.Country,
    };

    private string FormSnapshot() => string.Join('\u001f', new object?[]
    {
        FirstNames, Surname, Initials, IdentityIndex, IdNumber, PassportNumber, PassportCountry?.Code, PermitNumber, DateOfBirth, TaxNumber, JobTitle,
        EmployeeNumber, DateJoined, IsDirector, Email, Cell, Unit, Complex, StreetNumber, Street, Suburb, City, PostalCode, PostalKindIndex,
        BoxKindIndex, BoxNumber, PostOffice, PostalUnit, PostalComplex, PostalStreetNumber, PostalStreet, PostalSuburb, PostalCity, PostalPostalCode,
        BankTypeIndex, BankAccount, BranchCode, BankName, AccountHolder, HolderIndex, PaySnapshot(), TaxSnapshot(), FundsSnapshot(), UifEtiSnapshot(),
        BeforeArgoSnapshot(),
    });

    #endregion
}
