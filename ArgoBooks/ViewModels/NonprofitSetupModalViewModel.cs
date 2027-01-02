using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Nonprofit;
using ArgoBooks.Core.Services.Nonprofit;
using ArgoBooks.Core.Services;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>Nonprofit setup: the registration receipts print, who signs them and how they are numbered, and how each expense category splits by function.</summary>
public partial class NonprofitSetupModalViewModel(NonprofitChanges changes) : ViewModelBase
{
    public const int OrganizationTab = 0;
    public const int ReceiptsTab = 1;
    public const int FunctionsTab = 2;

    private string _snapshot = string.Empty;

    private static CompanyData? Data => App.CompanyManager?.CompanyData;

    // The signature picked or removed in this window, kept until Save.
    private byte[]? _signatureBytes;
    private bool _signatureChanged;

    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOrganizationTab), nameof(IsReceiptsTab), nameof(IsFunctionsTab))]
    private int _selectedTab;

    public bool IsOrganizationTab => SelectedTab == OrganizationTab;

    public bool IsReceiptsTab => SelectedTab == ReceiptsTab;

    public bool IsFunctionsTab => SelectedTab == FunctionsTab;

    private NonprofitRules _rules = NonprofitCountries.General;
    private EmailText _defaultEmail = new(string.Empty, string.Empty);

    /// <summary>The registration details the country's rules ask for, such as a charity number.</summary>
    [ObservableProperty]
    private List<RegistrationFieldRow> _registrationFields = [];

    [ObservableProperty]
    private bool _showsLocation;

    [ObservableProperty]
    private bool _showsEventCosts;

    [ObservableProperty]
    private List<ReceiptLanguageChoice> _languages = [];

    [ObservableProperty]
    private bool _hasLanguages;

    [ObservableProperty]
    private ReceiptLanguageChoice? _language;

    // The email's default follows the receipt's language, so a subject or message still at the old default moves with it.
    partial void OnLanguageChanged(ReceiptLanguageChoice? value)
    {
        if (value == null || Data is not { } data)
            return;
        var next = _rules.DefaultEmail(value.Code, OrganizationName(data), DonationReceiptsPageViewModel.DefaultYear(NonprofitPack.Today),
            LanguageServiceTranslationProvider.Instance);
        if (EmailSubject == _defaultEmail.Subject)
            EmailSubject = next.Subject;
        if (EmailMessage == _defaultEmail.Message)
            EmailMessage = next.Message;
        _defaultEmail = next;
    }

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
    [NotifyPropertyChangedFor(nameof(HasNoSignature))]
    private bool _hasSignature;

    public bool HasNoSignature => !HasSignature;

    [ObservableProperty]
    private string _signatureError = string.Empty;

    [ObservableProperty]
    private string _receiptPrefix = string.Empty;

    [ObservableProperty]
    private string _nextNumberText = string.Empty;

    [ObservableProperty]
    private string _nextNumberError = string.Empty;

    [ObservableProperty]
    private string _minimumText = string.Empty;

    [ObservableProperty]
    private string _minimumError = string.Empty;

    /// <summary>Whether the country lets a charity skip receipts under an amount; US acknowledgments follow the gift size instead.</summary>
    [ObservableProperty]
    private bool _showsMinimum;

    [ObservableProperty]
    private string _functionsError = string.Empty;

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
        var t = LanguageServiceTranslationProvider.Instance;
        _rules = NonprofitCountries.For(data);
        RegistrationFields = _rules.RegistrationFields(t).Select(f => new RegistrationFieldRow(f, setup.Field(f.Key))).ToList();
        ShowsLocation = _rules.Sections.LocationIssued;
        ShowsEventCosts = _rules.Sections.EventCosts;
        ShowsMinimum = _rules.Sections.MinimumGift || _rules.Sections.MinimumByTaxYear;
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
        _signatureBytes = NonprofitSignature.Load(data);
        _signatureChanged = false;
        ShowSignature();
        SignatureError = NextNumberError = MinimumError = FunctionsError = string.Empty;
        ReceiptPrefix = setup.ReceiptPrefix ?? string.Empty;
        NextNumberText = NonprofitIssuing.NextFree(setup, data.Nonprofit ?? new NonprofitBooks()).ToString(CultureInfo.CurrentCulture);
        MinimumText = setup.MinimumToReceipt?.ToString("0.00", CultureInfo.CurrentCulture) ?? string.Empty;
        Languages = [.. _rules.ReceiptLanguages(t)];
        HasLanguages = Languages.Count > 0;
        var language = _rules.ReceiptLanguageOf(company);
        _defaultEmail = _rules.DefaultEmail(language, OrganizationName(data), DonationReceiptsPageViewModel.DefaultYear(NonprofitPack.Today), t);
        EmailSubject = setup.EmailSubject ?? _defaultEmail.Subject;
        EmailMessage = setup.EmailMessage ?? _defaultEmail.Message;
        // Set after the email fields are filled, since a change of language rewrites an email still at its default.
        Language = Languages.FirstOrDefault(l => l.Code == language);

        FunctionsHelp = _rules.FunctionsHelp(t);
        var used = data.Expenses.Select(e => data.GetProduct(e.LineItems.FirstOrDefault()?.ProductId ?? string.Empty)?.CategoryId)
            .Concat(setup.Functions.Select(f => f.CategoryId)).ToHashSet();
        Functions = data.Categories.Where(c => c.Type == CategoryType.Expense && used.Contains(c.Id))
            .Select(c => new FunctionSplitRow(c.Id, c.Name, setup.Functions.FirstOrDefault(f => f.CategoryId == c.Id) ?? new ExpenseFunctionSplit { CategoryId = c.Id }, ShowsEventCosts))
            .ToList();
        _snapshot = Snapshot();
    }

    private static string OrganizationName(CompanyData data) => ReceiptIssuer.From(data.Settings, null).Name;

    private string Snapshot() => string.Join("|", string.Join(";", RegistrationFields.Select(f => f.Value)), NameOnFile, AddressOnFile, ReceiptLocality,
        SignatoryName, SignatoryTitle, ReceiptPrefix, NextNumberText, MinimumText, Language?.Code, EmailSubject, EmailMessage, _signatureChanged,
        string.Join(";", Functions.Select(f => $"{f.Program}/{f.Management}/{f.Fundraising}/{f.IsEventDirectCost}")));

    [RelayCommand]
    private async Task RequestCloseAsync()
    {
        if (Snapshot() != _snapshot && !await ConfirmDiscardEditsAsync())
            return;
        IsOpen = false;
    }

    private void ShowSignature()
    {
        Signature = null;
        if (_signatureBytes != null)
        {
            try
            {
                Signature = new Bitmap(new MemoryStream(_signatureBytes));
            }
            catch (Exception ex)
            {
                App.ErrorLogger?.LogWarning($"Nonprofit signature could not be shown: {ex.Message}");
            }
        }
        HasSignature = Signature != null;
    }

    /// <summary>Picks a picture of the signature, scaled down and kept as a PNG once the setup is saved.</summary>
    [RelayCommand]
    private async Task ChangeSignatureAsync()
    {
        var storage = App.DesktopMainWindow?.StorageProvider;
        if (storage == null)
            return;
        var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Choose a picture of the signature".Translate(),
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType("Images".Translate()) { Patterns = ["*.png", "*.jpg", "*.jpeg", "*.webp", "*.bmp", "*.gif"] }]
        });
        if (files.Count == 0 || files[0].TryGetLocalPath() is not { } source)
            return;

        var scaled = Path.Combine(Path.GetTempPath(), $"argo-signature-{Guid.NewGuid():N}.png");
        try
        {
            if (!await Task.Run(() => ReceiptImageHelper.ResizeAndSaveAsPng(source, scaled, NonprofitSignature.MaxDimension)))
            {
                SignatureError = "That picture could not be read. Choose a PNG or JPEG file.".Translate();
                return;
            }
            _signatureBytes = await File.ReadAllBytesAsync(scaled);
            _signatureChanged = true;
            SignatureError = string.Empty;
            ShowSignature();
        }
        catch (Exception ex)
        {
            App.ErrorLogger?.LogWarning($"Nonprofit signature could not be read: {ex.Message}");
            SignatureError = "That picture could not be read. Choose a PNG or JPEG file.".Translate();
        }
        finally
        {
            try
            {
                File.Delete(scaled);
            }
            catch (IOException)
            {
            }
        }
    }

    [RelayCommand]
    private void RemoveSignature()
    {
        _signatureBytes = null;
        _signatureChanged = true;
        SignatureError = string.Empty;
        ShowSignature();
    }

    /// <summary>Checks the numbers and splits, and opens the tab of the first one that is wrong.</summary>
    private bool Check(CompanyData data)
    {
        var books = data.Nonprofit ?? new NonprofitBooks();
        NextNumberError = string.Empty;
        if (!int.TryParse(NextNumberText, NumberStyles.Integer, CultureInfo.CurrentCulture, out var next) || next < 1)
            NextNumberError = "Enter a whole number of 1 or more.".Translate();
        else
        {
            var trial = new NonprofitSetup { ReceiptPrefix = string.IsNullOrWhiteSpace(ReceiptPrefix) ? null : ReceiptPrefix.Trim(), NextReceiptNumber = next };
            var free = NonprofitIssuing.NextFree(trial, books);
            if (free != next)
                NextNumberError = "Receipt {0} has been issued. The next unused number is {1}.".TranslateFormat(
                    NonprofitDocuments.NumberFor(trial, next), free.ToString(CultureInfo.CurrentCulture));
        }
        MinimumError = !ShowsMinimum || string.IsNullOrWhiteSpace(MinimumText)
                       || decimal.TryParse(MinimumText, NumberStyles.Number, CultureInfo.CurrentCulture, out var minimum) && minimum >= 0
            ? string.Empty
            : "Enter an amount, or leave it empty to receipt every gift.".Translate();
        var off = Functions.Where(f => f.TotalError.Length > 0).Select(f => f.Name).ToList();
        FunctionsError = off.Count == 0 ? string.Empty : "Each split has to add up to 100%, with no share below 0%. Check {0}.".TranslateFormat(string.Join(", ", off));

        if (RegistrationFields.Any(f => f.HasError))
            SelectedTab = OrganizationTab;
        else if (NextNumberError.Length > 0 || MinimumError.Length > 0)
            SelectedTab = ReceiptsTab;
        else if (FunctionsError.Length > 0)
            SelectedTab = FunctionsTab;
        else
            return true;
        return false;
    }

    [RelayCommand]
    private void Save()
    {
        if (Data is not { } data || !Check(data))
            return;
        var company = data.Settings.Company;
        static string? Text(string value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        var signatureBytes = _signatureBytes;
        var signatureChanged = _signatureChanged;
        (byte[]?, byte[]?)? signature = signatureChanged ? (NonprofitSignature.Load(data), signatureBytes) : null;
        var shown = Functions.Select(f => f.CategoryId).ToHashSet();
        // A split for a category the window doesn't list, such as one deleted since, is kept as it was.
        var kept = (company.Nonprofit?.Functions ?? []).Where(f => !shown.Contains(f.CategoryId)).ToList();
        var splits = Functions.Select(f => f.ToSplit()).Concat(kept).ToList();

        changes.Record("Edit nonprofit setup", NonprofitPart.Setup, () =>
        {
            var setup = company.Nonprofit ??= new NonprofitSetup();
            foreach (var field in RegistrationFields)
                setup.SetField(field.Key, Text(field.Value));
            // A language left at the country's default is saved as none, so it follows the province if the address changes.
            setup.ReceiptLanguage = Language == null || Language.Code == _rules.DefaultReceiptLanguage(company) ? null : Language.Code;
            setup.NameOnFile = Text(NameOnFile);
            setup.AddressOnFile = Text(AddressOnFile);
            setup.ReceiptLocality = Text(ReceiptLocality);
            setup.SignatoryName = Text(SignatoryName);
            setup.SignatoryTitle = Text(SignatoryTitle);
            setup.ReceiptPrefix = Text(ReceiptPrefix);
            setup.NextReceiptNumber = int.Parse(NextNumberText, NumberStyles.Integer, CultureInfo.CurrentCulture);
            if (ShowsMinimum)
                setup.MinimumToReceipt = decimal.TryParse(MinimumText, NumberStyles.Number, CultureInfo.CurrentCulture, out var minimum) && minimum > 0 ? minimum : null;
            setup.EmailSubject = EmailSubject == _defaultEmail.Subject ? null : Text(EmailSubject);
            setup.EmailMessage = EmailMessage == _defaultEmail.Message ? null : Text(EmailMessage);
            setup.Functions = splits;
            if (signatureChanged)
            {
                setup.SignatureFileName = signatureBytes == null ? null : NonprofitSignature.FileName;
                App.CompanyManager?.RestoreCompanyFile(NonprofitSignature.FileName, signatureBytes);
            }
        }, signature);
        IsOpen = false;
    }
}

