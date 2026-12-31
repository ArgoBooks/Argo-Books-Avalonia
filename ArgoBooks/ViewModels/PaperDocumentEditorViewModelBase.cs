using System.Collections.ObjectModel;
using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.InvoiceTemplates;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Localization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ArgoBooks.Helpers;

namespace ArgoBooks.ViewModels;

/// <summary>A line on the editable document paper.</summary>
public interface IPaperLine
{
    string Description { get; set; }

    /// <summary>Set when the description was typed on the paper rather than loaded or picked.</summary>
    bool DescriptionTyped { get; set; }
    decimal? Quantity { get; set; }
    decimal? UnitPrice { get; set; }
    decimal Discount { get; }
    ProductOption? SelectedProduct { get; set; }

    /// <summary>The product the line was priced from, which decides whether it is a service.</summary>
    string? LineProductId { get; }

    /// <summary>The tax code that decides the line's tax, or null for a line from before codes.</summary>
    string? TaxCodeId { get; set; }
}

/// <summary>What the editable document paper calls back into, whichever document it shows.</summary>
public interface IPaperDocumentEditor
{
    void ApplyPaperEdit(string field, int? index, string value);
    void ToggleTotalsMode(string which);
    void SelectProductForLine(int index, string productId);
    void CreateProductForLine(int index);
    void AddLineFromPaper();
    void RemoveLineFromPaper(int index);
    void SelectCustomerFromPaper(string customerId);
    void CreateCustomerFromPaper();
    void SetDateFromPaper(string field, string iso);
    void SetLogoFromPaper(string base64);
    void DeleteLogoFromPaper();
    void SelectTaxCodeForLine(int index, string codeId);
    void CreateTaxCodeForLine(int index);
}

