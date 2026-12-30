using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.India;
using Xunit;
using static ArgoBooks.Tests.Services.India.Gstr1SampleBooks;
using static ArgoBooks.Tests.Services.India.IndiaSampleBooks;

namespace ArgoBooks.Tests.Services.India;

/// <summary>Changes after filing GSTR-1 (S17): the sample shop's December, filed on 10 January 2027, looked at on 15 January.</summary>
public class Gstr1AmendmentsTests
{
    internal static readonly DateTime FiledOn = new(2027, 1, 10);
    internal const string Sharma = "CUS-SHARMA";

    /// <summary>Section 3's December with INV/26-27/0430 a ₹16,000 counter sale at 18% on 14 December, so the totals stay section 3's.</summary>
    internal static CompanyData S17Books()
    {
        var data = DecemberBooks();
        var target = Invoice(data, 430);
        var chairAndStools = Invoice(data, 413);
        var fitting = Invoice(data, 461);
        var curtains = target.LineItems.ToList();
        Relines(target, [.. chairAndStools.LineItems, .. fitting.LineItems]);
        Relines(chairAndStools, curtains);
        target.IssueDate = new DateTime(2026, 12, 14);
        fitting.Status = InvoiceStatus.Cancelled;
        data.Customers.Add(new Customer
        {
            Id = Sharma, Name = "Sharma Interiors Pvt Ltd", TaxNumber = "27AAQCS5512K1ZW",
            Address = new Address { City = "Pune", State = "MH", Country = "India" }
        });
        return data;
    }

    internal static Invoice Invoice(CompanyData data, int number) => data.Invoices.Single(i => i.InvoiceNumber == $"INV/26-27/{number:D4}");

    private static void Relines(Invoice invoice, List<LineItem> lines)
    {
        invoice.LineItems = lines;
        invoice.Subtotal = lines.Sum(l => l.Subtotal);
        invoice.Total = lines.Sum(l => Math.Round(l.Subtotal * (1m + (IndiaInvoices.RateInCode(l.TaxCodeId) ?? 0m) / 100m), 2));
        invoice.Balance = invoice.Total;
    }

    internal static GstReturnEntry Entry(CompanyData data, string returnId = Gstr1.ReturnId, DateTime? today = null) =>
        GstReturnList.For(data, Registration(data), new DateTime(2026, 4, 1), today ?? GstReturnListTests.Today, GstReturnListTests.Rules, new GstReturnBooks())
            .Single(e => e.Return.Rule.Id == returnId && e.Return.PeriodStart == December);

    internal static void File(CompanyData data, string returnId, DateTime filedOn, DateTime? today = null)
    {
        var entry = Entry(data, returnId, today);
        var (filed, payment) = GstFilings.Record(data, entry.Registration, entry.Return, entry.Figures,
            new GstFilingDetails(filedOn, "AA2712260012345"), rules: GstReturnListTests.Rules);
        GstFilings.Add(data, filed, payment);
    }

    /// <summary>The books with December's GSTR-1 filed on 10 January.</summary>
    internal static CompanyData Filed(CompanyData? data = null)
    {
        data ??= S17Books();
        File(data, Gstr1.ReturnId, FiledOn, FiledOn.AddDays(1));
        return data;
    }

    private static Gstr1AmendmentPlan Plan(CompanyData data, DateTime? today = null) =>
        Gstr1Amendments.For(data, Entry(data, today: today), today ?? GstReturnListTests.Today, GstReturnListTests.Rules)!;

