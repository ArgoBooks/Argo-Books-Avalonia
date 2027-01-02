using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>
/// Invoice totals must follow docs/Calculations.md §4: the invoice-level discount and custom fee
/// adjust the subtotal BEFORE tax, then tax is applied to that adjusted subtotal. These tests assert
/// the doc-correct numbers; they fail while the ViewModel taxes the raw line-item subtotal and nets
/// the discount/fee in only after tax.
/// </summary>
public class InvoiceTotalsCalculationTests
{
    [Fact]
    public void FlatDiscountWithTax_TaxesThePostDiscountSubtotal()
    {
        var vm = new InvoiceModalsViewModel();
        vm.LineItems.Add(new LineItemDisplayModel { Quantity = 1, UnitPrice = 100m });
        vm.TaxRate = 10m;            // 10%
        vm.DiscountIsPercent = false;
        vm.DiscountAmount = 20m;     // flat $20 invoice-level discount
        vm.CustomFeeAmount = 0m;
        vm.SecurityDeposit = 0m;

        // §4: subtotal 100 - 20 = 80; tax = 80 * 10% = 8; total = 80 + 8 = 88.
        Assert.Equal(8m, vm.TaxAmount);
        Assert.Equal(88m, vm.Total);
    }

    [Fact]
    public void CustomFeeWithTax_TaxesThePostFeeSubtotal()
    {
        var vm = new InvoiceModalsViewModel();
        vm.LineItems.Add(new LineItemDisplayModel { Quantity = 1, UnitPrice = 100m });
        vm.TaxRate = 10m;            // 10%
        vm.CustomFeeIsPercent = false;
        vm.CustomFeeAmount = 30m;    // flat $30 fee (taxable per §4)
        vm.DiscountAmount = 0m;
        vm.SecurityDeposit = 0m;

        // §4: subtotal 100 + 30 = 130; tax = 130 * 10% = 13; total = 130 + 13 = 143.
        Assert.Equal(13m, vm.TaxAmount);
        Assert.Equal(143m, vm.Total);
    }

    [Fact]
    public void PercentageDiscountWithTax_TaxesThePostDiscountSubtotal()
    {
        var vm = new InvoiceModalsViewModel();
        vm.LineItems.Add(new LineItemDisplayModel { Quantity = 1, UnitPrice = 100m });
        vm.TaxRate = 10m;
        vm.DiscountIsPercent = true;
        vm.DiscountAmount = 25m;     // 25% of the raw subtotal
        vm.SecurityDeposit = 0m;

        // §4: discount = 25; taxable base 100 - 25 = 75; tax = 7.5; total = 82.5. Subtotal stays raw.
        Assert.Equal(100m, vm.Subtotal);
        Assert.Equal(7.5m, vm.TaxAmount);
        Assert.Equal(82.5m, vm.Total);
    }

    [Fact]
    public void DiscountFeeTaxAndDeposit_Combine_PerSpec()
    {
        var vm = new InvoiceModalsViewModel();
        vm.LineItems.Add(new LineItemDisplayModel { Quantity = 1, UnitPrice = 100m });
        vm.LineItems.Add(new LineItemDisplayModel { Quantity = 1, UnitPrice = 50m });
        vm.TaxRate = 10m;
        vm.DiscountIsPercent = false;
        vm.DiscountAmount = 30m;     // flat discount
        vm.CustomFeeIsPercent = false;
        vm.CustomFeeAmount = 20m;    // taxable fee
        vm.SecurityDeposit = 40m;    // added to total, NOT taxed

        // taxable base = 150 - 30 + 20 = 140; tax = 14; total = 140 + 14 + 40 = 194.
        Assert.Equal(150m, vm.Subtotal);
        Assert.Equal(14m, vm.TaxAmount);
        Assert.Equal(194m, vm.Total);
    }

    #region Per-line discount

    [Fact]
    public void ALineDiscount_ComesOffTheSubtotal()
    {
        // Section 4: subtotal is the sum of quantity by unit price less discount, and a per-line discount only ever arrives on an imported line.
        var vm = new InvoiceModalsViewModel();
        vm.LineItems.Add(new LineItemDisplayModel { Quantity = 10, UnitPrice = 100m, Discount = 50m });
        vm.TaxRate = 10m;

        // subtotal 1000 - 50 = 950; tax = 95; total = 1045.
        Assert.Equal(950m, vm.Subtotal);
        Assert.Equal(95m, vm.TaxAmount);
        Assert.Equal(1045m, vm.Total);
    }

