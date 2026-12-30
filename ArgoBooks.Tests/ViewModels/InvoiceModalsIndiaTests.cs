using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.India;
using ArgoBooks.Tests.Services.India;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>The invoice editor's GST sections (S7) for Deshmukh Home Furnishings, with the design's section 3 figures.</summary>
public class InvoiceModalsIndiaTests : ModalViewModelTestBase
{
    private CompanyData Books { get; }

    public InvoiceModalsIndiaTests()
    {
        Books = IndiaSampleBooks.Books();
        Books.Customers.Add(new Customer { Id = "CUS-WALKIN", Name = "Anil Kulkarni" });
        App.SetCompanyManagerForTesting(CompanyManager.CreateForTesting(Books));
        Books.Settings.Localization.DateFormat = "DD/MM/YYYY";
    }

    private static InvoiceModalsViewModel Editor(string customerId)
    {
        var vm = new InvoiceModalsViewModel();
        vm.OpenCreateModal();
        vm.ModalIssueDate = new DateTimeOffset(IndiaSampleBooks.InvoiceDate);
        vm.SelectedCustomer = vm.CustomerOptions.First(c => c.Id == customerId);
        return vm;
    }

    private static void Add(InvoiceModalsViewModel vm, string productId, decimal quantity, decimal? price = null)
    {
        var index = vm.LineItems.Count - 1;
        if (vm.LineItems[index].SelectedProduct != null)
        {
            vm.AddLineFromPaper();
            index++;
        }
        // The quantity and price go in first, because picking the product is what draws the paper again.
        vm.LineItems[index].Quantity = quantity;
        if (price != null)
            vm.LineItems[index].UnitPrice = price;
        vm.SelectProductForLine(index, productId);
    }

    /// <summary>Café Mocha's order: 6 bar stools, 2 pendant lamps and the fitting at ₹2,600.</summary>
    private static InvoiceModalsViewModel CafeMocha()
    {
        var vm = Editor(IndiaSampleBooks.Cafe);
        Add(vm, IndiaSampleBooks.Stool, 6);
        Add(vm, IndiaSampleBooks.Lamp, 2);
        Add(vm, IndiaSampleBooks.Fitting, 1, 2_600m);
        return vm;
    }

    /// <summary>Ravi Menon's order in Bengaluru: 2 dining tables, 6 chairs and the fitting at ₹5,600, priced before GST.</summary>
    private static InvoiceModalsViewModel RaviMenon()
    {
        var vm = Editor(IndiaSampleBooks.Ravi);
        vm.PricesIncludeTax = false;
        Add(vm, IndiaSampleBooks.Table, 2);
        Add(vm, IndiaSampleBooks.Chair, 6);
        Add(vm, IndiaSampleBooks.Fitting, 1, 5_600m);
        return vm;
    }

    [Fact]
    public void ARegularCompany_ChoosesBetweenTaxInvoiceAndBillOfSupply()
    {
        var vm = Editor(IndiaSampleBooks.Cafe);

        Assert.True(vm.IsIndia);
        Assert.Equal([IndiaDocumentKind.TaxInvoice, IndiaDocumentKind.BillOfSupply], vm.IndiaKinds.Select(k => k.Kind));
        Assert.True(vm.CanChooseIndiaKind);
        Assert.Equal(IndiaDocumentKind.TaxInvoice, vm.IndiaKind!.Kind);
        Assert.Equal("INV/26-27/0001", vm.InvoiceNumberDisplay);
    }

    [Fact]
    public void ACompositionDealer_OnlyIssuesABillOfSupply()
    {
        App.SetCompanyManagerForTesting(CompanyManager.CreateForTesting(IndiaSampleBooks.Books(filingMethod: IndiaCompany.CompositionMethodId)));
        var vm = Editor(IndiaSampleBooks.Cafe);

        Assert.Equal(IndiaDocumentKind.BillOfSupply, Assert.Single(vm.IndiaKinds).Kind);
        Assert.False(vm.CanChooseIndiaKind);
        Assert.Equal("BOS/26-27/0001", vm.InvoiceNumberDisplay);
    }

    [Fact]
    public void ACompanyWithoutGst_IssuesAPlainInvoiceWithNoPlaceOfSupply()
    {
        App.SetCompanyManagerForTesting(CompanyManager.CreateForTesting(IndiaSampleBooks.Books(registered: false)));
        var vm = Editor(IndiaSampleBooks.Cafe);

        Assert.True(vm.IsIndia);
        Assert.Equal(IndiaDocumentKind.Invoice, Assert.Single(vm.IndiaKinds).Kind);
        Assert.False(vm.ShowsPlaceOfSupply);
        Assert.False(vm.ShowsReverseCharge);
    }

