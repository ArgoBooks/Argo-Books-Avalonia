using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.India;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.India;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Tests.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services.India;

/// <summary>Reverse-charge purchases of the sample shop in Pune: December's rent of ₹45,000 from Suresh Bhosale and legal fees of ₹15,000 from Adv. Kiran Pawar.</summary>
public class ReverseChargePurchasesTests
{
    private static readonly DateTime RentDate = new(2026, 12, 1);
    private static readonly DateTime LegalDate = new(2026, 12, 15);
    private const string Gstin = "27AKXPD4821M1Z6";

    private static CompanyData Shop(string filingMethod = "regular")
    {
        var data = new CompanyData();
        data.Settings.Company.Country = "India";
        data.Settings.Company.ProvinceState = "MH";
        data.Settings.Localization.Currency = "INR";
        data.Settings.Company.SalesTaxRegistrations.Add(new TaxRegistration
        {
            Id = "REG-1", Country = "IN", AgencyId = DocumentNumbering.GstAgencyId, IsHome = true,
            Number = Gstin, FilingMethodId = filingMethod, YearStartMonth = 4, Frequency = SalesTaxFrequency.Monthly
        });
        var numbering = DocumentNumbering.For(data)!;
        numbering.SetNextNumber(IndiaDocumentKind.SelfInvoice, RentDate, 10);
        numbering.SetNextNumber(IndiaDocumentKind.PaymentVoucher, RentDate, 10);
        return data;
    }

    private static Supplier AddSupplier(CompanyData data, string name, string state, ReverseChargeSupply? supply,
        GstStatus status = GstStatus.Unregistered, string? gstin = null)
    {
        var supplier = new Supplier
        {
            Id = "SUP-" + (data.Suppliers.Count + 1),
            Name = name,
            Address = new Address { City = "Pune", State = state, Country = "India" },
            India = new SupplierIndia { GstStatus = status, Gstin = gstin, ReverseCharge = supply, Pan = "ALQPB3306H" }
        };
        data.Suppliers.Add(supplier);
        return supplier;
    }

    private static SalesTaxRulesService Rules => SalesTaxTestRules.Service("IN");

    private static TaxChoice Choose(CompanyData data, Supplier supplier, DateTime date) =>
        new TaxCodeChooser(data, new TaxCodeCatalog(data, Rules), Rules).ForPurchase(new PurchaseContext(date, supplier.Id, null, null, true));

    /// <summary>A purchase from the supplier, taxed with the code the chooser picks, as the expense form saves it.</summary>
    private static Expense Purchase(CompanyData data, Supplier supplier, DateTime date, decimal amount, string description, bool paid = true)
    {
        var choice = Choose(data, supplier, date);
        var code = new TaxCodeCatalog(data, Rules).Resolve(choice.CodeId, date)!;
        var parts = TaxPartMath.Compute(code, amount, false);
        var expense = new Expense
        {
            Id = "PUR-" + (data.Expenses.Count + 1),
            Date = date,
            SupplierId = supplier.Id,
            Description = description,
            LineItems = [new LineItem { Description = description, Quantity = 1, UnitPrice = amount }],
            Amount = amount,
            TaxCodeId = choice.CodeId,
            TaxParts = parts,
            TaxAmount = TaxPartMath.Tax(parts),
            Total = amount + TaxPartMath.Tax(parts),
            SupplyPlace = choice.Place,
            PaymentMethod = PaymentMethod.BankTransfer,
            OriginalCurrency = "INR",
            DueDate = paid ? null : date.AddDays(30)
        };
        data.Expenses.Add(expense);
        ReverseChargePurchases.Issue(data, expense);
        return expense;
    }

