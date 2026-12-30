using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.India;
using ArgoBooks.Core.Services.InvoiceTemplates;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Localization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace ArgoBooks.ViewModels;

/// <summary>A document an Indian invoice can be issued as, named for the sidebar.</summary>
public sealed record IndiaKindOption(IndiaDocumentKind Kind, string Name)
{
    public override string ToString() => Name;
}

/// <summary>A place of supply in the sidebar: a state with its GST code, or outside India.</summary>
public sealed record PlaceOfSupplyOption(GstState State, string Name)
{
    public override string ToString() => Name;
}

/// <summary>The invoice editor's GST sections for an Indian company: the document, the place of supply, reverse charge, transport and ship-to.</summary>
public partial class InvoiceModalsViewModel
{
    private GstState? _indiaHome;
    private IndiaDocumentKind? _chosenKind;
    private GstState? _chosenPlace;
    private bool _loadingIndia;

    /// <summary>True for an Indian company with a known state, which gets the GST sections and the Indian paper.</summary>
    [ObservableProperty]
    private bool _isIndia;

    public IReadOnlyList<PlaceOfSupplyOption> PlacesOfSupply { get; } =
        GstStates.States.Select(s => new PlaceOfSupplyOption(s, s.Label))
            .Append(new PlaceOfSupplyOption(IndiaInvoices.ExportPlace, "Outside India (export)".Translate()))
            .ToList();

    public IReadOnlyList<PlaceOfSupplyOption> ShipToStates { get; } = GstStates.States.Select(s => new PlaceOfSupplyOption(s, s.Label)).ToList();

    /// <summary>The documents the owner can pick from: tax invoice or bill of supply for a regular registration, otherwise the one the registration allows.</summary>
    [ObservableProperty]
    private IReadOnlyList<IndiaKindOption> _indiaKinds = [];

    /// <summary>False when the registration leaves one document only, as for a composition dealer or a business without GST.</summary>
    public bool CanChooseIndiaKind => IndiaKinds.Count > 1;

    /// <summary>The place of supply and reverse charge matter only to a business that charges GST.</summary>
    public bool ShowsPlaceOfSupply => IsIndia && CurrentIndiaKind != IndiaDocumentKind.Invoice;

    public bool ShowsReverseCharge => ShowsPlaceOfSupply && CurrentIndiaKind == IndiaDocumentKind.TaxInvoice && SupplyKind != IndiaSupplyKind.Export;

    /// <summary>The document this invoice is issued as.</summary>
    public IndiaDocumentKind CurrentIndiaKind
    {
        get
        {
            var data = App.CompanyManager?.CompanyData;
            if (data == null || IndiaCompany.GstRegistration(data) is not { } registration)
                return IndiaDocumentKind.Invoice;
            if (IndiaCompany.IsComposition(registration))
                return IndiaDocumentKind.BillOfSupply;
            return _chosenKind ?? IndiaInvoices.DefaultKind(data, LineItems.Select(l => l.TaxCodeId), TaxRules);
        }
    }

    public IndiaKindOption? IndiaKind
    {
        get => IndiaKinds.FirstOrDefault(k => k.Kind == CurrentIndiaKind);
        set
        {
            if (value == null || _loadingIndia || value.Kind == CurrentIndiaKind)
                return;
            _chosenKind = value.Kind;
            OnIndiaChanged();
            OnPropertyChanged(nameof(InvoiceNumberDisplay));
            RegeneratePaper();
        }
    }

    private Customer? IndiaCustomer => SelectedCustomer?.Id is { Length: > 0 } id ? App.CompanyManager?.CompanyData?.GetCustomer(id) : null;

    private GstState CurrentPlace =>
        _chosenPlace ?? (_indiaHome == null ? IndiaInvoices.ExportPlace : IndiaInvoices.DefaultPlaceOfSupply(IndiaCustomer, ShipToAddress, _indiaHome));