    [Fact]
    public void ACompanyOutsideIndia_GetsNoGstSections()
    {
        var vm = new InvoiceModalsViewModel();
        vm.OpenCreateModal();
        App.SetCompanyManagerForTesting(CompanyManager.CreateForTesting(Company));
        vm.OpenCreateModal();

        Assert.False(vm.IsIndia);
        Assert.False(vm.ShowsPlaceOfSupply);
    }

    [Fact]
    public void CafeMocha_IsSameStateWithCgstAndSgst_AndNeedsNoEwayBill()
    {
        var vm = CafeMocha();

        Assert.Equal("27", vm.PlaceOfSupply!.State.Code);
        Assert.Equal(IndiaSupplyKind.SameState, vm.SupplyKind);
        Assert.Equal("Same state as you: CGST and SGST", vm.PlaceOfSupplyNote);
        Assert.All(vm.LineItems, l => Assert.Equal("IN:cgst-sgst-18", l.TaxCodeId));
        Assert.Equal(42_480m, vm.Total);
        Assert.True(vm.ShowsTransport);
        Assert.False(vm.NeedsEwayBill);
        Assert.Equal("No e-way bill needed: goods are ₹39,412, under ₹1,00,000.", vm.TransportNote);
        Assert.Null(vm.IndiaConsumerWarning);
    }

    [Fact]
    public void AWholeInvoiceDiscount_ComesOffTheGoodsTheEwayBillCounts()
    {
        var vm = CafeMocha();

        vm.DiscountIsPercent = true;
        vm.DiscountAmount = 50;

        Assert.Equal("No e-way bill needed: goods are ₹19,706, under ₹1,00,000.", vm.TransportNote);
    }

    [Fact]
    public void RaviMenon_IsAnotherStateWithIgst_AndNeedsAnEwayBill()
    {
        var vm = RaviMenon();

        Assert.Equal("29", vm.PlaceOfSupply!.State.Code);
        Assert.Equal("Another state: IGST", vm.PlaceOfSupplyNote);
        Assert.All(vm.LineItems, l => Assert.Equal("IN:igst-18", l.TaxCodeId));
        Assert.Equal(1_41_600m, vm.Total);
        Assert.True(vm.NeedsEwayBill);
    }

    [Fact]
    public void TheEwayBill_IsValidOneDayForEach200KmFromTheInvoiceDate()
    {
        var vm = RaviMenon();
        vm.ModalIssueDate = new DateTimeOffset(new DateTime(2026, 12, 26));

        vm.DistanceKm = "840";

        Assert.Equal("31/12/2026", vm.EwayValidUntil);
    }

    [Fact]
    public void ChoosingAnotherPlaceOfSupply_RecodesTheLinesToIgst()
    {
        var vm = CafeMocha();

        vm.PlaceOfSupply = vm.PlacesOfSupply.First(p => p.State.Code == "29");

        Assert.All(vm.LineItems, l => Assert.Equal("IN:igst-18", l.TaxCodeId));
        Assert.Equal(42_480m, vm.Total);
    }

    [Fact]
    public void AnExportUnderTheLut_ChargesNoGst()
    {
        var vm = CafeMocha();

        vm.PlaceOfSupply = vm.PlacesOfSupply.Single(p => p.State.Code == GstStates.OtherCountryCode);

        Assert.Equal(IndiaSupplyKind.Export, vm.SupplyKind);
        Assert.Equal("Export: no GST under your LUT", vm.PlaceOfSupplyNote);
        Assert.All(vm.LineItems, l => Assert.Equal("IN:export", l.TaxCodeId));
        Assert.Equal(36_000m, vm.Total);
        Assert.False(vm.ShowsReverseCharge);
        Assert.True(vm.ShowsExportShipping);
    }

    [Fact]
    public void ShippingAConsumersGoodsToAnotherState_MovesThePlaceOfSupply()
    {
        var vm = RaviMenon();

        vm.ShipToDifferentAddress = true;
        vm.ShipToState = vm.ShipToStates.First(s => s.State.Code == "27");

        Assert.Equal("27", vm.PlaceOfSupply!.State.Code);
        Assert.All(vm.LineItems, l => Assert.Equal("IN:cgst-sgst-18", l.TaxCodeId));
    }