    [Fact(DisplayName = "N 13/2017-CT(R) entry 5AB: shop rent from an unregistered landlord in the shop's State takes reverse-charge CGST + SGST")]
    public void ShopRent_FromAnUnregisteredLandlord_TakesTheReverseChargeCode()
    {
        var data = Shop();
        var landlord = AddSupplier(data, "Suresh Bhosale", "MH", ReverseChargeSupply.ShopRent);

        var choice = Choose(data, landlord, RentDate);

        Assert.Equal("IN:reverse-charge-cgst-sgst", choice.CodeId);
        Assert.Equal("MH", choice.Place.Region);
    }

    [Fact(DisplayName = "IGST Act s.12(3): rent is taxed where the shop is, so a landlord living in another State still gives CGST + SGST")]
    public void ShopRent_FromALandlordInAnotherState_IsTaxedWhereTheShopIs()
    {
        var data = Shop();
        var landlord = AddSupplier(data, "Suresh Bhosale", "GJ", ReverseChargeSupply.ShopRent);

        Assert.Equal("IN:reverse-charge-cgst-sgst", Choose(data, landlord, RentDate).CodeId);
    }

    [Theory(DisplayName = "N 13/2017-CT(R) entry 2: an advocate's services take reverse-charge CGST + SGST within the State, IGST from another")]
    [InlineData("MH", "IN:reverse-charge-cgst-sgst")]
    [InlineData("KA", "IN:reverse-charge-igst")]
    public void LegalServices_TakeTheReverseChargeCodeForTheirState(string state, string expected)
    {
        var data = Shop();
        var advocate = AddSupplier(data, "Adv. Kiran Pawar", state, ReverseChargeSupply.LegalServices);

        Assert.Equal(expected, Choose(data, advocate, LegalDate).CodeId);
    }

    [Theory(DisplayName = "N 11/2017-CT(R) S.No. 9(iii) as amended by N 15/2025-CT(R): a goods transport agency's freight of ₹20,000 under reverse charge takes 5%, ₹500 CGST + ₹500 SGST or ₹1,000 IGST")]
    [InlineData("MH", "IN:reverse-charge-gta-cgst-sgst", new[] { 500, 500 })]
    [InlineData("KA", "IN:reverse-charge-gta-igst", new[] { 1_000 })]
    public void GoodsTransport_TakesFivePercent(string state, string expected, int[] parts)
    {
        var data = Shop();
        var transporter = AddSupplier(data, "Shivneri Roadways", state, ReverseChargeSupply.GoodsTransport);

        Assert.Equal(expected, Choose(data, transporter, LegalDate).CodeId);
        var freight = Purchase(data, transporter, LegalDate, 20_000m, "Freight, Pune to Nashik");
        Assert.Equal(parts.Select(p => (decimal)p), ReverseChargePurchases.GstParts(freight).Select(p => p.Amount));
    }

    [Fact(DisplayName = "N 07/2025-CT(R): since 16 January 2025 a composition dealer pays no GST on rent from an unregistered landlord")]
    public void ShopRent_ToACompositionDealer_IsNotReverseCharge()
    {
        var data = Shop("composition");
        var landlord = AddSupplier(data, "Suresh Bhosale", "MH", ReverseChargeSupply.ShopRent);

        Assert.Null(ReverseChargePurchases.SupplyFor(data, landlord));
        Assert.DoesNotContain("reverse-charge", Choose(data, landlord, RentDate).CodeId);
    }

    [Fact(DisplayName = "N 13/2017-CT(R) entry 5AB: a registered landlord charges GST on shop rent itself")]
    public void ShopRent_FromARegisteredLandlord_IsNotReverseCharge()
    {
        var data = Shop();
        var landlord = AddSupplier(data, "Pawar Estates", "MH", ReverseChargeSupply.ShopRent, GstStatus.Registered, "27AAJFP1234K1Z5");

        Assert.Null(ReverseChargePurchases.SupplyFor(data, landlord));
        Assert.DoesNotContain("reverse-charge", Choose(data, landlord, RentDate).CodeId);
    }