    public PlaceOfSupplyOption? PlaceOfSupply
    {
        get => PlacesOfSupply.FirstOrDefault(p => p.State.Code == CurrentPlace.Code);
        set
        {
            if (value == null || _loadingIndia || value.State.Code == CurrentPlace.Code)
                return;
            _chosenPlace = value.State;
            ChooseTaxCodes();
            OnIndiaChanged();
            RegeneratePaper();
        }
    }

    public IndiaSupplyKind SupplyKind => _indiaHome == null ? IndiaSupplyKind.SameState : IndiaInvoices.SupplyKind(CurrentPlace, _indiaHome);

    public string PlaceOfSupplyNote => SupplyKind switch
    {
        IndiaSupplyKind.SameState => "Same state as you: CGST and SGST".Translate(),
        IndiaSupplyKind.OtherState => "Another state: IGST".Translate(),
        _ => HasLut ? "Export: no GST under your LUT".Translate() : "Export: no GST needs a LUT for this year. Add it in your GST registration.".Translate()
    };

    private bool HasLut =>
        App.CompanyManager?.CompanyData is { } data && IndiaCompany.GstRegistration(data) is { } registration
        && IndiaCompany.LutFor(registration, (ModalIssueDate ?? DateTimeOffset.Now).Date) != null;

    /// <summary>True when the customer pays the GST under reverse charge, so the total leaves it out.</summary>
    [ObservableProperty]
    private bool _customerPaysGst;

    partial void OnCustomerPaysGstChanged(bool value)
    {
        if (_loadingIndia)
            return;
        ChooseTaxCodes();
        OnIndiaChanged();
        RegeneratePaper();
    }

    protected override SupplyPlace? PlaceOfSupplyOverride => IsIndia ? IndiaInvoices.SupplyPlaceOf(CurrentPlace) : null;

    protected override TaxChoice ChoiceForLine(LineItemDisplayModel line, TaxChoice choice) =>
        IsIndia && CustomerPaysGst && SupplyKind != IndiaSupplyKind.Export
            ? choice with { CodeId = IndiaInvoices.CodeId(IndiaInvoices.ReverseChargeCodeId) }
            : choice;

    protected override void ApplyIndiaLineEdit(LineItemDisplayModel line, string field, string value)
    {
        var text = value.Trim();
        if (field == "hsn")
            line.HsnCode = text;
        else
            line.GstUnit = text.Length == 0 ? null : text.ToUpperInvariant();
    }

    #region Transport

    [ObservableProperty]
    private string _vehicleNumber = string.Empty;

    [ObservableProperty]
    private string _distanceKm = string.Empty;

    [ObservableProperty]
    private string _transporter = string.Empty;

    [ObservableProperty]
    private string _transportDocument = string.Empty;

    [ObservableProperty]
    private string _ewayBillNumber = string.Empty;

    [ObservableProperty]
    private string _portCode = string.Empty;

    [ObservableProperty]
    private string _shippingBillNumber = string.Empty;

    [ObservableProperty]
    private DateTimeOffset? _shippingBillDate;

    partial void OnVehicleNumberChanged(string value) => OnTransportTyped();
    partial void OnDistanceKmChanged(string value) => OnTransportTyped();
    partial void OnEwayBillNumberChanged(string value) => OnTransportTyped();
    partial void OnPortCodeChanged(string value) => OnTransportTyped();
    partial void OnShippingBillNumberChanged(string value) => OnTransportTyped();
    partial void OnShippingBillDateChanged(DateTimeOffset? value) => OnTransportTyped();

    private void OnTransportTyped()
    {
        if (_loadingIndia)
            return;
        OnPropertyChanged(nameof(EwayValidUntil));
        RegeneratePaper();
    }