    [Fact]
    public void APerLineTaxRate_DoesNotAddToTheSubtotal()
    {
        // §4 is explicit that the invoice header rate produces the stored tax: "line items each carry a TaxRate but the invoice header rate is what's stored as the final tax".
        var vm = new InvoiceModalsViewModel();
        vm.LineItems.Add(new LineItemDisplayModel { Quantity = 10, UnitPrice = 100m, TaxRate = 0.13m });
        vm.TaxRate = 10m;

        Assert.Equal(1000m, vm.Subtotal);
        Assert.Equal(100m, vm.TaxAmount);
    }

    [Fact]
    public void ALineWithNoDiscount_IsStillQuantityTimesPrice()
    {
        // Every line this app creates has Discount = 0, so honouring the field must be a no-op
        // for existing invoices rather than a repricing of them. To the cent, as LineItem.Subtotal
        // has always been: the invoice prints a rounded amount per line, and the Subtotal beneath
        // them is their sum, so the form has to round where the paper does.
        var vm = new InvoiceModalsViewModel();
        vm.LineItems.Add(new LineItemDisplayModel { Quantity = 3, UnitPrice = 0.333m });

        Assert.Equal(1.00m, vm.Subtotal);
        Assert.Equal(1.00m, vm.LineItems[0].Amount);
    }

    #endregion
}

/// <summary>Tax codes on the invoice editor's lines: the chooser fills them, the totals list each part, and a typed tax scales the parts (docs/Calculations.md §4).</summary>
public class InvoiceTaxCodeTests : ModalViewModelTestBase
{
    private ArgoBooks.Core.Services.SalesTax.SalesTaxRulesService Rules { get; } =
        ArgoBooks.Tests.Services.SalesTax.SalesTaxTestRules.Service("CA");

    private InvoiceModalsViewModel Editor(string province, string agencyId)
    {
        Company.Settings.Company.Country = "Canada";
        Company.Settings.Company.ProvinceState = province;
        Company.Settings.Company.SalesTaxRegistrations.Add(new ArgoBooks.Core.Models.SalesTax.TaxRegistration
        {
            Id = "REG-1", Country = "CA", AgencyId = agencyId, IsHome = true,
            Frequency = ArgoBooks.Core.Enums.SalesTaxFrequency.Quarterly
        });
        Company.Customers.Add(new ArgoBooks.Core.Models.Entities.Customer
        {
            Id = "CUS-ON", Name = "Toronto Co", Address = new ArgoBooks.Core.Models.Common.Address { Country = "Canada", State = "ON" }
        });
        Company.Customers.Add(new ArgoBooks.Core.Models.Entities.Customer
        {
            Id = "CUS-AB", Name = "Calgary Co", Address = new ArgoBooks.Core.Models.Common.Address { Country = "Canada", State = "AB" }
        });
        Company.Customers.Add(new ArgoBooks.Core.Models.Entities.Customer
        {
            Id = "CUS-QC", Name = "Montreal Co", Address = new ArgoBooks.Core.Models.Common.Address { Country = "Canada", State = "QC" }
        });
        var vm = new InvoiceModalsViewModel(Rules);
        vm.OpenCreateModal();
        return vm;
    }

    private static void Price(InvoiceModalsViewModel vm, int index, decimal price)
    {
        vm.LineItems[index].Quantity = 1;
        vm.LineItems[index].UnitPrice = price;
    }

    [Fact]
    public void OntarioTwoLineInvoice_ShowsHst11_70AndTotal146_70()
    {
        var vm = Editor("ON", "ca-cra");
        vm.SelectedCustomer = vm.CustomerOptions.First(c => c.Id == "CUS-ON");
        Price(vm, 0, 100.00m);
        vm.AddLineFromPaper();
        Price(vm, 1, 50.00m);
        vm.SelectTaxCodeForLine(1, "CA:zero");
        vm.DiscountIsPercent = true;
        vm.DiscountAmount = 10m;

        Assert.Equal("CA:hst-on", vm.LineItems[0].TaxCodeId);
        Assert.Equal("CA:zero", vm.LineItems[1].TaxCodeId);
        var hst = Assert.Single(vm.TaxParts);
        Assert.Equal("ca-hst-on", hst.PartId);
        Assert.Equal(11.70m, hst.Amount);
        Assert.Equal(11.70m, vm.TaxAmount);
        Assert.Equal(146.70m, vm.Total);
    }