    [Fact(DisplayName = "Design section 3: December's rent of ₹45,000 gets SI/26-27/0010 and PV/26-27/0010, with ₹4,050 CGST and ₹4,050 SGST paid by the shop")]
    public void DecembersRent_GetsItsSelfInvoiceAndPaymentVoucher()
    {
        var data = Shop();
        var landlord = AddSupplier(data, "Suresh Bhosale", "MH", ReverseChargeSupply.ShopRent);

        var rent = Purchase(data, landlord, RentDate, 45_000m, "Shop rent, December 2026");

        Assert.Equal("SI/26-27/0010", rent.Gst?.SelfInvoice?.Number);
        Assert.Equal("PV/26-27/0010", rent.Gst?.PaymentVoucher?.Number);
        Assert.Equal(RentDate, rent.Gst!.SelfInvoice!.Date);
        Assert.Equal(new[] { 4_050m, 4_050m }, ReverseChargePurchases.GstParts(rent).Select(p => p.Amount));
        Assert.Equal(45_000m, ReverseChargePurchases.Taxable(rent));
        Assert.Equal(0m, rent.TaxAmount);
        Assert.Equal(45_000m, rent.Total);
    }

    [Fact(DisplayName = "Design section 3: the legal fees of ₹15,000 take the next numbers, 0011, with ₹1,350 CGST and ₹1,350 SGST, and ₹5,400 of each for the month")]
    public void LegalFees_TakeTheNextNumbers()
    {
        var data = Shop();
        var rent = Purchase(data, AddSupplier(data, "Suresh Bhosale", "MH", ReverseChargeSupply.ShopRent), RentDate, 45_000m, "Shop rent, December 2026");

        var legal = Purchase(data, AddSupplier(data, "Adv. Kiran Pawar", "MH", ReverseChargeSupply.LegalServices), LegalDate, 15_000m, "Legal fees");

        Assert.Equal("SI/26-27/0011", legal.Gst?.SelfInvoice?.Number);
        Assert.Equal("PV/26-27/0011", legal.Gst?.PaymentVoucher?.Number);
        Assert.Equal(new[] { 1_350m, 1_350m }, ReverseChargePurchases.GstParts(legal).Select(p => p.Amount));
        var month = new[] { rent, legal }.SelectMany(ReverseChargePurchases.GstParts).GroupBy(p => p.Name).Select(g => g.Sum(p => p.Amount));
        Assert.Equal(new[] { 5_400m, 5_400m }, month);
    }

    [Fact(DisplayName = "CGST rule 52: a registered supplier under reverse charge issues its own invoice, so the business makes only the payment voucher")]
    public void RegisteredSupplier_GetsOnlyAPaymentVoucher()
    {
        var data = Shop();
        var advocate = AddSupplier(data, "Pawar & Associates", "MH", ReverseChargeSupply.LegalServices, GstStatus.Registered, "27AAJFP1234K1Z5");

        var legal = Purchase(data, advocate, LegalDate, 15_000m, "Legal fees");

        Assert.Null(legal.Gst?.SelfInvoice);
        Assert.Equal("PV/26-27/0010", legal.Gst?.PaymentVoucher?.Number);
    }

    [Fact(DisplayName = "CGST rule 52: an unpaid bill has its self-invoice now and its payment voucher on the day it is paid")]
    public void UnpaidBill_GetsItsPaymentVoucherWhenPaid()
    {
        var data = Shop();
        var landlord = AddSupplier(data, "Suresh Bhosale", "MH", ReverseChargeSupply.ShopRent);

        var rent = Purchase(data, landlord, RentDate, 45_000m, "Shop rent, December 2026", paid: false);

        Assert.Equal("SI/26-27/0010", rent.Gst?.SelfInvoice?.Number);
        Assert.Null(rent.Gst?.PaymentVoucher);

        rent.PaidDate = new DateTime(2026, 12, 10);
        ReverseChargePurchases.Issue(data, rent);

        Assert.Equal("SI/26-27/0010", rent.Gst?.SelfInvoice?.Number);
        Assert.Equal("PV/26-27/0010", rent.Gst?.PaymentVoucher?.Number);
        Assert.Equal(new DateTime(2026, 12, 10), rent.Gst!.PaymentVoucher!.Date);
    }