    /// <summary>Goods sent elsewhere on a registered buyer's instruction are supplied where the buyer is registered.</summary>
    [Fact]
    public void ShippingARegisteredBuyersGoodsToAnotherState_KeepsTheBuyersState()
    {
        var vm = CafeMocha();

        vm.ShipToDifferentAddress = true;
        vm.ShipToState = vm.ShipToStates.First(s => s.State.Code == "30");

        Assert.Equal("27", vm.PlaceOfSupply!.State.Code);
        Assert.All(vm.LineItems, l => Assert.Equal("IN:cgst-sgst-18", l.TaxCodeId));
        Assert.Equal("No e-way bill needed: goods are ₹39,412, under ₹50,000.", vm.TransportNote);
    }

    [Fact]
    public void TheCustomerPayingTheGst_CodesTheLinesReverseCharge()
    {
        var vm = CafeMocha();
        Assert.True(vm.ShowsReverseCharge);

        vm.CustomerPaysGst = true;

        Assert.All(vm.LineItems, l => Assert.Equal("IN:reverse-charge-sale", l.TaxCodeId));
        Assert.Equal(36_000m, vm.Total);
    }

    [Fact]
    public void ABillOfSupplyWithTaxedLines_CannotBeSent()
    {
        var vm = CafeMocha();
        Assert.Null(vm.IndiaKindError);

        vm.IndiaKind = vm.IndiaKinds.Single(k => k.Kind == IndiaDocumentKind.BillOfSupply);

        Assert.Equal("A bill of supply can't charge GST. Set those lines to exempt or nil-rated, or choose Tax invoice.", vm.IndiaKindError);
        Assert.Equal("BOS/26-27/0001", vm.InvoiceNumberDisplay);
    }

    [Fact]
    public void ALineWithItsHsnCleared_IsMissingItsHsnOnAnInvoiceToABusiness()
    {
        var vm = CafeMocha();
        Assert.Null(vm.IndiaLineMissingHsn());

        vm.ApplyPaperEdit("hsn", 1, " ");

        Assert.Equal(2, vm.IndiaLineMissingHsn());
    }

    [Fact]
    public void TypingAnHsnAndUnitOnThePaper_KeepsThemOnTheLine()
    {
        var vm = CafeMocha();

        vm.ApplyPaperEdit("hsn", 0, " 940171 ");
        vm.ApplyPaperEdit("gstUnit", 0, "pcs");

        Assert.Equal(("940171", "PCS"), (vm.LineItems[0].HsnCode, vm.LineItems[0].GstUnit));
    }

    [Fact]
    public void AConsumersSaleOf50000OrMore_WithNoAddress_Warns()
    {
        var vm = Editor("CUS-WALKIN");
        Add(vm, IndiaSampleBooks.Table, 1);
        Assert.Null(vm.IndiaConsumerWarning);

        Add(vm, IndiaSampleBooks.Table, 1);

        Assert.Equal("This sale to a consumer is ₹50,000 or more, so the invoice must show the buyer's name, address and state.", vm.IndiaConsumerWarning);
    }

    [Fact]
    public void ATotalWithPaise_IsRoundedToWholeRupees()
    {
        var vm = Editor(IndiaSampleBooks.Cafe);
        Add(vm, IndiaSampleBooks.Curtain, 1);

        Assert.Equal("IN:cgst-sgst-5", vm.LineItems[0].TaxCodeId);
        Assert.Equal(1_523m, vm.Total);
    }

    [Fact]
    public void ATemplateThatDoesNotRound_KeepsThePaise()
    {
        var vm = Editor(IndiaSampleBooks.Cafe);
        vm.SelectedTemplate!.RoundToWholeRupees = false;
        Add(vm, IndiaSampleBooks.Curtain, 1);

        Assert.Equal(1_522.50m, vm.Total);
    }

    [Fact]
    public void ThePaper_IsTheIndianTaxInvoice()
    {
        var vm = CafeMocha();

        Assert.Contains("TAX INVOICE", vm.PreviewHtml);
        Assert.Contains("Maharashtra (27)", vm.PreviewHtml);
        Assert.Contains("data-field=\"hsn\"", vm.PreviewHtml);
        Assert.Contains("<span data-india-out=\"total\">₹42,480.00</span>", vm.PreviewHtml);
    }

