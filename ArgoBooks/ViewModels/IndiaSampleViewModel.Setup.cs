using System.Collections.ObjectModel;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Services;
using ArgoBooks.Localization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>An HSN code for goods or a SAC code for services, with the short description the official list gives it.</summary>
public sealed record IndiaHsnCode(string Code, string Description)
{
    public override string ToString() => Code;
}

/// <summary>One kind of document in the Document numbers window: its pattern and the number it gives next.</summary>
public sealed class IndiaDocumentSeries
{
    public required string Document { get; init; }

    public required string Pattern { get; init; }

    public required int Next { get; init; }

    public string NextNumber => IndiaSampleViewModel.NumberFrom(Pattern, Next);

    /// <summary>Why the pattern can't be saved, or null when it can.</summary>
    public string? Error => NextNumber.Length > IndiaSampleViewModel.MaxDocumentNumberLength
        ? "{0} would be {1} characters. GST allows 16.".TranslateFormat(NextNumber, NextNumber.Length)
        : null;

    public bool HasError => Error != null;
}

public partial class IndiaSampleViewModel
{
    #region Setup: S1 to S6 and S13

    partial void FillSetup()
    {
        FillDocumentSeries();
        ProductHsn = HsnCodes[0];
    }

    /// <summary>Who a PAN belongs to, from its fourth character: P is a person, C a company, F a firm or LLP.</summary>
    public static string PanHolderOf(string pan) => (pan.Length > 3 ? pan[3] : ' ') switch
    {
        'P' => "Individual".Translate(),
        'C' => "Company".Translate(),
        'F' => "Firm or LLP".Translate(),
        'H' => "HUF".Translate(),
        'T' => "Trust".Translate(),
        'A' => "Association of persons".Translate(),
        'B' => "Body of individuals".Translate(),
        'L' => "Local authority".Translate(),
        'G' => "Government".Translate(),
        _ => ""
    };

    /// <summary>The line under a valid GSTIN: its state, and the PAN inside it when that is the company's own.</summary>
    private static string GstinCheck(string gstin, bool showPan) =>
        showPan
            ? "{0} · PAN {1} · check digit OK".TranslateFormat(GstStates.ForGstin(gstin)!.Label, gstin[2..12])
            : "{0} · check digit OK".TranslateFormat(GstStates.ForGstin(gstin)!.Label);

    /// <summary>The help under the HSN code, which follows last year's turnover.</summary>
    public static string HsnDigitsHelp => TurnoverLastYear > 5_00_00_000m
        ? "Your turnover last year was over ₹5 crore, so 6 digits are needed.".Translate()
        : "Your turnover last year was under ₹5 crore, so 4 digits are enough.".Translate();

    #endregion

