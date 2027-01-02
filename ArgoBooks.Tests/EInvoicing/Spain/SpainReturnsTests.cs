using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Spain;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Core.Services.Spain;
using Xunit;

namespace ArgoBooks.Tests.EInvoicing.Spain;

/// <summary>The AEAT returns worked out from the design's two sample businesses, with the design's figures as the expected values.</summary>
public class SpainReturnsTests
{
    private static readonly SpainBooks.English T = new();

    private static SpainReturnForm Build(CompanyData data, SpainModel model, int quarter = 0) =>
        SpainReturns.Build(data, new SpainPeriod(model, 2026, quarter), T);

    private static decimal Box(SpainReturnForm form, string number) =>
        form.Sections.SelectMany(s => s.Lines).SelectMany(l => l.Boxes).First(b => b?.Number == number)!.Value;

    [Fact]
    public void Designer303_FourthQuarter_Is852_60()
    {
        var form = Build(SpainBooks.Designer(), SpainModel.M303, 4);

        Assert.Equal(852.60m, form.Result);
        Assert.Equal((5270m, 1106.70m), (Box(form, "07"), Box(form, "09")));
        Assert.Equal((-40m, -8.40m), (Box(form, "14"), Box(form, "15")));
        Assert.Equal(SpainResultKind.ToPay, form.ResultKind);
    }

    [Fact]
    public void Designer130_FourthQuarter_Is12_64_AfterTheReductionAndAnEarlierNegativeQuarter()
    {
        var data = SpainBooks.Designer();
        var form = Build(data, SpainModel.M130, 4);
        var earlierNegatives = Enumerable.Range(1, 3).Select(q => Build(data, SpainModel.M130, q).Result).Where(r => r < 0).Sum();

        Assert.Equal(16260m, Box(form, "01"));
        Assert.Equal(8242.80m, Box(form, "02"));
        Assert.Equal(8017.20m, Box(form, "03"));
        Assert.Equal(1603.44m, Box(form, "04"));
        Assert.Equal(374.70m, Box(form, "05"));
        Assert.Equal(1060.50m, Box(form, "06"));
        Assert.Equal(168.24m, Box(form, "07"));
        Assert.Equal(100m, Box(form, "13"));
        Assert.Equal(68.24m, Box(form, "14"));
        Assert.Equal(-55.60m, earlierNegatives);
        Assert.Equal(55.60m, Box(form, "15"));
        Assert.Equal(12.64m, form.Result);
    }

    [Fact]
    public void Designer_FilesA130EachQuarter_AndNoWithholdingReturns()
    {
        var codes = SpainReturns.For(SpainBooks.Designer(), 2026).Select(p => p.Code + (p.Quarter == 0 ? "" : "-" + p.Quarter));

        Assert.Equal(["303-1", "130-1", "303-2", "130-2", "303-3", "130-3", "303-4", "130-4", "390", "347"], codes);
    }

    [Fact]
    public void Shop303_FourthQuarter_Is1561_40()
    {
        var form = Build(SpainBooks.Shop(), SpainModel.M303, 4);

        Assert.Equal((2760m, 33120m), (Box(form, "07"), Box(form, "04")));
        Assert.Equal(1561.40m, form.Result);
    }

    [Fact]
    public void Shop111And115_FourthQuarter_MatchTheDesign()
    {
        var data = SpainBooks.Shop();

        var professionals = Build(data, SpainModel.M111, 4);
        var rent = Build(data, SpainModel.M115, 4);

        Assert.Equal((2m, 1650m, 247.50m), (Box(professionals, "07"), Box(professionals, "08"), professionals.Result));
        Assert.Equal((5400m, 1026m), (Box(rent, "02"), rent.Result));
    }

    [Fact]
    public void Shop390_IsTheSumOfTheFour303s()
    {
        var data = SpainBooks.Shop();

        var form = Build(data, SpainModel.M390);

        Assert.Equal(110240m, Box(form, "108"));
        Assert.Equal(11714.80m, Box(form, "47"));
        Assert.Equal(8772.70m, Box(form, "64"));
        Assert.Equal(2942.10m, form.Result);
        Assert.Equal(form.Result, Enumerable.Range(1, 4).Sum(q => Build(data, SpainModel.M303, q).Result));
    }