    [Fact]
    public async Task SavingADraft_KeepsTheGstSectionsAndTheLinesHsn()
    {
        var vm = RaviMenon();
        vm.ApplyPaperEdit("hsn", 2, "998719");
        vm.VehicleNumber = "MH12AB1234";
        vm.DistanceKm = "840";

        await vm.SaveAsDraftCommand.ExecuteAsync(null);

        var invoice = Assert.Single(Books.Invoices);
        Assert.Equal("INV/26-27/0001", invoice.InvoiceNumber);
        Assert.Equal(1_41_600m, invoice.Total);
        var india = invoice.India!;
        Assert.Equal((IndiaDocumentKind.TaxInvoice, "29", false, 0m), (india.Kind, india.PlaceOfSupply, india.ReverseCharge, india.RoundOff));
        Assert.Equal(("MH12AB1234", 840), (india.VehicleNumber, india.DistanceKm));
        Assert.Equal(["9403", "9401", "998719"], invoice.LineItems.Select(l => l.HsnCode));
        Assert.All(invoice.LineItems, l => Assert.Equal(18m, l.GstRate));
    }

    [Fact]
    public async Task ARoundedDraft_RecordsItsRoundOff()
    {
        var vm = Editor(IndiaSampleBooks.Cafe);
        Add(vm, IndiaSampleBooks.Curtain, 1);

        await vm.SaveAsDraftCommand.ExecuteAsync(null);

        var invoice = Assert.Single(Books.Invoices);
        Assert.Equal((1_523m, 0.50m), (invoice.Total, invoice.India!.RoundOff));
    }

    [Fact]
    public async Task ContinuingADraft_RestoresThePlaceOfSupplyAndShipTo()
    {
        var vm = CafeMocha();
        vm.PlaceOfSupply = vm.PlacesOfSupply.First(p => p.State.Code == "29");
        vm.ShipToDifferentAddress = true;
        vm.ShipToStreet = "No. 42, 8th Cross, Indiranagar";
        vm.ShipToCity = "Bengaluru";
        vm.ShipToState = vm.ShipToStates.First(s => s.State.Code == "29");
        vm.ShipToPostalCode = "560038";
        await vm.SaveAsDraftCommand.ExecuteAsync(null);
        var saved = Assert.Single(Books.Invoices);

        var again = new InvoiceModalsViewModel();
        again.ContinueDraftInvoice(new InvoiceDisplayItem { Id = saved.Id });

        Assert.Equal("29", again.PlaceOfSupply!.State.Code);
        Assert.True(again.ShipToDifferentAddress);
        Assert.Equal(("Bengaluru", "29", "560038"), (again.ShipToCity, again.ShipToState!.State.Code, again.ShipToPostalCode));
        Assert.All(again.LineItems, l => Assert.Equal("IN:igst-18", l.TaxCodeId));
        Assert.False(again.HasEditModalChanges);
    }

    [Fact]
    public async Task ADraftSwitchedToABillOfSupply_TakesItsNumberFromThatSeries()
    {
        var vm = Editor(IndiaSampleBooks.Cafe);
        Add(vm, IndiaSampleBooks.Curtain, 1);
        await vm.SaveAsDraftCommand.ExecuteAsync(null);
        var saved = Assert.Single(Books.Invoices);
        Assert.Equal("INV/26-27/0001", saved.InvoiceNumber);

        var again = new InvoiceModalsViewModel();
        again.ContinueDraftInvoice(new InvoiceDisplayItem { Id = saved.Id });
        again.SelectTaxCodeForLine(0, "IN:exempt");
        again.IndiaKind = again.IndiaKinds.Single(k => k.Kind == IndiaDocumentKind.BillOfSupply);
        Assert.Equal("BOS/26-27/0001", again.InvoiceNumberDisplay);
        await again.SaveAsDraftCommand.ExecuteAsync(null);

        var draft = Assert.Single(Books.Invoices);
        Assert.Equal(("BOS/26-27/0001", IndiaDocumentKind.BillOfSupply), (draft.InvoiceNumber, draft.India!.Kind));
        Assert.Equal("BOS/26-27/0001", draft.Id);
        Assert.Equal("INV/26-27/0001", Editor(IndiaSampleBooks.Cafe).InvoiceNumberDisplay);
    }