    [Fact]
    public void ChangingTheCustomerToAlberta_ChangesTheLinesToGst()
    {
        var vm = Editor("ON", "ca-cra");
        vm.SelectedCustomer = vm.CustomerOptions.First(c => c.Id == "CUS-ON");
        vm.AddLineFromPaper();
        Assert.All(vm.LineItems, l => Assert.Equal("CA:hst-on", l.TaxCodeId));

        vm.SelectedCustomer = vm.CustomerOptions.First(c => c.Id == "CUS-AB");

        Assert.All(vm.LineItems, l => Assert.Equal("CA:gst", l.TaxCodeId));
    }

    [Fact]
    public async Task HandTypedTaxOnAQuebecInvoice_KeepsGstQstAndScalesItsParts()
    {
        var vm = Editor("QC", "ca-rq");
        vm.SelectedCustomer = vm.CustomerOptions.First(c => c.Id == "CUS-QC");
        Price(vm, 0, 100.00m);
        Assert.Equal(new[] { 5.00m, 9.98m }, vm.TaxParts.Select(p => p.Amount));

        vm.ApplyPaperEdit("taxAmountValue", null, "13.01");

        Assert.Equal("CA:gst-qst", vm.LineItems[0].TaxCodeId);
        Assert.Equal(new[] { 4.34m, 8.67m }, vm.TaxParts.Select(p => p.Amount));
        Assert.Equal(13.01m, vm.TaxAmount);
        Assert.Equal(113.01m, vm.Total);

        await vm.SaveAsDraftCommand.ExecuteAsync(null);

        var invoice = Assert.Single(Company.Invoices);
        Assert.Equal("CA:gst-qst", Assert.Single(invoice.LineItems).TaxCodeId);
        Assert.Equal(new[] { 4.34m, 8.67m }, invoice.TaxParts.Select(p => p.Amount));
        Assert.Equal(13.01m, invoice.TaxAmount);
        Assert.Equal(113.01m, invoice.Total);
    }

    /// <summary>A record the update gave parts to keeps them until its tax is edited, and a typed tax scales those saved parts.</summary>
    private ArgoBooks.Core.Models.Transactions.Invoice HealedQuebecDraft() => new()
    {
        Id = "INV-1", InvoiceNumber = "INV-1", CustomerId = "CUS-QC", Status = ArgoBooks.Core.Enums.InvoiceStatus.Draft,
        IssueDate = DateTime.Today, DueDate = DateTime.Today.AddDays(30), OriginalCurrency = "CAD",
        LineItems = [new ArgoBooks.Core.Models.Common.LineItem { Description = "Work", Quantity = 1, UnitPrice = 100.00m, TaxCodeId = "CA:gst-qst" }],
        Subtotal = 100.00m, TaxRate = 15m, TaxAmount = 15.00m, Total = 115.00m, Balance = 115.00m,
        TaxParts =
        [
            new ArgoBooks.Core.Models.SalesTax.RecordedTaxPart { AgencyId = "ca-rq", PartId = "ca-gst", Name = "GST", Percent = 5m, Taxable = 100.00m, Amount = 5.01m },
            new ArgoBooks.Core.Models.SalesTax.RecordedTaxPart { AgencyId = "ca-rq", PartId = "ca-qst", Name = "QST", Percent = 9.975m, Taxable = 100.00m, Amount = 9.99m }
        ]
    };

    [Fact]
    public async Task ReEditingAHealedInvoice_KeepsItsSavedParts()
    {
        var vm = Editor("QC", "ca-rq");
        var draft = HealedQuebecDraft();
        Company.Invoices.Add(draft);

        vm.ContinueDraftInvoice(new InvoiceDisplayItem { Id = "INV-1" });
        Assert.Equal(new[] { 5.01m, 9.99m }, vm.TaxParts.Select(p => p.Amount));
        Assert.Equal(15.00m, vm.TaxAmount);
        vm.ModalNotes = "Thanks";
        await vm.SaveAsDraftCommand.ExecuteAsync(null);

        Assert.Equal(new[] { 5.01m, 9.99m }, draft.TaxParts.Select(p => p.Amount));
        Assert.Equal(15.00m, draft.TaxAmount);
        Assert.Equal(115.00m, draft.Total);
    }