    [Fact]
    public void ShopYearSummaries_MatchTheDesign()
    {
        var data = SpainBooks.Shop();

        Assert.Equal(585m, Build(data, SpainModel.M190).Result);
        var rent = Build(data, SpainModel.M180);
        Assert.Equal(4104m, rent.Result);
        Assert.Equal(21600m, rent.Tables.Single().Rows.Sum(r => r[4].Amount ?? 0m));
        Assert.Equal(5m, Build(data, SpainModel.M347).Result);
    }

    [Theory]
    [InlineData(SpainModel.M111, 4, 2027, 1, 20)]
    [InlineData(SpainModel.M115, 4, 2027, 1, 20)]
    [InlineData(SpainModel.M303, 4, 2027, 2, 1)]
    [InlineData(SpainModel.M130, 4, 2027, 2, 1)]
    [InlineData(SpainModel.M390, 0, 2027, 2, 1)]
    [InlineData(SpainModel.M190, 0, 2027, 2, 1)]
    [InlineData(SpainModel.M180, 0, 2027, 2, 1)]
    [InlineData(SpainModel.M347, 0, 2027, 3, 1)]
    public void DueDates_ForThe2026Year_FollowTheAeatsCalendar(SpainModel model, int quarter, int year, int month, int day) =>
        Assert.Equal(new DateTime(year, month, day), new SpainPeriod(model, 2026, quarter).Due);

    [Fact]
    public void DirectDebit_For303And130_EndsOn27January() =>
        Assert.Equal(new DateTime(2027, 1, 27), new SpainPeriod(SpainModel.M303, 2026, 4).DebitBy);

    [Fact]
    public void Rate130_Is20PercentUntil2026()
    {
        var data = SpainBooks.Designer();

        Assert.Equal(20m, SpainReturns.Rate130(data, 2026, 16260m, new DateTime(2026, 12, 31)));
    }

    [Fact]
    public void Rate130_From2027_Is19PercentUnder250000_InTheReferenceYear()
    {
        var data = SpainBooks.Designer();
        ReferenceYear(data, 2025, 150_000m);

        Assert.Equal(19m, SpainReturns.Rate130(data, 2027, 60_000m, new DateTime(2027, 3, 31)));
    }

    [Fact]
    public void Rate130_LooksAtTheReferenceYear_NotTheCurrentOne()
    {
        var data = SpainBooks.Designer();
        data.Settings.Company.Spain!.ActivityStart = new DateTime(2020, 1, 1);
        ReferenceYear(data, 2025, 260_000m);

        Assert.Equal(20m, SpainReturns.Rate130(data, 2027, 10_000m, new DateTime(2027, 3, 31)));
    }

    [Fact]
    public void Rate130_RaisesAReferenceYearThatStartedLate_ToAFullYear()
    {
        var data = SpainBooks.Designer();
        data.Settings.Company.Spain!.ActivityStart = new DateTime(2025, 7, 1);
        ReferenceYear(data, 2025, 130_000m);

        Assert.Equal(20m, SpainReturns.Rate130(data, 2027, 10_000m, new DateTime(2027, 3, 31)));
    }

    [Fact]
    public void Rate130_IsNineteen_ForAnActivityThatBeganAfterTheReferenceYear()
    {
        var data = SpainBooks.Designer();
        data.Settings.Company.Spain!.ActivityStart = new DateTime(2026, 2, 1);

        Assert.Equal(19m, SpainReturns.Rate130(data, 2027, 400_000m, new DateTime(2027, 3, 31)));
    }

    [Fact]
    public void Rate130_WithoutBooksForTheReferenceYear_UsesThisYearsIncomeOverAFullYear()
    {
        var data = SpainBooks.Designer();

        Assert.Equal(19m, SpainReturns.Rate130(data, 2027, 60_000m, new DateTime(2027, 3, 31)));
        Assert.Equal(20m, SpainReturns.Rate130(data, 2027, 70_000m, new DateTime(2027, 3, 31)));
    }

    [Fact]
    public void Modelo130_KeepsANegativeResult_AndTakesItOffTheNextPositiveOne()
    {
        var data = Autonomo(lastYearNetIncome: 8000m);
        SpainBooks.AddInvoice(data, "F2026-0101", "CUS-ES-04", new DateTime(2026, 2, 10), [Line(150m, "ES:standard")]);
        SpainBooks.AddInvoice(data, "F2026-0102", "CUS-ES-04", new DateTime(2026, 5, 10), [Line(1250m, "ES:standard")]);

        var first = Build(data, SpainModel.M130, 1);
        var second = Build(data, SpainModel.M130, 2);

        Assert.Equal([30m, 30m, 100m, -70m, 0m, -70m, -70m], new[] { "07", "12", "13", "14", "15", "17", "19" }.Select(b => Box(first, b)));
        Assert.Equal(SpainResultKind.ToCarryForward, first.ResultKind);
        Assert.Equal([250m, 250m, 100m, 150m, 70m, 80m, 80m], new[] { "07", "12", "13", "14", "15", "17", "19" }.Select(b => Box(second, b)));
        Assert.Equal(80m, second.Result);
    }