    [Fact]
    public async Task ADraftSwitchedBackAndForth_LeavesNoGapInEitherSeries()
    {
        var vm = Editor(IndiaSampleBooks.Cafe);
        Add(vm, IndiaSampleBooks.Curtain, 1);
        await vm.SaveAsDraftCommand.ExecuteAsync(null);
        var id = Assert.Single(Books.Invoices).Id;

        var second = new InvoiceModalsViewModel();
        second.ContinueDraftInvoice(new InvoiceDisplayItem { Id = id });
        second.SelectTaxCodeForLine(0, "IN:exempt");
        second.IndiaKind = second.IndiaKinds.Single(k => k.Kind == IndiaDocumentKind.BillOfSupply);
        await second.SaveAsDraftCommand.ExecuteAsync(null);

        var third = new InvoiceModalsViewModel();
        third.ContinueDraftInvoice(new InvoiceDisplayItem { Id = "BOS/26-27/0001" });
        third.SelectTaxCodeForLine(0, "IN:cgst-sgst-5");
        third.IndiaKind = third.IndiaKinds.Single(k => k.Kind == IndiaDocumentKind.TaxInvoice);
        await third.SaveAsDraftCommand.ExecuteAsync(null);

        var draft = Assert.Single(Books.Invoices);
        Assert.Equal(("INV/26-27/0001", "INV/26-27/0001"), (draft.Id, draft.InvoiceNumber));
        var next = Editor(IndiaSampleBooks.Cafe);
        Add(next, IndiaSampleBooks.Curtain, 1);
        next.SelectTaxCodeForLine(0, "IN:exempt");
        next.IndiaKind = next.IndiaKinds.Single(k => k.Kind == IndiaDocumentKind.BillOfSupply);
        Assert.Equal("BOS/26-27/0001", next.InvoiceNumberDisplay);
    }

    [Fact]
    public async Task UndoingANewDraft_GivesItsNumberBack_AndRedoTakesItAgain()
    {
        var vm = Editor(IndiaSampleBooks.Cafe);
        Add(vm, IndiaSampleBooks.Curtain, 1);
        await vm.SaveAsDraftCommand.ExecuteAsync(null);

        Undo();

        Assert.Empty(Books.Invoices);
        Assert.Equal("INV/26-27/0001", Editor(IndiaSampleBooks.Cafe).InvoiceNumberDisplay);
        Redo();
        Assert.Equal("INV/26-27/0001", Assert.Single(Books.Invoices).InvoiceNumber);
        Assert.Equal("INV/26-27/0002", Editor(IndiaSampleBooks.Cafe).InvoiceNumberDisplay);
    }

    [Fact]
    public async Task RedoingADraft_WhoseNumberAnotherInvoiceTookSince_IsRefused()
    {
        var vm = Editor(IndiaSampleBooks.Cafe);
        Add(vm, IndiaSampleBooks.Curtain, 1);
        await vm.SaveAsDraftCommand.ExecuteAsync(null);
        Undo();
        // A sent invoice records no undo step of its own, so the redo is still there after it takes the number.
        var claimed = new DocumentNumbering(Books).Claim(IndiaDocumentKind.TaxInvoice, IndiaSampleBooks.InvoiceDate);
        Books.Invoices.Add(new Invoice
        {
            Id = claimed.Number, InvoiceNumber = claimed.Number, Series = claimed.Series, CustomerId = IndiaSampleBooks.Cafe,
            IssueDate = IndiaSampleBooks.InvoiceDate, Status = InvoiceStatus.Sent
        });

        Redo();

        Assert.Equal(InvoiceStatus.Sent, Assert.Single(Books.Invoices).Status);
    }

    [Fact]
    public async Task UndoingTheSwitch_PutsTheDraftBackUnderItsOldNumber()
    {
        var vm = Editor(IndiaSampleBooks.Cafe);
        Add(vm, IndiaSampleBooks.Curtain, 1);
        await vm.SaveAsDraftCommand.ExecuteAsync(null);
        var id = Assert.Single(Books.Invoices).Id;

        var again = new InvoiceModalsViewModel();
        again.ContinueDraftInvoice(new InvoiceDisplayItem { Id = id });
        again.SelectTaxCodeForLine(0, "IN:exempt");
        again.IndiaKind = again.IndiaKinds.Single(k => k.Kind == IndiaDocumentKind.BillOfSupply);
        await again.SaveAsDraftCommand.ExecuteAsync(null);
        Undo();

        var draft = Assert.Single(Books.Invoices);
        Assert.Equal(("INV/26-27/0001", "INV/26-27/0001"), (draft.Id, draft.InvoiceNumber));
    }
}