    [Fact]
    public async Task TypingATaxOnAHealedInvoice_RescalesItsSavedParts()
    {
        var vm = Editor("QC", "ca-rq");
        var draft = HealedQuebecDraft();
        Company.Invoices.Add(draft);

        vm.ContinueDraftInvoice(new InvoiceDisplayItem { Id = "INV-1" });
        vm.ApplyPaperEdit("taxAmountValue", null, "13.01");

        // 13.01 x 5.01 / 15.00 = 4.3453 and 13.01 x 9.99 / 15.00 = 8.6647.
        Assert.Equal(new[] { 4.35m, 8.66m }, vm.TaxParts.Select(p => p.Amount));
        await vm.SaveAsDraftCommand.ExecuteAsync(null);

        Assert.Equal("CA:gst-qst", Assert.Single(draft.LineItems).TaxCodeId);
        Assert.Equal(new[] { 4.35m, 8.66m }, draft.TaxParts.Select(p => p.Amount));
        Assert.Equal(13.01m, draft.TaxAmount);
        Assert.Equal(113.01m, draft.Total);
    }

    [Fact]
    public void ACodeThatNoLongerResolves_WarnsAndKeepsTheSavedTax()
    {
        var vm = Editor("ON", "ca-cra");
        Company.Invoices.Add(new ArgoBooks.Core.Models.Transactions.Invoice
        {
            Id = "INV-1", InvoiceNumber = "INV-1", CustomerId = "CUS-ON", Status = ArgoBooks.Core.Enums.InvoiceStatus.Draft,
            IssueDate = DateTime.Today, DueDate = DateTime.Today.AddDays(30), OriginalCurrency = "CAD",
            LineItems = [new ArgoBooks.Core.Models.Common.LineItem { Description = "Work", Quantity = 1, UnitPrice = 100.00m, TaxCodeId = "custom:gone" }],
            Subtotal = 100.00m, TaxAmount = 7.00m, Total = 107.00m, Balance = 107.00m,
            TaxParts = [new ArgoBooks.Core.Models.SalesTax.RecordedTaxPart { AgencyId = "ca-cra", PartId = "old", Name = "Tax", Percent = 7m, Taxable = 100.00m, Amount = 7.00m }]
        });

        vm.ContinueDraftInvoice(new InvoiceDisplayItem { Id = "INV-1" });
        vm.LineItems[0].Quantity = 2;

        Assert.NotNull(vm.TaxCodeWarning);
        Assert.Equal(7.00m, vm.TaxAmount);
    }

    [Fact]
    public async Task ACodeThatNoLongerResolves_KeepsItsSavedPartsThroughASave()
    {
        var vm = Editor("ON", "ca-cra");
        var draft = new ArgoBooks.Core.Models.Transactions.Invoice
        {
            Id = "INV-1", InvoiceNumber = "INV-1", CustomerId = "CUS-ON", Status = ArgoBooks.Core.Enums.InvoiceStatus.Draft,
            IssueDate = DateTime.Today, DueDate = DateTime.Today.AddDays(30), OriginalCurrency = "CAD",
            LineItems = [new ArgoBooks.Core.Models.Common.LineItem { Description = "Work", Quantity = 1, UnitPrice = 100.00m, TaxCodeId = "custom:gone" }],
            Subtotal = 100.00m, TaxAmount = 7.00m, Total = 107.00m, Balance = 107.00m,
            TaxParts = [new ArgoBooks.Core.Models.SalesTax.RecordedTaxPart { AgencyId = "ca-cra", PartId = "old", Name = "Tax", Percent = 7m, Taxable = 100.00m, Amount = 7.00m }]
        };
        Company.Invoices.Add(draft);

        vm.ContinueDraftInvoice(new InvoiceDisplayItem { Id = "INV-1" });
        vm.LineItems[0].Quantity = 2;
        await vm.SaveAsDraftCommand.ExecuteAsync(null);

        Assert.Equal("custom:gone", Assert.Single(draft.LineItems).TaxCodeId);
        var part = Assert.Single(draft.TaxParts);
        Assert.Equal(("old", 7.00m, 100.00m), (part.PartId, part.Amount, part.Taxable));
        Assert.Equal(7.00m, draft.TaxAmount);
        Assert.Equal(207.00m, draft.Total);
    }