    [Fact]
    public void IncomeAndIrpf_AreOnEachInvoicesBaseBeforeIva_AfterItsDiscount()
    {
        var data = Autonomo(lastYearNetIncome: null);
        var discounted = Coded(data, "F2026-0101", "CUS-ES-01", 1000m, discountPercent: 10m, pricesIncludeTax: false);
        var inclusive = Coded(data, "F2026-0102", "CUS-ES-04", 1210m, discountPercent: 0m, pricesIncludeTax: true);

        Assert.Equal((900m, 1000m), (SpainCompany.NetBase(discounted), SpainCompany.NetBase(inclusive)));
        Assert.Equal((900m, 63m), (discounted.Spain!.IrpfBase, discounted.Spain.IrpfAmount));
        Assert.Equal(1900m, Box(Build(data, SpainModel.M130, 1), "01"));
        var vat = Build(data, SpainModel.M303, 1);
        Assert.Equal((1900m, 399m), (Box(vat, "07"), Box(vat, "09")));
    }

    [Fact]
    public void Modelo303_PutsEachKindOfSaleAndPurchaseInItsOwnBox_AndWorksTheResultFromThem()
    {
        var data = SpainBooks.Shop();
        data.Invoices.Clear();
        data.Expenses.Clear();
        data.Revenues.Clear();
        Party(data, "CUS-US", "Blue Bottle Coffee Inc.", "United States");
        Party(data, "CUS-FR", "Brûlerie de Lyon SARL", "France");
        Party(data, "SUP-DE", "Röstmaschinen Berlin GmbH", "Germany", supplier: true);
        Party(data, "SUP-US", "Cloud Roast Software LLC", "United States", supplier: true);
        var day = new DateTime(2026, 2, 10);
        SpainBooks.AddInvoice(data, "F2026-0201", "CUS-ES-11", day, [Line(1000m, "ES:standard")]);
        SpainBooks.AddInvoice(data, "F2026-0202", "CUS-ES-11", day, [Line(500m, "ES:re")]);
        SpainBooks.AddInvoice(data, "F2026-0203", "CUS-US", day, [Line(800m, "ES:export")]);
        SpainBooks.AddInvoice(data, "F2026-0204", "CUS-FR", day, [Line(600m, "ES:export")]);
        SpainBooks.AddInvoice(data, "F2026-0205", "CUS-ES-12", day, [Line(400m, "ES:reverse-charge-sale")]);
        SpainBooks.AddInvoice(data, "F2026-0206", "CUS-ES-12", day, [Line(300m, "ES:exempt-education"), Line(100m, "ES:standard")]);
        Bill(data, "SUP-DE", day, 2000m, "ES:reverse-charge");
        Bill(data, "SUP-US", day, 1000m, "ES:reverse-charge");
        Bill(data, "SUP-ES-15", day, 100m, "ES:standard");

        var form = Build(data, SpainModel.M303, 1);

        Assert.Equal((1600m, 336m), (Box(form, "07"), Box(form, "09")));
        Assert.Equal((500m, 5.2m, 26m), (Box(form, "22"), Box(form, "23"), Box(form, "24")));
        Assert.Equal((2000m, 420m, 1000m, 210m), (Box(form, "10"), Box(form, "11"), Box(form, "12"), Box(form, "13")));
        Assert.Equal(992m, Box(form, "27"));
        Assert.Equal((1100m, 231m, 2000m, 420m, 651m), (Box(form, "28"), Box(form, "29"), Box(form, "36"), Box(form, "37"), Box(form, "45")));
        Assert.Equal((600m, 800m, 400m), (Box(form, "59"), Box(form, "60"), Box(form, "122")));
        Assert.DoesNotContain(form.Sections.SelectMany(x => x.Lines), l => l.Boxes.Any(b => b?.Number == "150"));
        Assert.Equal((341m, 341m), (Box(form, "46"), form.Result));
        Assert.Contains("300", form.Sections[0].Note);
    }