    [Fact(DisplayName = "Issuing again keeps the numbers, and the date moves with the purchase while the financial year stays the same")]
    public void IssuingAgain_KeepsTheNumbers()
    {
        var data = Shop();
        var rent = Purchase(data, AddSupplier(data, "Suresh Bhosale", "MH", ReverseChargeSupply.ShopRent), RentDate, 45_000m, "Shop rent");
        var before = rent.Gst;

        ReverseChargePurchases.Issue(data, rent);
        Assert.Same(before, rent.Gst);

        rent.Date = new DateTime(2026, 12, 2);
        ReverseChargePurchases.Issue(data, rent);
        Assert.Equal("SI/26-27/0010", rent.Gst?.SelfInvoice?.Number);
        Assert.Equal(new DateTime(2026, 12, 2), rent.Gst!.SelfInvoice!.Date);
        Assert.Equal("SI/26-27/0010", before!.SelfInvoice!.Number);
        Assert.Equal(RentDate, before.SelfInvoice.Date);
    }

    [Fact(DisplayName = "CGST Act s.31(3)(f): a self-invoice once made stays when the supplier registers later, keeping its number and the tax point")]
    public void SelfInvoice_StaysWhenTheSupplierRegistersLater()
    {
        var data = Shop();
        var advocate = AddSupplier(data, "Adv. Kiran Pawar", "MH", ReverseChargeSupply.LegalServices);
        var fees = Purchase(data, advocate, RentDate, 15_000m, "Legal fees, December 2026", paid: false);
        Assert.Equal("SI/26-27/0010", fees.Gst?.SelfInvoice?.Number);

        advocate.India = advocate.India! with { GstStatus = GstStatus.Registered, Gstin = "27ALQPB3306H1Z2" };
        fees.Description = "Legal fees for December 2026";
        ReverseChargePurchases.Issue(data, fees);
        fees.PaidDate = new DateTime(2027, 1, 10);
        ReverseChargePurchases.Issue(data, fees);

        Assert.Equal("SI/26-27/0010", fees.Gst?.SelfInvoice?.Number);
        Assert.Equal(RentDate, ReverseChargePurchases.TaxPoint(data, fees));
        Assert.Equal("PV/26-27/0010", fees.Gst?.PaymentVoucher?.Number);
        Assert.Equal("SI/26-27/0011", DocumentNumbering.For(data)!.Peek(IndiaDocumentKind.SelfInvoice, RentDate));
    }

    [Fact(DisplayName = "A purchase no longer under reverse charge drops its documents, and their numbers stay used")]
    public void NoLongerReverseCharge_DropsTheDocuments()
    {
        var data = Shop();
        var rent = Purchase(data, AddSupplier(data, "Suresh Bhosale", "MH", ReverseChargeSupply.ShopRent), RentDate, 45_000m, "Shop rent");

        rent.TaxParts = [];
        ReverseChargePurchases.Issue(data, rent);

        Assert.Null(rent.Gst);
        Assert.Equal("SI/26-27/0011", DocumentNumbering.For(data)!.Peek(IndiaDocumentKind.SelfInvoice, RentDate));
    }

    [Fact(DisplayName = "The supplier's invoice number stays when the documents are dropped")]
    public void SupplierInvoiceNumber_StaysWithoutDocuments()
    {
        var data = Shop();
        var rent = Purchase(data, AddSupplier(data, "Suresh Bhosale", "MH", ReverseChargeSupply.ShopRent), RentDate, 45_000m, "Shop rent");
        rent.Gst = rent.Gst! with { SupplierInvoiceNumber = "R-12" };

        rent.TaxParts = [];
        ReverseChargePurchases.Issue(data, rent);

        Assert.Equal("R-12", rent.Gst?.SupplierInvoiceNumber);
        Assert.Null(rent.Gst?.SelfInvoice);
    }