    private EwayBillCheck? EwayCheck()
    {
        var data = App.CompanyManager?.CompanyData;
        if (!IsIndia || data == null || _indiaHome == null || TaxRules.For("IN")?.EwayBill is not { } rule)
            return null;
        var date = (ModalIssueDate ?? DateTimeOffset.Now).Date;
        // The limit is in rupees, so an invoice in another currency counts at the rate the app already has.
        var rate = MoneyFormat.IsRupees(SelectedCurrencyCode) ? 1m : InvoiceParticulars.CachedRate(SelectedCurrencyCode, "INR", date);
        if (rate is not { } inRupees)
            return null;
        var toRupees = inRupees * IndiaInvoices.AfterDiscount(Subtotal, DiscountAmount, DiscountIsPercent);
        var lines = LineItems.Select(l => (Line: new LineItem
        {
            Quantity = (l.Quantity ?? 0) * toRupees, UnitPrice = l.UnitPrice ?? 0, Discount = l.Discount * toRupees,
            TaxCodeId = l.TaxCodeId, HsnCode = l.HsnCode, GstRate = l.GstRate
        }, Product: l.LineProductId is { } id ? data.GetProduct(id) : null));
        // The limit follows where the goods travel, which is the ship-to state even when the buyer's state is the place of supply.
        var destination = GstStates.ForRegion(ShipToAddress?.State) ?? CurrentPlace;
        var chargesGst = CurrentIndiaKind == IndiaDocumentKind.TaxInvoice && SupplyKind != IndiaSupplyKind.Export && !(ShowsReverseCharge && CustomerPaysGst);
        return IndiaInvoices.EwayBill(lines, HasLineTaxCodes && PricesIncludeTax, chargesGst, _indiaHome, destination, rule);
    }

    public bool ShowsTransport => EwayCheck()?.HasGoods == true;

    public bool NeedsEwayBill => EwayCheck()?.Needed == true;

    public bool ShowsExportShipping => ShowsTransport && SupplyKind == IndiaSupplyKind.Export;

    public string TransportNote => EwayCheck() is { } check
        ? "No e-way bill needed: goods are {0}, under {1}.".TranslateFormat(IndiaRupees(check.GoodsValue), IndiaRupees(check.Limit))
        : string.Empty;

    /// <summary>The last day the e-way bill is valid, one day for each 200 km from the invoice date.</summary>
    public string EwayValidUntil
    {
        get
        {
            if (!int.TryParse(DistanceKm.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var km) || km <= 0
                || TaxRules.For("IN")?.EwayBill is not { } rule)
                return string.Empty;
            return rule.ValidUntil((ModalIssueDate ?? DateTimeOffset.Now).Date, km).ToString("dd-MM-yyyy", CultureInfo.InvariantCulture);
        }
    }

    private static string IndiaRupees(decimal amount) => "₹" + MoneyFormat.Number(Math.Round(amount, 0, MidpointRounding.AwayFromZero), "INR", 0);

    #endregion

    #region Ship to

    [ObservableProperty]
    private bool _shipToDifferentAddress;

    [ObservableProperty]
    private string _shipToStreet = string.Empty;

    [ObservableProperty]
    private string _shipToCity = string.Empty;

    [ObservableProperty]
    private PlaceOfSupplyOption? _shipToState;

    [ObservableProperty]
    private string _shipToPostalCode = string.Empty;

    partial void OnShipToDifferentAddressChanged(bool value) => OnShipToChanged();
    partial void OnShipToStreetChanged(string value) => OnShipToChanged(choose: false);
    partial void OnShipToCityChanged(string value) => OnShipToChanged(choose: false);
    partial void OnShipToStateChanged(PlaceOfSupplyOption? value) => OnShipToChanged();
    partial void OnShipToPostalCodeChanged(string value) => OnShipToChanged(choose: false);

    // A new ship-to state moves the place of supply, and so the tax, unless the owner picked the place.
    private void OnShipToChanged(bool choose = true)
    {
        if (_loadingIndia)
            return;
        if (choose && _chosenPlace == null)
            ChooseTaxCodes();
        OnIndiaChanged();
        RegeneratePaper();
    }