    #region S1 Edit Company: India section

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CompanyPanHolder))]
    private string _companyPan = Pan;

    public string CompanyPanHolder => PanHolderOf(CompanyPan);

    [ObservableProperty]
    private string _companyTan = Tan;

    [ObservableProperty]
    private bool _sellsGoods = true;

    [ObservableProperty]
    private bool _isProfession;

    [ObservableProperty]
    private string _turnoverLastYearText = MoneyFormat.Number(TurnoverLastYear, "INR", 0);

    [ObservableProperty]
    private string _companyUpiId = UpiId;

    /// <summary>The TCS tab and the product's TCS fields are there only for a company that sells goods TCS applies to.</summary>
    [ObservableProperty]
    private bool _sellsTcsGoods;

    /// <summary>Over ₹5 crore, invoices to businesses must be registered on the e-invoice portal, which Argo Books doesn't do.</summary>
    public bool IsOverEInvoiceLine => TurnoverLastYear > 5_00_00_000m;

    /// <summary>The help under Edit Company's financial year, which India fixes at April.</summary>
    public static string FinancialYearFixedHelp => "India's financial year runs from April to March.".Translate();

    #endregion

    #region S2 GST registration window

    [ObservableProperty]
    private bool _isGstRegistrationOpen;

    [RelayCommand]
    private void CloseGstRegistration() => IsGstRegistrationOpen = false;

    [ObservableProperty]
    private string _registrationGstin = Gstin;

    public string RegistrationGstinCheck => GstinCheck(RegistrationGstin, showPan: true);

    [ObservableProperty]
    private string _legalName = Owner;

    [ObservableProperty]
    private string _tradeName = CompanyName;

    [ObservableProperty]
    private DateTimeOffset? _registeredFrom = new DateTimeOffset(2019, 7, 1, 0, 0, 0, TimeSpan.Zero);

    [ObservableProperty]
    private bool _isRegularScheme = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowFilingFrequency), nameof(ShowMonthlyPayment))]
    private bool _isCompositionScheme;

    [ObservableProperty]
    private bool _filesMonthly = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowMonthlyPayment))]
    private bool _filesQuarterly;

    public bool ShowFilingFrequency => !IsCompositionScheme;

    public bool ShowMonthlyPayment => FilesQuarterly && !IsCompositionScheme;

    [ObservableProperty]
    private bool _paysFixedSum = true;

    [ObservableProperty]
    private bool _paysSelfAssessed;

    public IReadOnlyList<string> CompositionRates { get; } =
        ["1% · Traders and manufacturers".Translate(), "5% · Restaurants".Translate(), "6% · Services".Translate()];

    [ObservableProperty]
    private string? _compositionRate;

    [ObservableProperty]
    private string _lutArn = "";

    public static string RegistrationTurnoverNote => TurnoverLastYear > 5_00_00_000m
        ? "Your turnover is over ₹5 crore, so invoices to businesses need e-invoices, and HSN codes need 6 digits.".Translate()
        : "Your turnover is under ₹5 crore, so you don't need e-invoices, and 4-digit HSN codes are enough.".Translate();

    /// <summary>The window as a quarterly filer sees it, with the monthly payment choice showing.</summary>
    public void ShowQuarterlyFiling()
    {
        FilesMonthly = false;
        FilesQuarterly = true;
    }

    /// <summary>The window as a composition dealer sees it, with the rate and the warning showing.</summary>
    public void ShowCompositionScheme()
    {
        IsRegularScheme = false;
        IsCompositionScheme = true;
        CompositionRate = CompositionRates[0];
    }

    #endregion

    #region S3 Product window: GST fields

    public IReadOnlyList<string> GstRates { get; } = ["0%", "0.25%", "3%", "5%", "18%", "40%", "Exempt".Translate()];

    [ObservableProperty]
    private string _productGstRate = "18%";

    public IReadOnlyList<IndiaHsnCode> HsnCodes { get; } =
    [
        new("9401", "Seats, whether or not convertible into beds".Translate()),
        new("9403", "Other furniture and parts thereof".Translate()),
        new("9405", "Luminaires and lighting fittings".Translate()),
        new("6303", "Curtains, drapes and interior blinds".Translate()),
        new("9987", "Maintenance, repair and installation services".Translate()),
    ];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ProductHsnDescription))]
    private IndiaHsnCode? _productHsn;

    public string ProductHsnDescription => ProductHsn?.Description ?? "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ProductHsnLabel), nameof(ShowGstUnit))]
    private bool _isServiceItem;

    public string ProductHsnLabel => IsServiceItem ? "SAC code".Translate() : "HSN code".Translate();

    public bool ShowGstUnit => !IsServiceItem;

    public IReadOnlyList<string> GstUnits { get; } =
    [
        "NOS · Numbers".Translate(), "PCS · Pieces".Translate(), "SET · Sets".Translate(), "PRS · Pairs".Translate(),
        "KGS · Kilograms".Translate(), "MTR · Metres".Translate(), "SQF · Square feet".Translate(), "OTH · Others".Translate(),
    ];

    [ObservableProperty]
    private string? _productGstUnit;

    public IReadOnlyList<string> CessKinds { get; } =
        ["None".Translate(), "Tobacco and tobacco products".Translate(), "Aerated drinks".Translate(), "Coal".Translate()];

    [ObservableProperty]
    private string? _productCess;

    public IReadOnlyList<string> TcsKinds { get; } =
        ["None".Translate(), "Scrap".Translate(), "Forest produce".Translate(), "Minerals".Translate(), "Motor vehicle over ₹10 lakh".Translate()];

    [ObservableProperty]
    private string? _productTcs;

    /// <summary>The product window for one of the shop's products, as section 3 lists it.</summary>
    public void ShowSampleProduct(IndiaSampleProduct product)
    {
        IsServiceItem = product.IsService;
        ProductGstRate = $"{product.GstRate:0.##}%";
        ProductHsn = HsnCodes.First(h => h.Code == product.Hsn);
        ProductGstUnit = product.GstUnit == null ? null : GstUnits.First(u => u.StartsWith(product.GstUnit, StringComparison.Ordinal));
        ProductCess = CessKinds[0];
        ProductTcs = TcsKinds[0];
    }

    #endregion

    #region S4 Customer window: GST fields

    public IReadOnlyList<string> CustomerGstStatuses { get; } =
    [
        "Registered business".Translate(), "Consumer or unregistered business".Translate(), "Composition dealer".Translate(),
        "SEZ unit".Translate(), "Overseas".Translate(),
    ];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowCustomerGstin))]
    private string? _customerGstStatus;

    public bool ShowCustomerGstin => CustomerGstStatus != null && CustomerGstStatus != CustomerGstStatuses[1] && CustomerGstStatus != CustomerGstStatuses[4];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CustomerGstinCheck))]
    private string _customerGstin = "";

    public string CustomerGstinCheck => GstStates.ForGstin(CustomerGstin) == null ? "" : GstinCheck(CustomerGstin, showPan: false);

    /// <summary>The customer window's GST rows for one of the shop's customers.</summary>
    public void ShowSampleCustomer(IndiaSampleCustomer customer)
    {
        CustomerGstStatus = customer.Gstin == null ? CustomerGstStatuses[1] : CustomerGstStatuses[0];
        CustomerGstin = customer.Gstin ?? "";
    }

    #endregion

    #region S5 Supplier window: GST and TDS fields

    public IReadOnlyList<string> SupplierGstStatuses { get; } =
        ["Registered business".Translate(), "Unregistered".Translate(), "Composition dealer".Translate(), "Overseas".Translate()];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowSupplierGstin))]
    private string? _supplierGstStatus;

    public bool ShowSupplierGstin => SupplierGstStatus == SupplierGstStatuses[0] || SupplierGstStatus == SupplierGstStatuses[2];

    [ObservableProperty]
    private string _supplierGstin = "";

    [ObservableProperty]
    private bool _supplierReverseCharge;

    public IReadOnlyList<string> ReverseChargeKinds { get; } =
    [
        "Rent of a shop or office (unregistered landlord)".Translate(), "Legal services from an advocate".Translate(),
        "Goods transport (GTA)".Translate(), "Security services".Translate(), "Services from a director".Translate(),
        "Other reverse-charge services".Translate(),
    ];

    [ObservableProperty]
    private string? _reverseChargeKind;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SupplierPanHolder), nameof(TdsRateText))]
    private string _supplierPan = "";

    public string SupplierPanHolder => PanHolderOf(SupplierPan);

    /// <summary>An individual or HUF owner deducts TDS from suppliers only above ₹1 crore of turnover last year, ₹50 lakh for a profession.</summary>
    public static bool MustDeductTds => TurnoverLastYear > 1_00_00_000m;

    public bool ShowTdsChoice => MustDeductTds;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowTdsDetails))]
    private bool _deductTds;

    public bool ShowTdsDetails => DeductTds && MustDeductTds;

    public IReadOnlyList<string> TdsPaymentKinds { get; } =
    [
        "Contract work (was section 194C)".Translate(), "Professional fees (was section 194J)".Translate(),
        "Technical services (was section 194J)".Translate(), "Commission or brokerage (was section 194H)".Translate(),
        "Rent of land, building or furniture (was section 194-I)".Translate(), "Rent of machinery or equipment (was section 194-I)".Translate(),
        "Buying goods, over ₹50 lakh a year (was section 194Q)".Translate(),
    ];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TdsRateText))]
    private string? _tdsPaymentKind;

    /// <summary>The rate for contract work follows who the PAN belongs to: 1% for a person or HUF, 2% for anyone else.</summary>
    public string TdsRateText => PanHolderOf(SupplierPan) == "Individual".Translate() || PanHolderOf(SupplierPan) == "HUF".Translate()
        ? "1% (individual). 2% for firms and companies.".Translate()
        : "2% (firm or company). 1% for individuals.".Translate();

    [ObservableProperty]
    private bool _hasLowerRateCertificate;

    /// <summary>Shree Ganesh Interiors: an unregistered carpentry contractor, with TDS on contract work.</summary>
    public void ShowSampleContractor()
    {
        SupplierGstStatus = SupplierGstStatuses[1];
        SupplierPan = Suppliers[5].Pan!;
        DeductTds = true;
        TdsPaymentKind = TdsPaymentKinds[0];
    }

    /// <summary>Suresh Bhosale: the unregistered landlord, whose rent carries GST under reverse charge and no TDS.</summary>
    public void ShowSampleLandlord()
    {
        SupplierGstStatus = SupplierGstStatuses[1];
        SupplierReverseCharge = true;
        ReverseChargeKind = ReverseChargeKinds[0];
        SupplierPan = Suppliers[6].Pan!;
        DeductTds = false;
        TdsPaymentKind = TdsPaymentKinds[4];
    }

    #endregion

    #region S6 Document numbers

    public const int MaxDocumentNumberLength = 16;

    [ObservableProperty]
    private bool _isDocumentNumbersOpen;

    [RelayCommand]
    private void CloseDocumentNumbers() => IsDocumentNumbersOpen = false;

    public ObservableCollection<IndiaDocumentSeries> DocumentSeries { get; } = [];

    [ObservableProperty]
    private bool _restartEachApril = true;

    public bool CanSaveDocumentNumbers => DocumentSeries.All(s => !s.HasError);

    /// <summary>A pattern's number: {FY} is the financial year as 26-27, {YYYY} the year it starts in, and {0000} the running number at that width.</summary>
    public static string NumberFrom(string pattern, int number)
    {
        var text = pattern.Replace("{FY}", "26-27").Replace("{YYYY}", "2026");
        var start = text.IndexOf("{0", StringComparison.Ordinal);
        var end = start < 0 ? -1 : text.IndexOf('}', start);
        return end < 0 ? text : text[..start] + number.ToString(new string('0', end - start - 1)) + text[(end + 1)..];
    }

    private void FillDocumentSeries()
    {
        Series("Tax invoice".Translate(), "INV/{FY}/{0000}", 462);
        Series("Bill of supply".Translate(), "BOS/{FY}/{0000}", 1);
        Series("Credit note".Translate(), "CN/{FY}/{0000}", 10);
        Series("Debit note".Translate(), "DN/{FY}/{0000}", 1);
        Series("Self-invoice".Translate(), "SI/{FY}/{0000}", 12);
        Series("Payment voucher".Translate(), "PV/{FY}/{0000}", 12);
    }

    private void Series(string document, string pattern, int next) =>
        DocumentSeries.Add(new IndiaDocumentSeries { Document = document, Pattern = pattern, Next = next });

    /// <summary>The window with a tax invoice pattern that runs past GST's 16 characters.</summary>
    public void ShowTooLongPattern()
    {
        DocumentSeries[0] = new IndiaDocumentSeries { Document = DocumentSeries[0].Document, Pattern = "INVOICE/{FY}/{0000}", Next = 462 };
        OnPropertyChanged(nameof(CanSaveDocumentNumbers));
    }

    #endregion

    #region S13 Record payment by UPI

    /// <summary>Café Mocha paid INV/26-27/0438 by UPI on 4 January.</summary>
    public static DateTime UpiPaymentDate { get; } = new(2027, 1, 4);

    [ObservableProperty]
    private string _upiReference = "436812045781";

    #endregion
}
