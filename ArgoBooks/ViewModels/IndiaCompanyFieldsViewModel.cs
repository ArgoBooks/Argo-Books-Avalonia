using ArgoBooks.Core.Models.India;
using ArgoBooks.Core.Services.India;
using ArgoBooks.Core.Validation;
using ArgoBooks.Localization;
using CommunityToolkit.Mvvm.ComponentModel;
using ArgoBooks.Core.Services;

namespace ArgoBooks.ViewModels;

/// <summary>Edit Company's India section: PAN, TAN, business or profession, last year's turnover, the UPI ID and TCS.</summary>
public partial class IndiaCompanyFieldsViewModel : ObservableObject
{
    private CompanyIndia? _loaded;
    private TdsResponsibleDetails? _tdsResponsible;
    private bool _choosing;

    // Errors on a box still being typed into wait until it is full or the owner saves.
    private bool _checked;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PanHolder), nameof(PanError), nameof(HasChanges))]
    private string _pan = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TanError), nameof(HasChanges))]
    private string _tan = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasChanges))]
    private bool _sellsGoods = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasChanges))]
    private bool _isProfession;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TurnoverLastYear), nameof(TurnoverError), nameof(IsOverEInvoiceLine), nameof(HasChanges))]
    private string _turnoverText = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UpiIdError), nameof(HasChanges))]
    private string _upiId = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasChanges))]
    private bool _sellsTcsGoods;

    /// <summary>Who the PAN belongs to, shown in a grey tag inside the box.</summary>
    public string? PanHolder => IndiaFieldText.PanHolder(Pan);

    public string? PanError => Show(Pan, 10) && !IndianIds.IsPan(Pan) ? IndianIds.PanMessage.Translate() : null;

    public string? TanError => Show(Tan, 10) && !IndianIds.IsTan(Tan) ? IndianIds.TanMessage.Translate() : null;

    public string? UpiIdError => Show(UpiId, int.MaxValue) && !IndianIds.IsUpiId(UpiId) ? IndianIds.UpiIdMessage.Translate() : null;

    public decimal? TurnoverLastYear => IndiaFieldText.ParseRupees(TurnoverText);

    public string? TurnoverError =>
        !string.IsNullOrWhiteSpace(TurnoverText) && TurnoverLastYear == null ? "Enter an amount, or leave it empty.".Translate() : null;

    /// <summary>Over ₹5 crore, invoices to businesses must be registered on the e-invoice portal, which Argo Books doesn't do.</summary>
    public bool IsOverEInvoiceLine => IndiaCompany.OverEInvoiceLine(TurnoverLastYear);

    /// <summary>The help under the turnover, naming last financial year.</summary>
    public string TurnoverHelp
    {
        get
        {
            var year = DocumentNumbering.FinancialYearOf(DateTime.Today) - 1;
            return "From your books for {0}. Change it if your books started partway through the year.".TranslateFormat($"{year}-{(year + 1) % 100:D2}");
        }
    }

    public bool HasErrors => PanError != null || TanError != null || UpiIdError != null || TurnoverError != null;

    public bool HasChanges => !Equals(ToSave(), _loaded);

    /// <summary>Fills the section from the company's saved details. A company that hasn't typed its turnover starts with what its books show for last year.</summary>
    public void Load(CompanyIndia? india, decimal? booksTurnover = null)
    {
        _checked = false;
        _tdsResponsible = india?.TdsResponsible;
        Pan = india?.Pan ?? "";
        Tan = india?.Tan ?? "";
        ChooseProfession(india?.IsProfession == true);
        TurnoverText = (india?.TurnoverLastYear ?? booksTurnover) is { } turnover ? IndiaFieldText.Rupees(turnover) : "";
        UpiId = india?.UpiId ?? "";
        SellsTcsGoods = india?.SellsTcsGoods == true;
        _loaded = india?.TurnoverLastYear == null && booksTurnover != null ? ToSave() : india;
        RaiseErrors();
    }

    /// <summary>Shows every error, including those on boxes still being typed into, and says whether the section can be saved.</summary>
    public bool Validate()
    {
        _checked = true;
        RaiseErrors();
        return !HasErrors;
    }

    /// <summary>Fills an empty PAN from the one inside the GSTIN.</summary>
    public void FillPanFrom(string? pan)
    {
        if (string.IsNullOrWhiteSpace(Pan) && IndianIds.IsPan(pan))
            Pan = IndianIds.Clean(pan);
    }

    /// <summary>The details to save, or null when nothing is filled in.</summary>
    public CompanyIndia? ToSave()
    {
        var india = new CompanyIndia
        {
            Pan = Cleaned(Pan),
            Tan = Cleaned(Tan),
            IsProfession = IsProfession,
            TurnoverLastYear = TurnoverLastYear,
            UpiId = string.IsNullOrWhiteSpace(UpiId) ? null : UpiId.Trim(),
            SellsTcsGoods = SellsTcsGoods,
            // The person responsible for TDS is set in the TDS window, so Edit Company carries it through unchanged.
            TdsResponsible = _tdsResponsible
        };
        return india == new CompanyIndia() ? null : india;
    }

    private static string? Cleaned(string text) => IndianIds.Clean(text) is { Length: > 0 } clean ? clean : null;

    private bool Show(string text, int fullLength) =>
        !string.IsNullOrWhiteSpace(text) && (_checked || IndianIds.Clean(text).Length >= fullLength);

    private void RaiseErrors()
    {
        OnPropertyChanged(nameof(PanError));
        OnPropertyChanged(nameof(TanError));
        OnPropertyChanged(nameof(UpiIdError));
        OnPropertyChanged(nameof(TurnoverError));
    }

    // The two radio buttons are two properties, so setting one sets the other without the change handlers undoing it.
    private void ChooseProfession(bool profession)
    {
        _choosing = true;
        IsProfession = profession;
        SellsGoods = !profession;
        _choosing = false;
    }

    partial void OnSellsGoodsChanged(bool value)
    {
        if (!_choosing && value) ChooseProfession(profession: false);
    }

    partial void OnIsProfessionChanged(bool value)
    {
        if (!_choosing && value) ChooseProfession(profession: true);
    }
}