    [Fact]
    public void DocumentsInAnotherCurrency_StayOutOfTheReturns_AndTheFormSaysHowMany()
    {
        var data = SpainBooks.Designer();
        var before = Build(data, SpainModel.M303, 1);
        var dollars = SpainBooks.AddInvoice(data, "F2026-0301", "CUS-ES-01", new DateTime(2026, 3, 20), [Line(5000m, "ES:standard")]);
        dollars.OriginalCurrency = "USD";

        var after = Build(data, SpainModel.M303, 1);

        Assert.Equal((before.Result, Box(before, "07")), (after.Result, Box(after, "07")));
        Assert.Null(before.Sections[0].Note);
        Assert.Contains("(1)", after.Sections[0].Note);
        Assert.Equal(Box(Build(SpainBooks.Designer(), SpainModel.M130, 1), "06"), Box(Build(data, SpainModel.M130, 1), "06"));
    }

    private static CompanyData Autonomo(decimal? lastYearNetIncome)
    {
        var data = SpainBooks.Designer();
        data.Invoices.Clear();
        data.Expenses.Clear();
        data.CorrectionNotes = [];
        data.Settings.Company.Spain = data.Settings.Company.Spain! with { IncomeTax = SpainIncomeTax.DirectNormal, LastYearNetIncome = lastYearNetIncome };
        return data;
    }

    private static LineItem Line(decimal amount, string codeId) => new() { Description = "Servicio", Quantity = 1, UnitPrice = amount, TaxCodeId = codeId };

    private static Invoice Coded(CompanyData data, string number, string customerId, decimal amount, decimal discountPercent, bool pricesIncludeTax)
    {
        var issued = new DateTime(2026, 2, 2);
        var catalog = new TaxCodeCatalog(data, SalesTaxRulesService.Shared);
        LineItem[] lines = [Line(amount, "ES:standard")];
        var subtotal = InvoiceMath.Subtotal(lines);
        var discount = InvoiceMath.Discount(subtotal, discountPercent, true);
        var parts = InvoiceMath.TaxParts(lines, discount, 0m, 0m, code => catalog.Resolve(code, issued), pricesIncludeTax);
        var tax = TaxPartMath.Tax(parts);
        var invoice = new Invoice
        {
            Id = number, InvoiceNumber = number, CustomerId = customerId, IssueDate = issued, DueDate = issued.AddDays(30), LineItems = [.. lines],
            Subtotal = subtotal, DiscountAmount = discountPercent, DiscountIsPercent = true, TaxAmount = tax, TaxParts = parts, PricesIncludeTax = pricesIncludeTax,
            Total = subtotal - discount + (pricesIncludeTax ? 0m : tax), OriginalCurrency = "EUR", Status = InvoiceStatus.Sent
        };
        invoice.Spain = SpainCompany.Withholding(data, invoice);
        data.Invoices.Add(invoice);
        return invoice;
    }

    private static void Party(CompanyData data, string id, string name, string country, bool supplier = false)
    {
        if (supplier)
            data.Suppliers.Add(new Supplier { Id = id, Name = name, Address = new Address { Country = country } });
        else
            data.Customers.Add(new Customer { Id = id, Name = name, CompanyName = name, Address = new Address { Country = country } });
    }

    private static void Bill(CompanyData data, string supplierId, DateTime on, decimal net, string codeId)
    {
        var parts = TaxPartMath.Compute(new TaxCodeCatalog(data, SalesTaxRulesService.Shared).Resolve(codeId, on)!, net, amountIncludesTax: false);
        var tax = TaxPartMath.Tax(parts);
        data.Expenses.Add(new Expense
        {
            Id = $"EXP-ES-{data.Expenses.Count + 1:000}", SupplierId = supplierId, Date = on, Description = "Gasto", Quantity = 1, UnitPrice = net, Amount = net,
            TaxAmount = tax, TaxParts = parts, Total = net + tax, OriginalCurrency = "EUR"
        });
    }

    private static void ReferenceYear(CompanyData data, int year, decimal turnover) =>
        SpainBooks.AddInvoice(data, $"F{year}-0001", "CUS-ES-01", new DateTime(year, 6, 30),
            [new LineItem { Description = "Trabajos del año", Quantity = 1, UnitPrice = turnover, TaxCodeId = "ES:standard" }]);
}