    [Fact(DisplayName = "GSTR-1 table 13: the expense's self-invoices and payment vouchers are numbered documents, so the series carry on at 0012")]
    public void ExpenseDocuments_CountInTheSeries()
    {
        var data = Shop();
        Purchase(data, AddSupplier(data, "Suresh Bhosale", "MH", ReverseChargeSupply.ShopRent), RentDate, 45_000m, "Shop rent");
        Purchase(data, AddSupplier(data, "Adv. Kiran Pawar", "MH", ReverseChargeSupply.LegalServices), LegalDate, 15_000m, "Legal fees");
        var numbering = DocumentNumbering.For(data)!;

        Assert.Equal("SI/26-27/0012", numbering.Peek(IndiaDocumentKind.SelfInvoice, LegalDate));
        Assert.Equal("PV/26-27/0012", numbering.Peek(IndiaDocumentKind.PaymentVoucher, LegalDate));
        Assert.Equal(
            new[] { "PV/26-27/0010", "PV/26-27/0011", "SI/26-27/0010", "SI/26-27/0011" },
            numbering.NumberedDocuments().Where(d => d.Series.Kind is IndiaDocumentKind.SelfInvoice or IndiaDocumentKind.PaymentVoucher)
                .Select(d => d.Number).Order());
    }

    [Fact(DisplayName = "Each month's recurring rent gets its own self-invoice and payment voucher, and not the supplier's invoice number of the rent it copies")]
    public void RecurringRent_GetsItsOwnDocuments()
    {
        var data = Shop();
        var rent = Purchase(data, AddSupplier(data, "Suresh Bhosale", "MH", ReverseChargeSupply.ShopRent), RentDate, 45_000m, "Shop rent");
        rent.Gst = rent.Gst! with { SupplierInvoiceNumber = "R-12" };
        data.RecurringTransactions.Add(new RecurringTransaction
        {
            Id = "REC-TXN-00001",
            Type = CategoryType.Expense,
            Frequency = Frequency.Monthly,
            StartDate = new DateTime(2027, 1, 1),
            NextDate = new DateTime(2027, 1, 1),
            ExpenseTemplate = rent
        });

        var january = Assert.IsType<Expense>(Assert.Single(RecurringTransactionService.GenerateDue(data, new DateTime(2027, 1, 5), rules: Rules)));

        Assert.Equal("SI/26-27/0011", january.Gst?.SelfInvoice?.Number);
        Assert.Equal("PV/26-27/0011", january.Gst?.PaymentVoucher?.Number);
        Assert.Null(january.Gst?.SupplierInvoiceNumber);
        Assert.Equal("SI/26-27/0010", rent.Gst?.SelfInvoice?.Number);
    }

    [Fact(DisplayName = "A company with no GST registration, or not in India, makes no documents")]
    public void NoRegistration_MakesNoDocuments()
    {
        var data = Shop();
        var landlord = AddSupplier(data, "Suresh Bhosale", "MH", ReverseChargeSupply.ShopRent);
        var rent = Purchase(data, landlord, RentDate, 45_000m, "Shop rent");
        rent.Gst = null;
        data.Settings.Company.SalesTaxRegistrations.Clear();

        ReverseChargePurchases.Issue(data, rent);

        Assert.Null(rent.Gst);
    }