    [Fact(DisplayName = "S17: a customer GSTIN added to a filed consumer sale moves it from 7 to 4A, waits for the next GSTR-1, and leaves the tax at ₹2,16,050")]
    public void GstinAdded_GoesInTheNextGstr1()
    {
        var data = Filed();
        Invoice(data, 430).CustomerId = Sharma;

        Assert.Equal(1, Entry(data).ChangeCount);
        var plan = Plan(data);
        var change = Assert.Single(plan.Changes);

        Assert.Equal(Gstr1AState.Open, plan.State);
        Assert.Equal(new DateTime(2027, 1, 11), plan.OpensOn);
        Assert.Equal((Gstr1ChangeKind.GstinAdded, "7", "4A"), (change.Kind, change.FromTable, change.ToTable));
        Assert.Equal(("INV/26-27/0430", new DateTime(2026, 12, 14), "Sharma Interiors Pvt Ltd"), (change.Number, change.Date, change.Customer));
        Assert.Equal((Gstr1AmendIn.NextGstr1, Gstr1Amendments.GstinReason), (change.AmendIn, change.Reason));
        Assert.Null(change.Filed!.Gstin);
        Assert.Equal("27AAQCS5512K1ZW", change.Now!.Gstin);
        Assert.Equal((16_000m, 1_440m), (change.Now.Lines.Sum(l => l.Taxable), change.Now.Lines.Sum(l => l.Cgst)));
        Assert.Equal((2_16_050m, 2_16_050m), (plan.TaxAsFiled, plan.TaxNow));
        Assert.Empty(plan.In(Gstr1AmendIn.Gstr1A));

        var table7 = Assert.Single(plan.B2cs(Gstr1AmendIn.NextGstr1));
        Assert.Equal(("27", true), (table7.PlaceOfSupply, table7.WasReported));
        var line = Assert.Single(table7.Lines);
        Assert.Equal((18m, 5_40_000m, 48_600m, 5_24_000m, 47_160m), (line.Rate, line.FromTaxable, line.FromTax.Cgst, line.ToTaxable, line.ToTax.Cgst));
        Assert.Equal(
        [
            (true, "9401", 14_400m), (true, "9987", 1_600m), (false, "9401", -14_400m), (false, "9987", -1_600m)
        ], plan.Hsn(Gstr1AmendIn.NextGstr1).Select(h => (h.ToBusinesses, h.Hsn, h.Taxable)));
    }

    [Fact(DisplayName = "An amount changed on an invoice to a business goes in GSTR-1A, with the tax it adds")]
    public void AmountChanged_GoesInGstr1A()
    {
        var data = Filed();
        var cafe = Invoice(data, 438);
        cafe.LineItems.Add(Line(data, Lamp, 1));

        var plan = Plan(data);
        var change = Assert.Single(plan.Changes);

        Assert.Equal((Gstr1ChangeKind.AmountChanged, "4A", "4A", Gstr1AmendIn.Gstr1A), (change.Kind, change.FromTable, change.ToTable, change.AmendIn));
        Assert.Null(change.Reason);
        Assert.Equal((2_16_050m, 2_16_626m), (plan.TaxAsFiled, plan.TaxNow));
        Assert.Empty(plan.B2cs(Gstr1AmendIn.Gstr1A));
        var hsn = Assert.Single(plan.Hsn(Gstr1AmendIn.Gstr1A));
        Assert.Equal((true, "9405", 18m, 3_200m, 288m), (hsn.ToBusinesses, hsn.Hsn, hsn.Rate, hsn.Taxable, hsn.Tax.Cgst));
    }

    [Fact(DisplayName = "A new invoice, a cancelled one and a counter sale's new price all go in GSTR-1A; the counter sale moves table 7's line")]
    public void NewCancelledAndCounterSale_GoInGstr1A()
    {
        var data = Filed();
        Sale(data, 462, 30, Kothari, Line(data, Chair, 2));
        Invoice(data, 457).Status = InvoiceStatus.Cancelled;
        var table = Invoice(data, 442);
        table.LineItems[0].UnitPrice = 36_000m;

        var plan = Plan(data);

        Assert.Equal(
        [
            ("INV/26-27/0442", Gstr1ChangeKind.AmountChanged, "7", "7"),
            ("INV/26-27/0457", Gstr1ChangeKind.Removed, "4A", ""),
            ("INV/26-27/0462", Gstr1ChangeKind.NewDocument, "", "4A"),
        ], plan.Changes.Select(c => (c.Number, c.Kind, c.FromTable, c.ToTable)));
        Assert.All(plan.Changes, c => Assert.Equal(Gstr1AmendIn.Gstr1A, c.AmendIn));
        Assert.Equal(("Kothari Developers LLP", new DateTime(2026, 12, 29)), (plan.Changes[1].Customer, plan.Changes[1].Date));
        var line = Assert.Single(Assert.Single(plan.B2cs(Gstr1AmendIn.Gstr1A)).Lines);
        Assert.Equal((5_40_000m, 5_38_000m), (line.FromTaxable, line.ToTaxable));
    }