    /// <summary>A code picked by hand moves the sale to the place that code applies to, the way the chooser would place it, or to no place when the code fits none.</summary>
    [Theory]
    [InlineData("CUS-ON", "CA:gst-qst", "QC")]
    [InlineData("CUS-AB", "CA:gst", "AB")]
    [InlineData("CUS-ON", "CA:gst", null)]
    [InlineData("CUS-ON", "CA:zero", null)]
    public async Task AHandPickedCode_SetsThePlaceItAppliesTo(string customerId, string codeId, string? region)
    {
        var vm = Editor("ON", "ca-cra");
        vm.SelectedCustomer = vm.CustomerOptions.First(c => c.Id == customerId);
        Price(vm, 0, 100.00m);
        vm.LineItems[0].Description = "Work";

        vm.SelectTaxCodeForLine(0, codeId);
        await vm.SaveAsDraftCommand.ExecuteAsync(null);

        var invoice = Assert.Single(Company.Invoices);
        Assert.Equal(region, invoice.SupplyPlace?.Region);
        if (region != null) Assert.Equal("CA", invoice.SupplyPlace!.Country);
    }

    [Fact]
    public void ChangingTheIssueDate_RefreshesThePickerAndTheLineRates()
    {
        var vm = Editor("NS", "ca-cra");
        vm.ModalIssueDate = new DateTimeOffset(new DateTime(2025, 5, 1));
        Price(vm, 0, 100.00m);
        vm.SelectTaxCodeForLine(0, "CA:hst-ns");
        Assert.Equal(14.00m, vm.TaxAmount);
        Assert.Contains(vm.TaxPicker.Options, o => o.Id == "CA:hst-ns" && o.Name.Contains("14%"));

        vm.ModalIssueDate = new DateTimeOffset(new DateTime(2025, 3, 1));

        Assert.Equal(15.00m, vm.TaxAmount);
        Assert.Equal(15.00m, Assert.Single(vm.TaxParts).Amount);
        Assert.Contains(vm.TaxPicker.Options, o => o.Id == "CA:hst-ns" && o.Name.Contains("15%"));
        Assert.Contains("15%", vm.PaperTaxDataJson);
    }

    [Fact]
    public void ASupplyDateBeforeTheIssueDate_ChargesTheRateOfTheSupplyDate()
    {
        var vm = Editor("NS", "ca-cra");
        vm.ModalIssueDate = new DateTimeOffset(new DateTime(2025, 5, 1));
        Price(vm, 0, 100.00m);
        vm.SelectTaxCodeForLine(0, "CA:hst-ns");
        Assert.Equal(14.00m, vm.TaxAmount);

        vm.ModalSupplyDate = new DateTimeOffset(new DateTime(2025, 3, 15));

        Assert.Equal(15.00m, vm.TaxAmount);
    }

    [Fact]
    public void PickingABusinessCustomerAfterPricing_SaysThePricesNowLeaveTaxOut()
    {
        Company.Settings.Company.Country = "ZZ";
        Company.Customers.Add(new ArgoBooks.Core.Models.Entities.Customer { Id = "CUS-B", Name = "Ana", CompanyName = "Acme Ltd" });
        var vm = new InvoiceModalsViewModel(Rules);
        vm.OpenCreateModal();
        Price(vm, 0, 120m);
        Assert.True(vm.PricesIncludeTax);

        vm.SelectedCustomer = vm.CustomerOptions.First(c => c.Id == "CUS-B");

        Assert.False(vm.PricesIncludeTax);
        Assert.Contains("business", vm.PricesIncludeTaxNotice);
    }

    [Fact]
    public void AZedlandInvoice_StartsWithPricesIncludingTax()
    {
        Company.Settings.Company.Country = "ZZ";
        var vm = new InvoiceModalsViewModel(Rules);

        vm.OpenCreateModal();

        Assert.True(vm.PricesIncludeTax);
    }

    public static TheoryData<string, string> PaperInvoices() => new()
    {
        { "ON", "hst-on,zero|100.00,50.00|10|percent|0|fixed|0|false" },
        { "ON", "hst-on,hst-on,zero|19.99,0.35,12.40|3.33|fixed|7.5|percent|20.00|false" },
        { "BC", "gst,gst-pst-bc|10.01,10.01|0|fixed|0|fixed|0|true" },
        { "QC", "gst-qst|100.00|0|fixed|0|fixed|0|true" },
        { "QC", "gst-qst,qst,gst|33.33,66.67,0.01|12.5|percent|3|percent|7.35|false" },
    };