/// <summary>One registration detail in setup, checked against the country's format as it is typed.</summary>
public partial class RegistrationFieldRow : ObservableObject
{
    private readonly RegistrationField _field;

    public RegistrationFieldRow(RegistrationField field, string? value)
    {
        _field = field;
        _value = value ?? string.Empty;
    }

    public string Key => _field.Key;

    public string Label => _field.Label;

    public string Help => _field.Help;

    public int MaxLength => _field.MaxLength;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Error), nameof(HasError))]
    private string _value;

    public string Error => string.IsNullOrWhiteSpace(Value) || _field.IsValid == null || _field.IsValid(Value.Trim()) ? string.Empty : _field.FormatError ?? string.Empty;

    public bool HasError => Error.Length > 0;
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

    public string CategoryId => _categoryId;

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

    public string TotalError => IsEventDirectCost ? string.Empty
        : Number(Program) < 0 || Number(Management) < 0 || Number(Fundraising) < 0 ? "No share can be below 0%".Translate()
        : Number(Program) + Number(Management) + Number(Fundraising) == 100 ? string.Empty
        : "Adds up to {0}%".TranslateFormat((Number(Program) + Number(Management) + Number(Fundraising)).ToString("0", CultureInfo.CurrentCulture));

    public ExpenseFunctionSplit ToSplit() => new()
    {
        CategoryId = _categoryId,
        ProgramPercent = Number(Program),
        ManagementPercent = Number(Management),
        FundraisingPercent = Number(Fundraising),
        IsEventDirectCost = IsEventDirectCost
    };
}