    private Address? ShipToAddress =>
        IsIndia && ShipToDifferentAddress
            ? new Address
            {
                Street = ShipToStreet.Trim(), City = ShipToCity.Trim(), State = ShipToState?.State.IsoCode ?? string.Empty,
                ZipCode = ShipToPostalCode.Trim(), Country = "India"
            }
            : null;

    #endregion

    #region Warnings

    /// <summary>The send error a bill of supply with taxed lines gets, or null.</summary>
    public string? IndiaKindError =>
        IsIndia && CurrentIndiaKind == IndiaDocumentKind.BillOfSupply && LineItems.Any(l => IndiaInvoices.ChargesGst(l.TaxCodeId))
            ? "A bill of supply can't charge GST. Set those lines to exempt or nil-rated, or choose Tax invoice.".Translate()
            : null;

    /// <summary>The card above the buttons when a consumer's sale of ₹50,000 or more has no address and state.</summary>
    public string? IndiaConsumerWarning
    {
        get
        {
            if (!IsIndia || IndiaCustomer is not { } customer || !MoneyFormat.IsRupees(SelectedCurrencyCode))
                return null;
            var taxable = LineItems.Sum(l => IndiaInvoices.Taxable(new LineItem { Quantity = l.Quantity ?? 0, UnitPrice = l.UnitPrice ?? 0, Discount = l.Discount },
                IndiaInvoices.RateInCode(l.TaxCodeId) ?? l.GstRate ?? 0m, HasLineTaxCodes && PricesIncludeTax));
            return IndiaInvoices.NeedsConsumerAddress(customer, taxable, SupplyKind)
                ? "This sale to a consumer is ₹50,000 or more, so the invoice must show the buyer's name, address and state.".Translate()
                : null;
        }
    }

    /// <summary>The first line with no HSN code on an invoice to a business, counted from 1, or null.</summary>
    public int? IndiaLineMissingHsn()
    {
        var data = App.CompanyManager?.CompanyData;
        if (!IsIndia || data == null || CurrentIndiaKind == IndiaDocumentKind.Invoice)
            return null;
        var lines = LineItems.Select(l => (new LineItem { HsnCode = l.HsnCode }, l.LineProductId is { } id ? data.GetProduct(id) : null)).ToList();
        return IndiaInvoices.LineMissingHsn(lines, IndiaInvoices.CustomerGstin(IndiaCustomer) != null);
    }

    private async Task<bool> ConfirmMissingHsnAsync(int line)
    {
        var dialog = App.ConfirmationDialog;
        if (dialog == null)
            return true;
        IsNestedModalOpen = true;
        try
        {
            var result = await dialog.ShowAsync(new ConfirmationDialogOptions
            {
                Title = "No HSN code".Translate(),
                Message = "Line {0} has no HSN code. GST invoices to businesses need one. Send anyway?".TranslateFormat(line),
                PrimaryButtonText = "Send anyway".Translate(),
                CancelButtonText = "Cancel".Translate()
            });
            return result == ConfirmationResult.Primary;
        }
        finally
        {
            IsNestedModalOpen = false;
        }
    }

    #endregion

    #region Start, load and save

    /// <summary>Sets the GST sections up for a new invoice: the company's state and registration, nothing picked yet.</summary>
    private void ResetIndia()
    {
        _loadingIndia = true;
        try
        {
            var data = App.CompanyManager?.CompanyData;
            _indiaHome = data != null && IndiaCompany.Is(data) ? IndiaInvoices.HomeState(data) : null;
            IsIndia = _indiaHome != null;
            _chosenKind = null;
            _chosenPlace = null;
            var registration = data == null ? null : IndiaCompany.GstRegistration(data);
            IndiaKinds = registration == null
                ? [new IndiaKindOption(IndiaDocumentKind.Invoice, "Invoice".Translate())]
                : IndiaCompany.IsComposition(registration)
                    ? [new IndiaKindOption(IndiaDocumentKind.BillOfSupply, "Bill of supply".Translate())]
                    : [new IndiaKindOption(IndiaDocumentKind.TaxInvoice, "Tax invoice".Translate()), new IndiaKindOption(IndiaDocumentKind.BillOfSupply, "Bill of supply".Translate())];
            CustomerPaysGst = false;
            VehicleNumber = DistanceKm = Transporter = TransportDocument = EwayBillNumber = PortCode = ShippingBillNumber = string.Empty;
            ShippingBillDate = null;
            ShipToDifferentAddress = false;
            ShipToStreet = ShipToCity = ShipToPostalCode = string.Empty;
            ShipToState = null;
        }
        finally
        {
            _loadingIndia = false;
        }
        OnIndiaChanged();
    }