    /// <summary>The script inside the editable paper works each part out the way InvoiceMath does, so the figures typed into the paper match the ones saved.</summary>
    [NodeTheory]
    [MemberData(nameof(PaperInvoices))]
    public void ThePapersFigures_EqualInvoiceMath(string province, string invoice)
    {
        var agency = province == "QC" ? "ca-rq" : "ca-cra";
        var vm = Editor(province, agency);
        var f = invoice.Split('|');
        var codes = f[0].Split(',');
        var prices = f[1].Split(',').Select(p => decimal.Parse(p, System.Globalization.CultureInfo.InvariantCulture)).ToList();
        for (var i = 0; i < codes.Length; i++)
        {
            if (i > 0) vm.AddLineFromPaper();
            Price(vm, i, prices[i]);
            vm.SelectTaxCodeForLine(i, "CA:" + codes[i]);
        }
        vm.DiscountIsPercent = f[3] == "percent";
        vm.DiscountAmount = decimal.Parse(f[2], System.Globalization.CultureInfo.InvariantCulture);
        vm.CustomFeeIsPercent = f[5] == "percent";
        vm.CustomFeeAmount = decimal.Parse(f[4], System.Globalization.CultureInfo.InvariantCulture);
        vm.ShippingAmount = decimal.Parse(f[6], System.Globalization.CultureInfo.InvariantCulture);
        vm.PricesIncludeTax = f[7] == "true";

        var paper = PaperScriptRunner.Totals(vm.PaperTaxDataJson, prices, vm.DiscountAmount, f[3], vm.CustomFeeAmount, f[5], vm.ShippingAmount, 0m);

        Assert.Equal(vm.TaxParts.Select(p => (ArgoBooks.Controls.PaperTaxScript.PartKey(p), p.Amount, p.Taxable)), paper.Parts);
        Assert.Equal(vm.TaxAmount, paper.Tax);
        Assert.Equal(Math.Round(vm.Total, 2, MidpointRounding.AwayFromZero), paper.Total);
    }

    // MA DOR sales and use tax guide: clothing is taxed only on what each item costs above $175, so a $200 coat owes tax on $25 and $100 shirts owe none.
    [NodeFact]
    public void ThePapersTax_LeavesOutThePerItemExemption_AsSavingDoes()
    {
        var rules = ArgoBooks.Tests.Services.SalesTax.SalesTaxTestRules.Service("US");
        Company.Settings.Company.Country = "United States";
        Company.Settings.Company.ProvinceState = "Massachusetts";
        Company.Settings.Company.SalesTaxRegistrations.Add(new ArgoBooks.Core.Models.SalesTax.TaxRegistration
        {
            Id = "REG-1", Country = "US", AgencyId = "us-ma", IsHome = true, Frequency = ArgoBooks.Core.Enums.SalesTaxFrequency.Quarterly
        });
        var vm = new InvoiceModalsViewModel(rules);
        vm.OpenCreateModal();
        vm.LineItems[0].Quantity = 1;
        vm.LineItems[0].UnitPrice = 200m;
        vm.SelectTaxCodeForLine(0, "US:ma-clothing");
        vm.AddLineFromPaper();
        vm.LineItems[1].Quantity = 2;
        vm.LineItems[1].UnitPrice = 100m;
        vm.SelectTaxCodeForLine(1, "US:ma-clothing");

        var paper = PaperScriptRunner.Totals(vm.PaperTaxDataJson, [200m, 200m], 0m, "fixed", 0m, "fixed", 0m, 0m, items: [(1m, 200m), (2m, 100m)]);

        Assert.Equal(1.56m, vm.TaxAmount);
        Assert.Equal(vm.TaxParts.Select(p => (ArgoBooks.Controls.PaperTaxScript.PartKey(p), p.Amount, p.Taxable)), paper.Parts);
        Assert.Equal(vm.TaxAmount, paper.Tax);
        Assert.Equal(vm.Total, paper.Total);
    }