    [Fact(DisplayName = "A consumer sale sent to another state changes its place of supply and moves table 7 between states")]
    public void PlaceChanged_MovesTable7BetweenStates()
    {
        var data = Filed();
        data.GetCustomer(GoaHome)!.Address = new Address { City = "Surat", State = "GJ", Country = "India" };

        var plan = Plan(data);
        var change = Assert.Single(plan.Changes);

        Assert.Equal((Gstr1ChangeKind.PlaceChanged, "30", "24", Gstr1AmendIn.Gstr1A), (change.Kind, change.Filed!.PlaceOfSupply, change.Now!.PlaceOfSupply, change.AmendIn));
        Assert.Equal([("24", true), ("30", true)], plan.B2cs(Gstr1AmendIn.Gstr1A).Select(a => (a.PlaceOfSupply, a.WasReported)));
    }

    [Fact(DisplayName = "A filed invoice given a new number or a new date in the month is a change, for table 9A of GSTR-1A while it is open")]
    public void NumberOrDateChanged_IsAChange()
    {
        var data = Filed();
        Invoice(data, 438).InvoiceNumber = "INV/26-27/0438A";
        Invoice(data, 405).IssueDate = new DateTime(2026, 12, 6);

        Assert.Equal(2, Entry(data).ChangeCount);
        var plan = Plan(data);

        Assert.Equal(
        [
            ("INV/26-27/0405", new DateTime(2026, 12, 6), "INV/26-27/0405", new DateTime(2026, 12, 5)),
            ("INV/26-27/0438A", new DateTime(2026, 12, 21), "INV/26-27/0438", new DateTime(2026, 12, 21)),
        ], plan.Changes.Select(c => (c.Number, c.Date!.Value, c.Filed!.Number, c.Filed.Date!.Value)));
        Assert.All(plan.Changes, c => Assert.Equal((Gstr1ChangeKind.NumberOrDateChanged, Gstr1AmendIn.Gstr1A, "4A"), (c.Kind, c.AmendIn, c.ToTable)));
        Assert.Equal((2_16_050m, 2_16_050m), (plan.TaxAsFiled, plan.TaxNow));
        Assert.Empty(plan.Hsn(Gstr1AmendIn.Gstr1A));
    }

    [Fact(DisplayName = "A counter sale's number isn't reported, so changing it changes nothing; nor does a new number against a filing kept without numbers")]
    public void NumberOrDate_ComparedOnlyWhereReportedAndKept()
    {
        var data = Filed();
        Invoice(data, 442).InvoiceNumber = "INV/26-27/0442A";
        Assert.Equal(0, Entry(data).ChangeCount);

        foreach (var facts in data.GstFiledReturns!.Single(f => f.ReturnId == Gstr1.ReturnId).Lines.Select(l => l.Facts).OfType<GstFiledFacts>())
        {
            facts.Number = null;
            facts.Date = null;
        }

        Invoice(data, 438).InvoiceNumber = "INV/26-27/0438A";
        Invoice(data, 405).IssueDate = new DateTime(2026, 12, 6);

        Assert.Equal(0, Entry(data).ChangeCount);
        Assert.Empty(Plan(data).Changes);
    }