/// <summary>
/// The editor behind the editable document paper, shared by invoices and quotes: the fields the
/// paper edits in place, its pickers, the company-wide logo, and the create-customer/product
/// modals opened over it. Each document supplies how it renders, adds and removes lines, and
/// which dates the paper's two date slots are.
/// </summary>
public abstract partial class PaperDocumentEditorViewModelBase<TLine> : ViewModelBase, IPaperDocumentEditor
    where TLine : class, IPaperLine
{
    private readonly SalesTaxRulesService? _taxRules;

    protected PaperDocumentEditorViewModelBase() : this(null)
    {
    }

    protected PaperDocumentEditorViewModelBase(SalesTaxRulesService? rules)
    {
        _taxRules = rules;
        TaxPicker = new TaxCodePickerViewModel(() => TaxRules, () => TaxDate);
        TaxPicker.CodeChosen += SetAllLinesTaxCode;
        TaxPicker.CodeRemoved += OnTaxCodeRemoved;
    }

    [ObservableProperty]
    private CustomerOption? _selectedCustomer;

    [ObservableProperty]
    private bool _hasCustomerError;

    /// <summary>Shown when the chosen customer has a red tag, so it is noticed before the document goes out.</summary>
    [ObservableProperty]
    private string? _customerTagWarning;

    [ObservableProperty]
    private InvoiceTemplate? _selectedTemplate;

    [ObservableProperty]
    private string _modalNotes = string.Empty;

    // Totals fields, all edited directly in the totals block on the paper.
    [ObservableProperty]
    private decimal _taxRate;

    [ObservableProperty]
    private bool _taxIsFixed;

    [ObservableProperty]
    private decimal _shippingAmount;

    [ObservableProperty]
    private decimal _discountAmount;

    [ObservableProperty]
    private bool _discountIsPercent;

    [ObservableProperty]
    private string _customFeeLabel = string.Empty;

    [ObservableProperty]
    private decimal _customFeeAmount;

    [ObservableProperty]
    private bool _customFeeIsPercent;

    /// <summary>
    /// Preview mode renders the paper clean (no edit outlines, no add-line, no pickers) so the user
    /// sees exactly what the customer gets before sending.
    /// </summary>
    [ObservableProperty]
    private bool _isEditorPreviewing;

    /// <summary>
    /// True while a modal is open over the editor. The paper is a native web view that draws above
    /// Avalonia content and would cover that modal, so it is hidden meanwhile.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPaperHiddenForOverlay))]
    private bool _isNestedModalOpen;

    /// <summary>True while the paper has to step aside for a modal above it, which it never does where it is drawn inside Avalonia.</summary>
    public bool IsPaperHiddenForOverlay => IsNestedModalOpen && !Services.WebViewEnvironment.PaperDrawsInsideAvalonia;

    /// <summary>True when the line prices already hold the tax, so the tax is worked out from inside them and not added to the total.</summary>
    [ObservableProperty]
    private bool _pricesIncludeTax;

    /// <summary>Shown when a line's code no longer exists, so the saved tax is kept until a code is chosen.</summary>
    [ObservableProperty]
    private string? _taxCodeWarning;

    /// <summary>The codes the lines can take and the form that adds one.</summary>
    public TaxCodePickerViewModel TaxPicker { get; }

    /// <summary>Line items, edited in place on the paper.</summary>
    public ObservableCollection<TLine> LineItems { get; } = [];

    public ObservableCollection<CustomerOption> CustomerOptions { get; } = [];

    public ObservableCollection<ProductOption> ProductOptions { get; } = [];

    /// <summary>The invoice templates, which quotes share so both documents look the same.</summary>
    public ObservableCollection<InvoiceTemplate> TemplateOptions { get; } = [];

    /// <summary>Config the paper's live totals recompute needs: currency, deposit, paid, fee.</summary>
    public abstract string TotalsConfigJson { get; }

    /// <summary>
    /// Re-renders the paper from current state. Structured changes (customer, dates, template,
    /// totals modes, lines added or removed) call this. Text typed into the paper must NOT: a
    /// reload would interrupt typing.
    /// </summary>
    protected abstract void RegeneratePaper();

    protected abstract void AddBlankLine();

    protected abstract void RemoveLineAt(int index);

    /// <param name="field">"issueDate", or "dueDate" for the paper's second date slot.</param>
    protected abstract void ApplyPaperDate(string field, DateTimeOffset date);

    protected virtual void OnTemplateChanged(InvoiceTemplate? template) => RegeneratePaper();

    // Amounts are typed straight into the paper, so they must NOT re-render: rebuilding the page
    // mid-keystroke recreates the field the caret is in and the next character goes nowhere.
    protected virtual void OnTotalsAmountChanged() { }

    // Percent against fixed is a click on the swap button, so a re-render puts the new symbol on the paper.
    protected virtual void OnTotalsModeChanged() => RegeneratePaper();

    /// <summary>The last text typed into the paper's customer box, matched to a customer or not.</summary>
    protected string TypedCustomerName { get; set; } = string.Empty;

    /// <summary>How many decimal places the document's currency prints, which is what it is typed to.</summary>
    protected virtual int MoneyDecimals => 2;

    // The paper prints money at the currency's places and a rate at two, so a figure typed with more
    // than that would show rounded while the totals still used what was typed, and the invoice would
    // not add up from the figures on it.
    private decimal RoundTyped(decimal value, bool isMoney) =>
        decimal.Round(value, isMoney ? MoneyDecimals : 2, MidpointRounding.AwayFromZero);

    partial void OnSelectedCustomerChanged(CustomerOption? value)
    {
        if (value != null && !string.IsNullOrEmpty(value.Id))
            HasCustomerError = false;
        CustomerTagWarning = RedTagWarning.For(App.CompanyManager?.CompanyData, value?.Id);
        // Where the customer is decides each line's tax, so a saved document keeps its codes while it loads.
        if (!IsLoadingDocument)
        {
            if (_pricesIncludeTaxFollowsCustomer)
            {
                var before = PricesIncludeTax;
                SetDefaultPricesIncludeTax(value?.Id);
                if (PricesIncludeTax != before && LineItems.Any(l => l.UnitPrice is > 0))
                    PricesIncludeTaxNotice = PricesIncludeTax
                        ? "Prices now include tax, since this customer is not a business. Check the total.".Translate()
                        : "Prices now leave tax out, since this customer is a business. Check the total.".Translate();
            }
            ChooseTaxCodes();
        }
        RegeneratePaper();
    }

    partial void OnPricesIncludeTaxChanged(bool value)
    {
        if (!_settingDefaultPricesIncludeTax)
        {
            _pricesIncludeTaxFollowsCustomer = false;
            PricesIncludeTaxNotice = null;
        }
        _taxOverride = null;
        OnTaxChanged();
        RegeneratePaper();
    }

    partial void OnSelectedTemplateChanged(InvoiceTemplate? value) => OnTemplateChanged(value);
    partial void OnTaxRateChanged(decimal value) => OnTotalsAmountChanged();
    partial void OnShippingAmountChanged(decimal value) => OnTotalsAmountChanged();
    partial void OnDiscountAmountChanged(decimal value) => OnTotalsAmountChanged();
    partial void OnCustomFeeAmountChanged(decimal value) => OnTotalsAmountChanged();
    partial void OnTaxIsFixedChanged(bool value) => OnTotalsModeChanged();
    partial void OnDiscountIsPercentChanged(bool value) => OnTotalsModeChanged();
    partial void OnCustomFeeIsPercentChanged(bool value) => OnTotalsModeChanged();

    /// <summary>
    /// Applies a single edit made directly on the paper back into the editor state. Numbers parse
    /// leniently, because the paper shows formatted, currency-prefixed values.
    /// </summary>
    public void ApplyPaperEdit(string field, int? index, string value)
    {
        switch (field)
        {
            case "notes":
                // The paper falls back to the template's footer when the document has no notes of its own, so a commit handing that same text back is the fallback, not typing.
                if (value != (SelectedTemplate?.FooterText ?? string.Empty))
                    ModalNotes = value;
                break;
            case "description":
                if (index is int di && di >= 0 && di < LineItems.Count)
                {
                    // Every field is committed on each flush, so only a value that differs counts as typing.
                    if (LineItems[di].Description != value)
                        LineItems[di].DescriptionTyped = true;
                    LineItems[di].Description = value;
                }
                break;
            case "customer":
                // The customer box is a strict pick from the list, so typed text is kept only to tell the user it matched nothing.
                TypedCustomerName = value;
                break;
            case "quantity":
                // Rounded on the way in, so the figure the customer reads is the one the line total is worked out from.
                if (index is int qi && qi >= 0 && qi < LineItems.Count && TryParsePaperNumber(value, out var q))
                    LineItems[qi].Quantity = decimal.Round(q, 3, MidpointRounding.AwayFromZero);
                break;
            case "rate":
                if (index is int ri && ri >= 0 && ri < LineItems.Count && TryParsePaperNumber(value, out var r))
                    SetLinePrice(LineItems[ri], RoundTyped(r, isMoney: true));
                break;
            // An empty box means the placeholder is showing, i.e. zero (not "leave unchanged").
            case "taxValue":
                if (string.IsNullOrWhiteSpace(value)) TaxRate = 0;
                else if (TryParsePaperNumber(value, out var tax)) TaxRate = RoundTyped(tax, TaxIsFixed);
                break;
            // A tax equal to the one the codes work out is no override, which the paper's script decides the same way.
            case "taxAmountValue":
                var typedTax = string.IsNullOrWhiteSpace(value) ? 0m : TryParsePaperNumber(value, out var amount) ? RoundTyped(amount, isMoney: true) : (decimal?)null;
                if (typedTax is { } typed && HasLineTaxCodes)
                {
                    decimal? taxOverride = typed == RoundTyped(CodedTax(TaxLineItems(), applyOverride: false).Tax, isMoney: true) ? null : typed;
                    if (taxOverride != _taxOverride)
                    {
                        _taxOverride = taxOverride;
                        OnTaxChanged();
                    }
                }
                break;
            case "hsn":
            case "gstUnit":
                if (index is int hi && hi >= 0 && hi < LineItems.Count)
                    ApplyIndiaLineEdit(LineItems[hi], field, value);
                break;
            case "shippingValue":
                if (string.IsNullOrWhiteSpace(value)) ShippingAmount = 0;
                else if (TryParsePaperNumber(value, out var ship)) ShippingAmount = RoundTyped(ship, isMoney: true);
                break;
            case "discountValue":
                if (string.IsNullOrWhiteSpace(value)) DiscountAmount = 0;
                else if (TryParsePaperNumber(value, out var disc)) DiscountAmount = RoundTyped(disc, !DiscountIsPercent);
                break;
            case "feeValue":
                if (string.IsNullOrWhiteSpace(value)) CustomFeeAmount = 0;
                else if (TryParsePaperNumber(value, out var fee)) CustomFeeAmount = RoundTyped(fee, !CustomFeeIsPercent);
                break;
        }
    }

    /// <summary>Toggles a totals field between percent and fixed from the paper's swap button.</summary>
    public void ToggleTotalsMode(string which)
    {
        switch (which)
        {
            case "tax": TaxIsFixed = !TaxIsFixed; break;
            case "discount": DiscountIsPercent = !DiscountIsPercent; break;
            case "fee": CustomFeeIsPercent = !CustomFeeIsPercent; break;
        }
    }

    // Pulls a number out of a value that may carry a currency symbol / thousands separators.
    private static bool TryParsePaperNumber(string raw, out decimal result)
    {
        var cleaned = new string(raw.Where(c => char.IsDigit(c) || c == '.' || c == '-').ToArray());
        return decimal.TryParse(cleaned, System.Globalization.NumberStyles.Number,
            System.Globalization.CultureInfo.InvariantCulture, out result);
    }

    /// <summary>The product options, as JSON, for the line picker built inside the paper.</summary>
    public string ProductsJson =>
        System.Text.Json.JsonSerializer.Serialize(
            ProductOptions.Select(p => new { id = p.Id, name = p.Name, price = p.UnitPrice }));

    /// <summary>The customer options, as JSON, for the Bill To picker built inside the paper.</summary>
    public string CustomersJson =>
        System.Text.Json.JsonSerializer.Serialize(CustomerOptions.Select(c => new { id = c.Id, name = c.Name }));

    /// <summary>
    /// Fills a line from the paper's product picker. Setting SelectedProduct fills the description
    /// and price through the line's own handler; then the paper re-renders.
    /// </summary>
    public void SelectProductForLine(int index, string productId)
    {
        if (index < 0 || index >= LineItems.Count) return;
        var product = ProductOptions.FirstOrDefault(p => p.Id == productId);
        if (product == null) return;
        LineItems[index].SelectedProduct = product;
        ChooseTaxCode(LineItems[index]);
        OnTaxChanged();
        RegeneratePaper();
    }

    /// <summary>Opens the create-product modal from the paper picker's "create new".</summary>
    public void CreateProductForLine(int index)
    {
        if (index < 0 || index >= LineItems.Count) return;
        OpenCreateProduct(LineItems[index]);
    }

    /// <summary>Adds a blank line from the paper's "+ Add line item" and re-renders.</summary>
    public void AddLineFromPaper()
    {
        AddBlankLine();
        RegeneratePaper();
    }

    /// <summary>Removes a line from the paper's "x" and re-renders (keeps at least one).</summary>
    public void RemoveLineFromPaper(int index)
    {
        if (index < 0 || index >= LineItems.Count || LineItems.Count <= 1) return;
        RemoveLineAt(index);
        RegeneratePaper();
    }

    /// <summary>Selects a customer from the paper's Bill To picker; re-renders via the change handler.</summary>
    public void SelectCustomerFromPaper(string customerId)
    {
        var customer = CustomerOptions.FirstOrDefault(c => c.Id == customerId);
        if (customer != null) SelectedCustomer = customer;
    }

    /// <summary>Opens the create-customer modal from the paper's Bill To picker.</summary>
    public void CreateCustomerFromPaper() => OpenCreateCustomer();

    /// <summary>Sets a date from the paper's date editor (yyyy-MM-dd); re-renders via the change handler.</summary>
    public void SetDateFromPaper(string field, string iso)
    {
        if (!DateTime.TryParse(iso, System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.None, out var date))
            return;
        ApplyPaperDate(field, new DateTimeOffset(date));
    }

    // The logo the user set on the paper this session. null = untouched (leave each template's own
    // logo alone); "" = explicitly removed; otherwise the raw base64 to carry across template switches.
    protected string? PaperLogo { get; set; }

    /// <summary>Sets the template's logo (raw base64) from the paper's logo click, re-rendering.</summary>
    public void SetLogoFromPaper(string base64)
    {
        if (string.IsNullOrEmpty(base64)) return;
        PaperLogo = base64;
        ApplyPaperLogo();
        RegeneratePaper();
    }

    /// <summary>Removes the logo when the user clicks the hover "x" on the paper, re-rendering.</summary>
    public void DeleteLogoFromPaper()
    {
        PaperLogo = string.Empty;
        ApplyPaperLogo();
        RegeneratePaper();
    }

    // The logo is a single company-wide choice shared by invoices and quotes: apply it to every
    // template (and persist) so it shows on all of them and survives closing the editor.
    private void ApplyPaperLogo()
    {
        if (PaperLogo == null) return;
        var remove = PaperLogo.Length == 0;
        // TemplateOptions holds the company's actual templates, so mutating them here updates the
        // persisted objects directly.
        var companyData = App.CompanyManager?.CompanyData;
        foreach (var template in TemplateOptions)
        {
            // Anything already sent under the outgoing logo keeps it.
            if (companyData != null)
                LogoHistory.RetireLogo(companyData, template, remove ? null : PaperLogo);

            if (remove)
            {
                template.LogoBase64 = null;
                template.ShowLogo = false;
            }
            else
            {
                template.LogoBase64 = PaperLogo;
                template.LogoWidth = 150;
                template.ShowLogo = true;
            }
        }
        // The logo belongs to the company's templates, so it stays to be saved even if the user cancels this document.
        App.CompanyManager?.MarkChangedWithoutUndo();
    }

    protected void LoadCustomerOptions() =>
        OptionLoader.Fill(CustomerOptions,
            OptionLoader.Customers(App.CompanyManager?.CompanyData).AsOptions<CustomerOption>());

    // Revenue products only: both documents offer something to a customer, not something bought.
    protected void LoadProductOptions()
    {
        ProductOptions.Clear();

        var companyData = App.CompanyManager?.CompanyData;
        if (companyData?.Products == null) return;

        foreach (var product in companyData.Products
                     .Where(p => p.Type == CategoryType.Revenue)
                     .OrderBy(p => p.Name))
        {
            ProductOptions.Add(new ProductOption
            {
                Id = product.Id,
                Name = product.Name,
                Description = product.Description,
                UnitPrice = product.UnitPrice,
                Unit = product.UnitOfMeasure,
                UnitCode = product.UnitCode,
                Hsn = product.India?.HsnCode,
                GstUnit = product.India?.GstUnit,
                GstRate = product.India?.GstRate
            });
        }
    }

    // One-shot handlers for the "create entity from this modal" flows.
    private EventHandler? _customerSavedHandler;
    private EventHandler? _productSavedHandler;

    // Hide the paper while a modal is open on top of it; restore when it closes (its open flag flips back to false, on save or cancel).
    protected void HideWebViewWhileModalOpen(System.ComponentModel.INotifyPropertyChanged modalVm, string openFlagName, Func<bool> isOpen)
    {
        IsNestedModalOpen = true;
        System.ComponentModel.PropertyChangedEventHandler? handler = null;
        handler = (_, args) =>
        {
            if (args.PropertyName == openFlagName && !isOpen())
            {
                IsNestedModalOpen = false;
                modalVm.PropertyChanged -= handler;
            }
        };
        modalVm.PropertyChanged += handler;
    }

    /// <summary>Opens the create customer modal on top of the editor.</summary>
    [RelayCommand]
    private void OpenCreateCustomer()
    {
        var customerModals = App.CustomerModalsViewModel;
        if (customerModals == null) return;

        CreateModalSubscription.RearmOnce(ref _customerSavedHandler,
            h => customerModals.CustomerSaved += h,
            h => customerModals.CustomerSaved -= h,
            () =>
            {
                LoadCustomerOptions();
                OnPropertyChanged(nameof(CustomersJson));

                // Auto-select the customer the user just created.
                var newCustomer = CustomerOptions.FirstOrDefault(c => c.Id == customerModals.LastSavedCustomerId);
                if (newCustomer != null)
                    SelectedCustomer = newCustomer;
            });
        HideWebViewWhileModalOpen(customerModals, nameof(customerModals.IsAddModalOpen), () => customerModals.IsAddModalOpen);
        customerModals.OpenAddModal();
    }

    /// <summary>Opens the create product modal on top of the editor.</summary>
    private void OpenCreateProduct(TLine? line)
    {
        var productModals = App.ProductModalsViewModel;
        if (productModals == null) return;

        CreateModalSubscription.RearmOnce(ref _productSavedHandler,
            h => productModals.ProductSaved += h,
            h => productModals.ProductSaved -= h,
            () =>
            {
                LoadProductOptions();
                OnPropertyChanged(nameof(ProductsJson));

                // Auto-select the new product into the line whose picker launched the create.
                if (line != null)
                {
                    var newProduct = ProductOptions.FirstOrDefault(p => p.Id == productModals.LastSavedProductId);
                    if (newProduct != null)
                    {
                        line.SelectedProduct = newProduct;
                        ChooseTaxCode(line);
                        OnTaxChanged();
                    }
                }
                RegeneratePaper();
            });
        HideWebViewWhileModalOpen(productModals, nameof(productModals.IsAddModalOpen), () => productModals.IsAddModalOpen);
        productModals.OpenAddModal();
    }

    #region Tax codes

    // A typed tax, which the parts are scaled to until a code or the prices-include-tax box changes.
    private decimal? _taxOverride;

    // What a saved document was opened with: its parts and tax, and the figures they were worked out from.
    private List<RecordedTaxPart>? _savedTaxParts;
    private decimal _savedTax;
    private string? _savedTaxInputs;

    protected SalesTaxRulesService TaxRules => _taxRules ?? SalesTaxRulesService.Shared;

    /// <summary>The date the document's rates are read on.</summary>
    protected abstract DateTime TaxDate { get; }

    /// <summary>True while a saved document fills the editor, so the codes it was saved with are not chosen again.</summary>
    protected bool IsLoadingDocument { get; set; }

    /// <summary>Where the document's sale is taxed, from the last code chosen or as saved.</summary>
    protected SupplyPlace? DocumentSupplyPlace { get; set; }

    /// <summary>True when any line has a code, so the tax comes from the codes and not the document's own rate.</summary>
    public bool HasLineTaxCodes => InvoiceMath.HasTaxCodes(TaxLineItems());

    /// <summary>The tax per part, each rounded once for the document.</summary>
    public IReadOnlyList<RecordedTaxPart> TaxParts => HasLineTaxCodes ? CodedTax(TaxLineItems()).Parts : [];

    /// <summary>The tax a document charges: from its codes, or from its own rate when no line has one.</summary>
    protected decimal DocumentTax(decimal taxableBase) =>
        HasLineTaxCodes ? CodedTax(TaxLineItems()).Tax : InvoiceMath.Tax(taxableBase, TaxRate, TaxIsFixed);

    /// <summary>The tax the codes charge, or zero for a document whose lines have none.</summary>
    protected decimal CodedTaxAmount => HasLineTaxCodes ? CodedTax(TaxLineItems()).Tax : 0m;

    /// <summary>The tax added on top of the prices, which is none when the prices already hold it.</summary>
    protected decimal TaxAddedToTotal(decimal tax) => HasLineTaxCodes && PricesIncludeTax ? 0m : tax;

    /// <summary>The rate a document stores for the places that read one figure: a coded document's tax over its amount before tax, to three places, unless its tax is still as saved.</summary>
    protected decimal TaxRateToSave(decimal taxableBase, decimal tax)
    {
        if (!HasLineTaxCodes || TaxIsAsSaved) return TaxRate;
        return InvoiceMath.CodedTaxRate(taxableBase, tax, PricesIncludeTax);
    }

    /// <summary>A coded document's rate is a percent once worked out again, so it is fixed only while its tax is as saved.</summary>
    protected bool TaxIsFixedToSave => (!HasLineTaxCodes || TaxIsAsSaved) && TaxIsFixed;

    private bool TaxIsAsSaved => _taxOverride == null && UsesSavedTax(TaxLineItems());

    /// <summary>True for a document that saves only the lines with a description, such as a quote; the tax is worked out from the saved lines only, so the editor shows what is stored.</summary>
    protected virtual bool SavesOnlyDescribedLines => false;

    private bool IsSavedLine(TLine line) => !SavesOnlyDescribedLines || !string.IsNullOrWhiteSpace(line.Description);

    /// <summary>Raised after anything that changes the tax, so the document can refresh its totals.</summary>
    protected virtual void OnTaxChanged()
    {
        OnPropertyChanged(nameof(TaxParts));
        OnPropertyChanged(nameof(HasLineTaxCodes));
        TaxCodeWarning = AnyCodeUnresolved(TaxLineItems())
            ? "A tax code on this document is no longer available, so its saved tax is kept. Choose a code for each line to work the tax out again.".Translate()
            : null;
        string? common = LineItems.Select(l => l.TaxCodeId).Distinct().Count() == 1 ? LineItems.FirstOrDefault()?.TaxCodeId : null;
        TaxPicker.ShowCommon(common);
    }

    /// <summary>Sets a line's code from the paper's tax picker; a typed tax goes, because the new code's parts are worked out afresh.</summary>
    public void SelectTaxCodeForLine(int index, string codeId)
    {
        if (index < 0 || index >= LineItems.Count) return;
        LineItems[index].TaxCodeId = codeId;
        DocumentSupplyPlace = PlaceOfPickedCode(LineItems[index], codeId);
        _taxOverride = null;
        OnTaxChanged();
        RegeneratePaper();
    }

    /// <summary>Opens the add-a-code form from a line's tax picker, giving that line the new code.</summary>
    public void CreateTaxCodeForLine(int index)
    {
        if (index < 0 || index >= LineItems.Count) return;
        OpenTaxCodeForm(code => SelectTaxCodeForLine(index, code.Id));
    }

    /// <summary>Opens the add-a-code form from the sidebar, giving every line the new code.</summary>
    [RelayCommand]
    private void AddTaxCodeForAllLines() => OpenTaxCodeForm(code => SetAllLinesTaxCode(code.Id));

    private void OpenTaxCodeForm(Action<TaxCode> onSaved)
    {
        TaxPicker.OpenAddForm(onSaved);
        if (TaxPicker.IsFormOpen)
            HideWebViewWhileModalOpen(TaxPicker, nameof(TaxPicker.IsFormOpen), () => TaxPicker.IsFormOpen);
    }

    private void SetAllLinesTaxCode(string codeId)
    {
        foreach (var line in LineItems)
            line.TaxCodeId = codeId;
        DocumentSupplyPlace = LineItems.Count == 0 ? null : PlaceOfPickedCode(LineItems[0], codeId);
        _taxOverride = null;
        OnTaxChanged();
        RegeneratePaper();
    }

    private void OnTaxCodeRemoved(string codeId)
    {
        if (LineItems.All(l => l.TaxCodeId != codeId)) return;
        foreach (var line in LineItems.Where(l => l.TaxCodeId == codeId))
            ChooseTaxCode(line);
        _taxOverride = null;
        OnTaxChanged();
        RegeneratePaper();
    }

    /// <summary>Sets a line's price; a line still on the code chosen for it takes the choice for the new price, since a code can be limited to cheaper items.</summary>
    private void SetLinePrice(TLine line, decimal price)
    {
        if (line.UnitPrice == price) return;
        string? chosen = line.LineProductId == null ? null : ChoiceFor(line)?.CodeId;
        line.UnitPrice = price;
        if (chosen == null || line.TaxCodeId != chosen || ChoiceFor(line) is not { } choice || choice.CodeId == chosen) return;
        line.TaxCodeId = choice.CodeId;
        DocumentSupplyPlace = choice.Place;
        _taxOverride = null;
        OnTaxChanged();
        RegeneratePaper();
    }

    /// <summary>Gives a line the code its sale starts with, from where the customer is and what the product is.</summary>
    protected void ChooseTaxCode(TLine line)
    {
        if (ChoiceFor(line) is not { } choice) return;
        line.TaxCodeId = choice.CodeId;
        DocumentSupplyPlace = choice.Place;
    }

    private TaxChoice? ChoiceFor(TLine line)
    {
        if (App.CompanyManager?.CompanyData is not { } data) return null;
        return ChoiceForLine(line, TaxCodeChooser.ForSaleLine(data, TaxRules, TaxDate, SelectedCustomer?.Id, line.LineProductId, UnsavedSaleBeforeTax(data),
            line.UnitPrice, PlaceOfSupplyOverride));
    }

    /// <summary>Where the sale is supplied when the owner picked it, such as an Indian invoice's place of supply; null lets the customer's address decide.</summary>
    protected virtual SupplyPlace? PlaceOfSupplyOverride => null;

    /// <summary>The code a line takes, which a document can change from the chooser's, as an Indian invoice does for reverse charge.</summary>
    protected virtual TaxChoice ChoiceForLine(TLine line, TaxChoice choice) => choice;

    /// <summary>Applies a line's HSN code or GST unit typed on an Indian invoice's paper.</summary>
    protected virtual void ApplyIndiaLineEdit(TLine line, string field, string value)
    {
    }

    /// <summary>The currency of the document's amounts while it is a sale not saved yet, which a distance-sales threshold counts itself; null for any other document, whose sale is counted once saved or is no sale.</summary>
    protected virtual string? UnsavedSaleCurrency => null;

    private decimal? UnsavedSaleBeforeTax(CompanyData data)
    {
        if (UnsavedSaleCurrency is not { } currency) return null;
        var lines = TaxLineItems();
        var (discount, fee) = TaxAdjustments(lines);
        var taxableBase = InvoiceMath.TaxableBase(InvoiceMath.Subtotal(lines), discount, fee, ShippingAmount);
        var beforeTax = HasLineTaxCodes && PricesIncludeTax ? taxableBase - CodedTaxAmount : taxableBase;
        return DisplayCurrency.FromNative(beforeTax, currency, data.Settings.Localization.Currency, TaxDate) ?? beforeTax;
    }

    private SupplyPlace? PlaceOfPickedCode(TLine line, string codeId) =>
        TaxCodePickerViewModel.PlaceOfPickedCode(ChoiceFor(line), codeId, Catalog()?.Resolve(codeId, TaxDate));

    /// <summary>Chooses every line's code again, as a new customer can move the sale to another place.</summary>
    protected void ChooseTaxCodes()
    {
        foreach (var line in LineItems)
            ChooseTaxCode(line);
        _taxOverride = null;
        OnTaxChanged();
    }

    /// <summary>Lists the codes and works the rates out again for a new date, since a rate can change on a date.</summary>
    protected void OnTaxDateChanged()
    {
        TaxPicker.Refresh();
        OnTaxChanged();
    }

    /// <summary>Starts a new document's tax: no saved parts, and prices holding the tax where the country prices that way.</summary>
    protected void StartNewDocumentTax()
    {
        ClearSavedTax();
        DocumentSupplyPlace = null;
        SetDefaultPricesIncludeTax(SelectedCustomer?.Id);
        _pricesIncludeTaxFollowsCustomer = true;
        PricesIncludeTaxNotice = null;
        TaxPicker.Refresh();
        OnTaxChanged();
    }

    // True on a new document until the owner sets the prices-include-tax box, so picking a business customer can still switch it off.
    private bool _pricesIncludeTaxFollowsCustomer;

    /// <summary>Tells the owner that picking the customer switched the prices-include-tax box, which changes the total of lines already priced.</summary>
    [ObservableProperty]
    private string? _pricesIncludeTaxNotice;
    private bool _settingDefaultPricesIncludeTax;

    private void SetDefaultPricesIncludeTax(string? customerId)
    {
        _settingDefaultPricesIncludeTax = true;
        try
        {
            PricesIncludeTax = App.CompanyManager?.CompanyData is { } data
                               && new TaxCodeChooser(data, new TaxCodeCatalog(data, TaxRules), TaxRules).PricesIncludeTaxByDefault(customerId);
        }
        finally
        {
            _settingDefaultPricesIncludeTax = false;
        }
    }

    /// <summary>Keeps a saved document's parts and tax until something they were worked out from changes, so opening and saving it changes no amount.</summary>
    protected void LoadSavedTax(IEnumerable<RecordedTaxPart> parts, decimal tax, bool pricesIncludeTax, SupplyPlace? place)
    {
        PricesIncludeTax = pricesIncludeTax;
        _pricesIncludeTaxFollowsCustomer = false;
        PricesIncludeTaxNotice = null;
        _taxOverride = null;
        DocumentSupplyPlace = place == null ? null : new SupplyPlace { Country = place.Country, Region = place.Region };
        _savedTaxParts = parts.Select(p => p.Clone()).ToList();
        _savedTax = tax;
        _savedTaxInputs = TaxInputs(TaxLineItems());
        TaxPicker.Refresh();
        OnTaxChanged();
    }

    protected void ClearSavedTax()
    {
        _savedTaxParts = null;
        _savedTaxInputs = null;
        _taxOverride = null;
    }

    /// <summary>A copy of a place, for a record that keeps its own.</summary>
    protected SupplyPlace? SupplyPlaceToSave() =>
        HasLineTaxCodes && DocumentSupplyPlace is { } place ? new SupplyPlace { Country = place.Country, Region = place.Region } : null;

    /// <summary>The parts to save, each a copy the record owns.</summary>
    protected List<RecordedTaxPart> TaxPartsToSave() => [.. TaxParts.Select(p => p.Clone())];

    /// <summary>The lines a save keeps, which are the lines the tax is worked out from.</summary>
    protected List<LineItem> TaxLineItems() =>
        LineItems.Where(IsSavedLine).Select(l => new LineItem
        {
            Quantity = l.Quantity ?? 0m,
            UnitPrice = l.UnitPrice ?? 0m,
            Discount = l.Discount,
            TaxCodeId = string.IsNullOrEmpty(l.TaxCodeId) ? null : l.TaxCodeId
        }).ToList();

    private (decimal Discount, decimal Fee) TaxAdjustments(IReadOnlyList<LineItem> lines)
    {
        var subtotal = InvoiceMath.Subtotal(lines);
        return (InvoiceMath.Discount(subtotal, DiscountAmount, DiscountIsPercent), InvoiceMath.CustomFee(subtotal, CustomFeeAmount, CustomFeeIsPercent));
    }

    private string TaxInputs(IReadOnlyList<LineItem> lines)
    {
        var (discount, fee) = TaxAdjustments(lines);
        return string.Join(";", lines.Select(l => $"{l.Subtotal.ToString(CultureInfo.InvariantCulture)}:{l.TaxCodeId}")
            .Append(discount.ToString(CultureInfo.InvariantCulture))
            .Append(fee.ToString(CultureInfo.InvariantCulture))
            .Append(ShippingAmount.ToString(CultureInfo.InvariantCulture))
            .Append(PricesIncludeTax ? "in" : "on")
            .Append(TaxDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)));
    }

    private TaxCodeCatalog? Catalog() =>
        App.CompanyManager?.CompanyData is { } data ? new TaxCodeCatalog(data, TaxRules) : null;

    private bool AnyCodeUnresolved(IReadOnlyList<LineItem> lines)
    {
        var catalog = Catalog();
        return catalog != null && lines.Any(l => l.TaxCodeId != null && catalog.Resolve(l.TaxCodeId, TaxDate) == null);
    }

    // True while the saved parts stand: nothing they came from has changed, or a code can no longer be worked out.
    private bool UsesSavedTax(IReadOnlyList<LineItem> lines) =>
        _savedTaxParts != null && (TaxInputs(lines) == _savedTaxInputs || AnyCodeUnresolved(lines));

    private (List<RecordedTaxPart> Parts, decimal Tax) CodedTax(IReadOnlyList<LineItem> lines, bool applyOverride = true)
    {
        List<RecordedTaxPart> parts;
        decimal tax;
        if (UsesSavedTax(lines))
        {
            parts = _savedTaxParts!.Select(p => p.Clone()).ToList();
            tax = _savedTax;
        }
        else if (Catalog() is { } catalog)
        {
            var (discount, fee) = TaxAdjustments(lines);
            parts = InvoiceMath.TaxParts(lines, discount, fee, ShippingAmount, id => catalog.Resolve(id, TaxDate), PricesIncludeTax);
            tax = TaxPartMath.Tax(parts);
        }
        else
        {
            return ([], 0m);
        }

        if (applyOverride && _taxOverride is { } typed)
        {
            parts = TaxPartMath.ScaleChargedTo(parts, typed);
            tax = TaxPartMath.Tax(parts);
        }

        return (parts, tax);
    }

    /// <summary>The line codes, the codes' parts and the saved parts, as JSON, for the tax script inside the paper.</summary>
    public string PaperTaxDataJson
    {
        get
        {
            var lines = TaxLineItems();
            var lineCodes = LineItems.Select(l => string.IsNullOrEmpty(l.TaxCodeId) ? null : l.TaxCodeId).ToList();
            var catalog = Catalog();
            var codes = new Dictionary<string, object>();
            var names = new Dictionary<string, string>();
            foreach (var id in lineCodes.OfType<string>().Distinct())
            {
                if (catalog?.Resolve(id, TaxDate) is not { } code) continue;
                var reverseCharge = code.Treatment == TaxTreatment.ReverseCharge;
                codes[id] = new
                {
                    rc = reverseCharge,
                    percent = code.Percent,
                    exempt = code.ExemptPerItem,
                    parts = code.Parts.Select(p => new { key = TaxPartMath.KeyOf(p, reverseCharge), percent = p.Percent, label = InvoiceHtmlRenderer.PartLabel(p.Name, p.Percent) })
                };
                names[id] = code.Name;
            }

            object? saved = null;
            if (UsesSavedTax(lines))
            {
                var (discount, fee) = TaxAdjustments(lines);
                saved = new
                {
                    subtotals = lines.Select(l => l.Subtotal),
                    discount,
                    fee,
                    shipping = ShippingAmount,
                    tax = _savedTax,
                    parts = _savedTaxParts!.Select(p => new { key = TaxPartMath.KeyOf(p), rc = p.ReverseCharge, amount = p.Amount, taxable = p.Taxable, label = InvoiceHtmlRenderer.PartLabel(p.Name, p.Percent) })
                };
            }

            return System.Text.Json.JsonSerializer.Serialize(new
            {
                lines = lineCodes,
                kept = LineItems.Select(IsSavedLine),
                describedOnly = SavesOnlyDescribedLines,
                codes,
                names,
                include = PricesIncludeTax,
                @override = _taxOverride,
                saved,
                unresolved = AnyCodeUnresolved(lines),
                options = TaxPicker.Options.Select(o => new { id = o.Id, name = o.Display }),
                labels = new
                {
                    addCode = "+ Add a code".Translate(),
                    noCodes = "No tax codes found.".Translate(),
                    choose = "Choose a tax code".Translate(),
                    unknown = "Code no longer available".Translate(),
                    tip = "Tax code for this line".Translate(),
                    totalTax = "Total tax".Translate()
                }
            });
        }
    }

    /// <summary>The paper with the data its tax script reads, for an editable render of a coded document.</summary>
    protected string WithPaperTaxData(string html)
    {
        var script = "<script>window.__paperTaxData = " + PaperTaxDataJson.Replace("</", "<\\/") + ";</script>";
        return html.Contains("</body>", StringComparison.OrdinalIgnoreCase)
            ? html.Replace("</body>", script + "</body>", StringComparison.OrdinalIgnoreCase)
            : html + script;
    }

    #endregion
}