    [NodeFact]
    public void ThePapersTypedTax_ScalesThePartsAsTaxPartMathDoes()
    {
        var vm = Editor("QC", "ca-rq");
        Price(vm, 0, 100.00m);
        vm.ApplyPaperEdit("taxAmountValue", null, "13.01");

        var paper = PaperScriptRunner.Totals(vm.PaperTaxDataJson, [100.00m], 0m, "fixed", 0m, "fixed", 0m, 0m);

        Assert.Equal(new[] { 4.34m, 8.67m }, paper.Parts.Select(p => p.Amount));
        Assert.Equal(13.01m, paper.Tax);
        Assert.Equal(113.01m, paper.Total);
    }
}

/// <summary>A test that runs the paper's script under Node.js, skipped with the reason when Node.js is not installed.</summary>
public sealed class NodeFactAttribute : FactAttribute
{
    public NodeFactAttribute()
    {
        if (!PaperScriptRunner.NodeInstalled) Skip = PaperScriptRunner.NoNodeReason;
    }
}

/// <summary>A theory that runs the paper's script under Node.js, skipped with the reason when Node.js is not installed.</summary>
public sealed class NodeTheoryAttribute : TheoryAttribute
{
    public NodeTheoryAttribute()
    {
        if (!PaperScriptRunner.NodeInstalled) Skip = PaperScriptRunner.NoNodeReason;
    }
}

/// <summary>Runs the editable paper's tax script under Node.js, the way the paper's web view runs it.</summary>
internal static class PaperScriptRunner
{
    public const string NoNodeReason = "Node.js is not on PATH, and this test runs the paper's tax script under it.";

    /// <summary>True when a node executable is on PATH.</summary>
    public static bool NodeInstalled { get; } = (Environment.GetEnvironmentVariable("PATH") ?? string.Empty)
        .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
        .Any(dir => File.Exists(Path.Combine(dir.Trim('"'), OperatingSystem.IsWindows() ? "node.exe" : "node")));

    public sealed record Result(List<(string Key, decimal Amount, decimal Taxable)> Parts, decimal Tax, decimal Total);

    /// <summary>The paper's totals; each line is one item at its subtotal unless <paramref name="items"/> gives its quantity and price.</summary>
    public static Result Totals(string data, IReadOnlyList<decimal> subtotals, decimal discount, string discountMode,
        decimal fee, string feeMode, decimal shipping, decimal deposit, IReadOnlyList<bool>? kept = null,
        IReadOnlyList<(decimal Quantity, decimal Price)>? items = null)
    {
        string Num(decimal d) => d.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var lines = items ?? subtotals.Select(s => (1m, s)).ToList();
        var itemsJs = "[" + string.Join(",", lines.Select(i => $"{{qty:{Num(i.Quantity)},price:{Num(i.Price)}}}")) + "]";
        var script = "var window = {};\n" + ArgoBooks.Controls.PaperTaxScript.Source + "\n" +
                     "var data = " + data + ";\n" +
                     $"var r = window.__paperTax.totals(data, [{string.Join(",", subtotals.Select(Num))}], {Num(discount)}, '{discountMode}', {Num(fee)}, '{feeMode}', {Num(shipping)}, {Num(deposit)}, {(kept == null ? "null" : "[" + string.Join(",", kept.Select(k => k ? "true" : "false")) + "]")}, {itemsJs});\n" +
                     "console.log(JSON.stringify(r));";
        var path = Path.Combine(Path.GetTempPath(), $"argo-paper-tax-{Guid.NewGuid():N}.js");
        File.WriteAllText(path, script);
        try
        {
            using var node = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("node", $"\"{path}\"")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false
            }) ?? throw new InvalidOperationException("Node.js is needed to run the paper's script.");
            var output = node.StandardOutput.ReadToEnd();
            var error = node.StandardError.ReadToEnd();
            node.WaitForExit();
            Assert.True(node.ExitCode == 0, error);

            using var json = System.Text.Json.JsonDocument.Parse(output);
            var root = json.RootElement;
            var parts = root.GetProperty("parts").EnumerateArray()
                .Select(p => (p.GetProperty("key").GetString()!, Money(p.GetProperty("amount")), Money(p.GetProperty("taxable"))))
                .ToList();
            return new Result(parts, Money(root.GetProperty("tax")), Money(root.GetProperty("total")));
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static decimal Money(System.Text.Json.JsonElement e) => Math.Round(e.GetDecimal(), 2, MidpointRounding.AwayFromZero);
}