    [Fact(DisplayName = "GSTR-1A opens on the GSTR-1 due date when GSTR-1 was filed early, and closes once GSTR-3B is filed")]
    public void Window_OpensOnTheDueDate_ClosesWithGstr3b()
    {
        var data = S17Books();
        File(data, Gstr1.ReturnId, new DateTime(2027, 1, 9), new DateTime(2027, 1, 10));
        Invoice(data, 438).LineItems.Add(Line(data, Lamp, 1));

        var early = Plan(data, new DateTime(2027, 1, 10));
        Assert.Equal((Gstr1AState.NotOpenYet, new DateTime(2027, 1, 11)), (early.State, early.OpensOn));
        Assert.Equal(Gstr1AmendIn.Gstr1A, Assert.Single(early.Changes).AmendIn);

        File(data, "gstr-3b", new DateTime(2027, 1, 18));
        var closed = Plan(data);
        Assert.Equal(Gstr1AState.Closed, closed.State);
        var change = Assert.Single(closed.Changes);
        Assert.Equal((Gstr1AmendIn.NextGstr1, null), (change.AmendIn, change.Reason));
    }

    [Fact(DisplayName = "Filing GSTR-1A keeps a copy with what it took; the GSTIN left for the next GSTR-1 still counts until it is marked as amended")]
    public void RecordingGstr1A_ThenTheAmendments()
    {
        var data = Filed();
        Invoice(data, 430).CustomerId = Sharma;
        Invoice(data, 438).LineItems.Add(Line(data, Lamp, 1));
        Assert.Equal(2, Entry(data).ChangeCount);

        var plan = Plan(data);
        var gstr1a = Gstr1Amendments.Record(data, plan, Gstr1AmendIn.Gstr1A, new GstFilingDetails(new DateTime(2027, 1, 16), " AA2701270054321 "));
        GstFilings.Add(data, gstr1a, null);

        Assert.Equal((Gstr1Amendments.Gstr1AId, "GSTR-1A", "AA2701270054321", 2_16_626m), (gstr1a.ReturnId, gstr1a.Name, gstr1a.Arn, gstr1a.Amount));
        Assert.Equal(1, Entry(data).ChangeCount);
        var after = Plan(data);
        Assert.Equal((Gstr1AState.Filed, gstr1a), (after.State, after.Gstr1AFiled));
        Assert.Equal(("INV/26-27/0430", Gstr1AmendIn.NextGstr1), (Assert.Single(after.Changes).Number, after.Changes[0].AmendIn));

        // Taking the GSTIN off again leaves nothing changed, as the copy's totals moved with GSTR-1A.
        Invoice(data, 430).CustomerId = WalkIn;
        Assert.Equal(0, Entry(data).ChangeCount);
        Invoice(data, 430).CustomerId = Sharma;

        var amended = Gstr1Amendments.Record(data, Plan(data), Gstr1AmendIn.NextGstr1, new GstFilingDetails(new DateTime(2027, 2, 10)));
        GstFilings.Add(data, amended, null);

        Assert.Equal((Gstr1Amendments.AmendedId, (string?)null), (amended.ReturnId, amended.Arn));
        Assert.Equal(0, Entry(data).ChangeCount);
        Assert.Equal(Gstr1AState.Filed, Plan(data).State);
        Assert.Empty(Plan(data).Changes);
    }

    [Fact(DisplayName = "A GSTR-1A copy kept for an earlier filing of the same month doesn't count once GSTR-1 is filed again")]
    public void CopiesBelongToTheirOwnFiling()
    {
        var data = Filed();
        var gstr1 = data.GstFiledReturns!.Single(f => f.ReturnId == Gstr1.ReturnId);
        Invoice(data, 438).LineItems.Add(Line(data, Lamp, 1));
        var copy = Gstr1Amendments.Record(data, Plan(data), Gstr1AmendIn.Gstr1A, new GstFilingDetails(new DateTime(2027, 1, 16)));
        GstFilings.Add(data, copy, null);
        Assert.Same(copy, Gstr1Amendments.LatestCopy(data, gstr1));

        GstFilings.Remove(data, gstr1, null);
        Invoice(data, 438).LineItems.RemoveAt(Invoice(data, 438).LineItems.Count - 1);
        File(data, Gstr1.ReturnId, new DateTime(2027, 1, 12));
        var again = data.GstFiledReturns!.Single(f => f.ReturnId == Gstr1.ReturnId);

        Assert.Same(again, Gstr1Amendments.LatestCopy(data, again));
        Assert.Equal(0, Entry(data).ChangeCount);
    }
}
