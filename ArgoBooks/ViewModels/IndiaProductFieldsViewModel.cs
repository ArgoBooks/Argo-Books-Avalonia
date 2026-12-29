using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.India;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services.India;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Data;
using ArgoBooks.Localization;
using CommunityToolkit.Mvvm.ComponentModel;
using GstUnitCodes = ArgoBooks.Core.Data.GstUnits;

namespace ArgoBooks.ViewModels;

/// <summary>The product window's GST rows for an Indian company: the GST rate, the HSN or SAC code, the GST unit and TCS.</summary>
public partial class IndiaProductFieldsViewModel : ObservableObject
{
    private const string ServiceItemType = "Service";

    // What the rows held when the product was loaded, so the window knows whether the GST details changed.
    private Picked _loaded;

    // Set once the person picks a GST unit, after which a change of stock unit leaves it alone.
    private bool _unitPicked;

    private bool _followingStockUnit;

    private readonly IReadOnlyList<IndiaChoice<decimal?>> _listedRates = IndiaFieldText.GstRates();

    public IndiaProductFieldsViewModel()
    {
        Clear();
    }

    /// <summary>The rates a product can carry, then Exempt, plus a saved rate no longer listed so it isn't lost.</summary>
    [ObservableProperty]
    private IReadOnlyList<IndiaChoice<decimal?>> _gstRates = [];

    [ObservableProperty]
    private IndiaChoice<decimal?>? _selectedGstRate;

    /// <summary>Compensation cess is nil on every good since 1 February 2026, so None is the only choice.</summary>
    public IReadOnlyList<string> CessKinds { get; } = ["None".Translate()];