    [Theory(DisplayName = "CGST Act s.13(3): the tax falls due on the self-invoice's date, or for a registered supplier on payment or 61 days after its invoice")]
    [InlineData(false, null, "2026-12-01")]
    [InlineData(true, "2026-12-20", "2026-12-20")]
    [InlineData(true, null, "2027-01-31")]
    public void TaxPoint(bool registered, string? paid, string expected)
    {
        var data = Shop();
        var supplier = registered
            ? AddSupplier(data, "Pawar & Associates", "MH", ReverseChargeSupply.LegalServices, GstStatus.Registered, "27AAJFP1234K1Z5")
            : AddSupplier(data, "Adv. Kiran Pawar", "MH", ReverseChargeSupply.LegalServices);
        var legal = Purchase(data, supplier, RentDate, 15_000m, "Legal fees", paid: false);
        legal.PaidDate = paid == null ? null : DateTime.Parse(paid, System.Globalization.CultureInfo.InvariantCulture);

        Assert.Equal(DateTime.Parse(expected, System.Globalization.CultureInfo.InvariantCulture), ReverseChargePurchases.TaxPoint(data, legal));
    }

    [Fact(DisplayName = "The self-invoice prints as a tax invoice from the unregistered landlord, with the reverse-charge GST of ₹8,100")]
    public void SelfInvoice_Prints()
    {
        var data = Shop();
        var rent = Purchase(data, AddSupplier(data, "Suresh Bhosale", "MH", ReverseChargeSupply.ShopRent), RentDate, 45_000m, "Shop rent, December 2026");

        var html = ReverseChargePurchases.DocumentHtml(data, rent, IndiaDocumentKind.SelfInvoice, rent.Gst!.SelfInvoice!.Number, RentDate)!;

        Assert.Contains("SELF-INVOICE, REVERSE CHARGE", html);
        Assert.Contains("Supplier (unregistered)", html);
        Assert.Contains("Suresh Bhosale", html);
        Assert.Contains("SI/26-27/0010", html);
        Assert.Contains("9972", html);
        Assert.Contains("8,100.00", html);
    }

    [Fact(DisplayName = "CGST rule 52: the payment voucher names the supplier, the amount, the date and how it was paid, and the GST payable of ₹8,100")]
    public void PaymentVoucher_Prints()
    {
        var data = Shop();
        var rent = Purchase(data, AddSupplier(data, "Suresh Bhosale", "MH", ReverseChargeSupply.ShopRent), RentDate, 45_000m, "Shop rent, December 2026");

        var html = ReverseChargePurchases.DocumentHtml(data, rent, IndiaDocumentKind.PaymentVoucher, rent.Gst!.PaymentVoucher!.Number, RentDate)!;

        Assert.Contains("PAYMENT VOUCHER", html);
        Assert.Contains("PV/26-27/0010", html);
        Assert.Contains("Suresh Bhosale", html);
        Assert.Contains("45,000.00", html);
        Assert.Contains("GST payable under reverse charge", html);
        Assert.Contains("₹8,100.00", html);
        Assert.Contains("SI/26-27/0010", html);
    }

    [Fact(DisplayName = "The supplier's invoice number and the documents are saved with the expense and read back")]
    public void ExpenseGst_RoundTrips()
    {
        var expense = new Expense
        {
            Gst = new ExpenseGst
            {
                SupplierInvoiceNumber = "R-12",
                SelfInvoice = new GstDocument { Number = "SI/26-27/0010", Series = new SeriesNumber { Kind = IndiaDocumentKind.SelfInvoice, Year = 2026, Number = 10 }, Date = RentDate }
            }
        };

        var json = System.Text.Json.JsonSerializer.Serialize(expense);
        var read = System.Text.Json.JsonSerializer.Deserialize<Expense>(json)!;

        Assert.Equal("R-12", read.Gst?.SupplierInvoiceNumber);
        Assert.Equal("SI/26-27/0010", read.Gst?.SelfInvoice?.Number);
        Assert.Equal((IndiaDocumentKind.SelfInvoice, 2026, 10), (read.Gst!.SelfInvoice!.Series.Kind, read.Gst.SelfInvoice.Series.Year, read.Gst.SelfInvoice.Series.Number));
        Assert.Equal(RentDate, read.Gst.SelfInvoice.Date);
        Assert.Null(read.Gst.PaymentVoucher);
        Assert.DoesNotContain("\"gst\"", System.Text.Json.JsonSerializer.Serialize(new Expense()));
    }
}