    /// <summary>Fills the GST sections from a saved invoice.</summary>
    private void LoadIndiaFrom(Invoice invoice)
    {
        if (!IsIndia || invoice.India is not { } india)
            return;
        _loadingIndia = true;
        try
        {
            if (IndiaKinds.Any(k => k.Kind == india.Kind))
                _chosenKind = india.Kind;
            _chosenPlace = GstStates.ByCode(india.PlaceOfSupply);
            CustomerPaysGst = india.ReverseCharge;
            VehicleNumber = india.VehicleNumber ?? string.Empty;
            DistanceKm = india.DistanceKm?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
            Transporter = india.Transporter ?? string.Empty;
            TransportDocument = india.TransportDocument ?? string.Empty;
            EwayBillNumber = india.EwayBillNumber ?? string.Empty;
            PortCode = india.PortCode ?? string.Empty;
            ShippingBillNumber = india.ShippingBillNumber ?? string.Empty;
            ShippingBillDate = india.ShippingBillDate is { } billed ? new DateTimeOffset(billed) : null;
            if (india.ShipTo is { } shipTo)
            {
                ShipToDifferentAddress = true;
                ShipToStreet = shipTo.Street;
                ShipToCity = shipTo.City;
                ShipToState = ShipToStates.FirstOrDefault(s => s.State.IsoCode == GstStates.ForRegion(shipTo.State)?.IsoCode);
                ShipToPostalCode = shipTo.ZipCode;
            }
        }
        finally
        {
            _loadingIndia = false;
        }
        OnIndiaChanged();
    }

    /// <summary>What the invoice keeps of the GST sections, or null for any other company.</summary>
    private InvoiceIndia? IndiaToSave(decimal roundOff)
    {
        if (!IsIndia)
            return null;
        var export = SupplyKind == IndiaSupplyKind.Export;
        return new InvoiceIndia
        {
            Kind = CurrentIndiaKind,
            PlaceOfSupply = CurrentPlace.Code,
            ReverseCharge = ShowsReverseCharge && CustomerPaysGst,
            RoundOff = roundOff,
            VehicleNumber = Blank(VehicleNumber),
            DistanceKm = int.TryParse(DistanceKm.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var km) && km > 0 ? km : null,
            Transporter = Blank(Transporter),
            TransportDocument = Blank(TransportDocument),
            EwayBillNumber = Blank(EwayBillNumber),
            PortCode = export ? Blank(PortCode) : null,
            ShippingBillNumber = export ? Blank(ShippingBillNumber) : null,
            ShippingBillDate = export ? ShippingBillDate?.Date : null,
            ShipTo = ShipToAddress,
            Tcs = IndiaTcs() is { Count: > 0 } tcs ? tcs : null
        };
    }

    /// <summary>The TCS each kind of goods on the lines collects, worked out again as the owner types.</summary>
    private List<InvoiceTcs> IndiaTcs()
    {
        var data = App.CompanyManager?.CompanyData;
        if (!IsIndia || data == null || !SalesTcs.Collects(data))
            return [];
        var lines = LineItems.Select(l => (Line: new LineItem
        {
            ProductId = l.LineProductId, Quantity = l.Quantity ?? 0, UnitPrice = l.UnitPrice ?? 0, Discount = l.Discount,
            TaxCodeId = l.TaxCodeId, HsnCode = l.HsnCode, GstRate = l.GstRate
        }, Product: l.LineProductId is { } id ? data.GetProduct(id) : null)).ToList();
        var marks = SalesTcs.Marks(data, IndiaCustomer, lines, SelectedCurrencyCode, CurrentIndiaKind);
        return SalesTcs.Rows(lines.Select(l => l.Line).ToList(), marks, HasLineTaxCodes && PricesIncludeTax);
    }