    [ObservableProperty]
    private string? _selectedCess;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HsnLabel), nameof(ShowGstUnit), nameof(HsnWarning))]
    private bool _isService;

    public string HsnLabel => IsService ? "SAC code".Translate() : "HSN code".Translate();

    /// <summary>Services have no unit in GST returns.</summary>
    public bool ShowGstUnit => !IsService;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HsnWarning))]
    private string? _hsnCode;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HsnHelp), nameof(HsnWarning))]
    private int _minimumDigits = HsnCatalog.FewestDigits;

    public string HsnHelp => MinimumDigits > HsnCatalog.FewestDigits
        ? "Your turnover last year was over ₹5 crore, so 6 digits are needed.".Translate()
        : "Your turnover last year was under ₹5 crore, so 4 digits are enough.".Translate();

    /// <summary>What is wrong with the code for a GST invoice, or null. It never stops the product saving.</summary>
    public string? HsnWarning => HsnCatalog.BuiltIn.Check(HsnCode, IsService ? HsnKind.Services : HsnKind.Goods, MinimumDigits) switch
    {
        HsnCodeCheck.Missing => IsService
            ? "GST invoices to businesses must show a SAC code.".Translate()
            : "GST invoices to businesses must show an HSN code.".Translate(),
        HsnCodeCheck.WrongKind => IsService
            ? "This is an HSN code, which is for goods.".Translate()
            : "This is a SAC code, which is for services.".Translate(),
        HsnCodeCheck.TooFewDigits => "Use at least {0} digits.".TranslateFormat(MinimumDigits),
        _ => null
    };

    /// <summary>The codes the company's other products use, offered first when the box is opened.</summary>
    [ObservableProperty]
    private IReadOnlyList<string> _suggestedCodes = [];

    public IReadOnlyList<GstUnitOption> GstUnits { get; } = GstUnitOptions.All();

    [ObservableProperty]
    private GstUnitOption? _selectedGstUnit;

    /// <summary>The TCS row shows only for a company that sells goods TCS applies to.</summary>
    [ObservableProperty]
    private bool _showTcs;

    public IReadOnlyList<IndiaChoice<TcsGoods?>> TcsKinds { get; } = IndiaFieldText.TcsKinds();

    [ObservableProperty]
    private IndiaChoice<TcsGoods?>? _selectedTcs;

    /// <summary>Whether any GST row differs from the product as it was loaded.</summary>
    public bool HasChanges => Current() != _loaded;

    /// <summary>Fills the rows from a product, or with a new product's defaults when it is null, for the company's turnover and TCS setting.</summary>
    public void Load(Product? product, CompanyData? data)
    {
        var company = data?.Settings.Company;
        MinimumDigits = company == null ? HsnCatalog.FewestDigits : IndiaCompany.HsnDigits(company);
        ShowTcs = company?.India?.SellsTcsGoods == true;
        SuggestedCodes = data?.Products
            .Where(p => p != product && !string.IsNullOrWhiteSpace(p.India?.HsnCode))
            .Select(p => p.India!.HsnCode!.Trim())
            .Distinct()
            .ToList() ?? [];

        var india = product?.India;
        IsService = product?.ItemType == ServiceItemType;
        var savedRate = india?.IsExempt == true ? null : india?.GstRate;
        GstRates = RatesWith(savedRate);
        SelectedGstRate = india == null
            ? GstRates.FirstOrDefault(r => r.Value == IndiaGstRates.StandardRate)
            : india.IsExempt
                ? GstRates.FirstOrDefault(r => r.Value == null)
                : savedRate is { } rate ? GstRates.FirstOrDefault(r => r.Value == rate) : null;
        HsnCode = india?.HsnCode;
        SelectedCess = CessKinds[0];
        SelectedTcs = TcsKinds.FirstOrDefault(t => t.Value == india?.Tcs) ?? TcsKinds[0];

        var stockUnit = product?.UnitOfMeasure;
        var savedUnit = GstUnitOptions.For(GstUnits, india?.GstUnit);
        // A saved unit that is just what the stock unit gives keeps following the stock unit.
        _unitPicked = false;
        if (savedUnit != null && savedUnit.Code != GstUnitCodes.ForStockUnit(stockUnit))
        {
            SetUnit(savedUnit);
            _unitPicked = true;
        }
        else
        {
            FollowStockUnit(stockUnit);
        }

        _loaded = Current();
        OnPropertyChanged(nameof(HasChanges));
    }

    /// <summary>Puts the rows back to a new product's defaults.</summary>
    public void Clear()
    {
        GstRates = _listedRates;
        SelectedGstRate = GstRates.FirstOrDefault(r => r.Value == IndiaGstRates.StandardRate);
        HsnCode = null;
        IsService = false;
        SelectedCess = CessKinds[0];
        SelectedTcs = TcsKinds[0];
        _unitPicked = false;
        FollowStockUnit(null);
        _loaded = Current();
        OnPropertyChanged(nameof(HasChanges));
    }

    /// <summary>Gives the GST unit the stock unit's code, until the person picks a unit of their own.</summary>
    public void FollowStockUnit(string? stockUnit)
    {
        if (_unitPicked)
            return;
        SetUnit(GstUnitOptions.For(GstUnits, GstUnitCodes.ForStockUnit(stockUnit)));
    }

    /// <summary>The GST details to save on the product.</summary>
    public ProductIndia ToSave() => new()
    {
        HsnCode = string.IsNullOrWhiteSpace(HsnCode) ? null : HsnCode.Trim(),
        GstUnit = IsService ? null : SelectedGstUnit?.Code,
        GstRate = SelectedGstRate?.Value,
        IsExempt = SelectedGstRate is { Value: null },
        Tcs = ShowTcs ? SelectedTcs?.Value : null
    };

    private void SetUnit(GstUnitOption? unit)
    {
        _followingStockUnit = true;
        try
        {
            SelectedGstUnit = unit;
        }
        finally
        {
            _followingStockUnit = false;
        }
    }

    private IReadOnlyList<IndiaChoice<decimal?>> RatesWith(decimal? savedRate)
    {
        if (savedRate is not { } rate || _listedRates.Any(r => r.Value == rate))
            return _listedRates;
        var rates = _listedRates.ToList();
        rates.Insert(rates.Count - 1, new IndiaChoice<decimal?>(rate, IndiaFieldText.Percent(rate)));
        return rates;
    }

    // The unit counts only once picked, since a unit that follows the stock unit changes with the product's own unit.
    private Picked Current() => new(SelectedGstRate?.Value, SelectedGstRate is { Value: null }, string.IsNullOrWhiteSpace(HsnCode) ? null : HsnCode.Trim(),
        _unitPicked ? SelectedGstUnit?.Code : null, ShowTcs ? SelectedTcs?.Value : null);

    partial void OnSelectedGstRateChanged(IndiaChoice<decimal?>? value) => OnPropertyChanged(nameof(HasChanges));

    partial void OnHsnCodeChanged(string? value) => OnPropertyChanged(nameof(HasChanges));

    partial void OnSelectedTcsChanged(IndiaChoice<TcsGoods?>? value) => OnPropertyChanged(nameof(HasChanges));

    partial void OnSelectedGstUnitChanged(GstUnitOption? value)
    {
        if (!_followingStockUnit && value != null)
            _unitPicked = true;
        OnPropertyChanged(nameof(HasChanges));
    }

    private readonly record struct Picked(decimal? Rate, bool Exempt, string? Hsn, string? Unit, TcsGoods? Tcs);
}