    private static string? Blank(string text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    /// <summary>The document kind the next number is taken for, or null for a company that doesn't number by kind.</summary>
    private IndiaDocumentKind? IndiaNumberKind => IsIndia ? CurrentIndiaKind : null;

    // An Indian total is rounded to whole rupees when the template says so, and what is saved is what the customer pays.
    private bool RoundsToRupees => IsIndia && MoneyFormat.IsRupees(SelectedCurrencyCode) && SelectedTemplate?.RoundToWholeRupees != false
                                   && DiscountAmount == 0 && CustomFeeAmount == 0 && ShippingAmount == 0 && SecurityDeposit == 0;

    private decimal WithRoundOff(decimal total) => RoundsToRupees ? Math.Round(total, 0, MidpointRounding.AwayFromZero) : total;

    /// <summary>Keeps the GST sections on the invoice, and gives a draft switched to the other document a number from that document's series.</summary>
    private void ApplyIndiaTo(Invoice invoice, decimal exactTotal)
    {
        invoice.India = IndiaToSave(invoice.Total - exactTotal);
        if (invoice.India == null || invoice.Status != Core.Enums.InvoiceStatus.Draft || !MovesSeries(invoice)
            || App.CompanyManager?.CompanyData is not { } data)
            return;
        // A draft was never issued, so its old number goes back and the other series' next is taken.
        var numbering = new DocumentNumbering(data);
        numbering.Release(invoice.Series!);
        var claimed = numbering.Claim(CurrentIndiaKind, invoice.IssueDate);
        // The record ID is the number too, so it moves with it or the old number would stay taken.
        if (invoice.Id == invoice.InvoiceNumber)
            DocumentNumbering.ChangeDraftId(data, invoice, claimed.Number);
        invoice.InvoiceNumber = claimed.Number;
        invoice.Series = claimed.Series;
    }

    private bool MovesSeries(Invoice invoice) =>
        IsIndia && invoice.Series != null && invoice.Series.Kind != DocumentNumbering.SeriesOf(CurrentIndiaKind);

    /// <summary>Tells the sidebar and the warnings that something the GST sections show has changed.</summary>
    private void OnIndiaChanged()
    {
        OnPropertyChanged(nameof(CanChooseIndiaKind));
        OnPropertyChanged(nameof(IndiaKind));
        OnPropertyChanged(nameof(CurrentIndiaKind));
        OnPropertyChanged(nameof(PlaceOfSupply));
        OnPropertyChanged(nameof(SupplyKind));
        OnPropertyChanged(nameof(PlaceOfSupplyNote));
        OnPropertyChanged(nameof(ShowsPlaceOfSupply));
        OnPropertyChanged(nameof(ShowsReverseCharge));
        OnPropertyChanged(nameof(InvoiceNumberDisplay));
        OnIndiaFiguresChanged();
    }

    /// <summary>Tells the transport section and the warnings that the lines' figures changed.</summary>
    private void OnIndiaFiguresChanged()
    {
        if (!IsIndia)
            return;
        OnPropertyChanged(nameof(ShowsTransport));
        OnPropertyChanged(nameof(NeedsEwayBill));
        OnPropertyChanged(nameof(ShowsExportShipping));
        OnPropertyChanged(nameof(TransportNote));
        OnPropertyChanged(nameof(EwayValidUntil));
        OnPropertyChanged(nameof(IndiaKindError));
        OnPropertyChanged(nameof(IndiaConsumerWarning));
    }

    partial void OnIndiaKindsChanged(IReadOnlyList<IndiaKindOption> value) => OnPropertyChanged(nameof(CanChooseIndiaKind));

    #endregion
}
