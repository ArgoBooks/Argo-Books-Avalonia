using System.Text.Json;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.India;
using Xunit;

namespace ArgoBooks.Tests.Services.India;

/// <summary>
/// GST document numbering, worked through on the sample company: Deshmukh Home Furnishings issued
/// INV/26-27/0398 to INV/26-27/0461 in December 2026, credit note CN/26-27/0009, and self-invoices
/// and payment vouchers 0010 and 0011, so the Document numbers window shows 0462, 0010 and 0012 next.
/// </summary>
public class DocumentNumberingTests
{
    private static readonly DateTime December = new(2026, 12, 21);
    private static readonly DateTime Today = new(2027, 1, 15);

    private static CompanyData India(string filingMethod = "regular", bool registered = true)
    {
        var data = new CompanyData();
        data.Settings.Company.Country = "India";
        if (registered)
        {
            data.Settings.Company.SalesTaxRegistrations.Add(new TaxRegistration
            {
                Id = "REG-1", Country = "IN", AgencyId = DocumentNumbering.GstAgencyId, IsHome = true,
                Number = "27AKXPD4821M1Z6", FilingMethodId = filingMethod, YearStartMonth = 4
            });
        }
        return data;
    }

    private static Invoice Numbered(CompanyData data, IndiaDocumentKind kind, int number, DateTime date, string prefix,
        InvoiceStatus status = InvoiceStatus.Sent)
    {
        var printed = DocumentNumbering.Format(prefix + "/{FY}/{0000}", DocumentNumbering.FinancialYearOf(date), number);
        var invoice = new Invoice
        {
            Id = printed,
            InvoiceNumber = printed,
            IssueDate = date,
            Status = status,
            Series = new SeriesNumber { Kind = kind, Year = DocumentNumbering.FinancialYearOf(date), Number = number }
        };
        data.Invoices.Add(invoice);
        return invoice;
    }

    /// <summary>The sample company's December documents.</summary>
    private static CompanyData Sample()
    {
        var data = India();
        for (var n = 398; n <= 461; n++)
            Numbered(data, IndiaDocumentKind.TaxInvoice, n, December, "INV", n == 420 ? InvoiceStatus.Cancelled : InvoiceStatus.Sent);
        Numbered(data, IndiaDocumentKind.CreditNote, 9, new DateTime(2026, 12, 22), "CN");
        Numbered(data, IndiaDocumentKind.SelfInvoice, 10, new DateTime(2026, 12, 1), "SI");
        Numbered(data, IndiaDocumentKind.SelfInvoice, 11, new DateTime(2026, 12, 15), "SI");
        Numbered(data, IndiaDocumentKind.PaymentVoucher, 10, new DateTime(2026, 12, 1), "PV");
        Numbered(data, IndiaDocumentKind.PaymentVoucher, 11, new DateTime(2026, 12, 15), "PV");
        return data;
    }

    #region Patterns

    [Fact]
    public void Format_PrintsTheFinancialYearAndTheRunningNumber()
    {
        Assert.Equal("INV/26-27/0438", DocumentNumbering.Format("INV/{FY}/{0000}", 2026, 438));
        Assert.Equal("INV-2026-007", DocumentNumbering.Format("INV-{YYYY}-{000}", 2026, 7));
        Assert.Equal("CN/99-00/12", DocumentNumbering.Format("CN/{FY}/{0}", 2099, 12));
    }

    [Fact]
    public void Format_LetsTheRunningNumberGrowPastItsWidth()
    {
        Assert.Equal("INV/26-27/12345", DocumentNumbering.Format("INV/{FY}/{0000}", 2026, 12345));
    }

    [Theory]
    [InlineData(2027, 1, 15, 2026)]
    [InlineData(2027, 3, 31, 2026)]
    [InlineData(2027, 4, 1, 2027)]
    [InlineData(2026, 12, 31, 2026)]
    public void FinancialYear_RunsFromAprilToMarch(int year, int month, int day, int start)
    {
        Assert.Equal(start, DocumentNumbering.FinancialYearOf(new DateTime(year, month, day)));
    }

    [Fact]
    public void DefaultPatterns_AreTheOnesTheWindowShows()
    {
        Assert.Equal(
            ["INV/{FY}/{0000}", "BOS/{FY}/{0000}", "CN/{FY}/{0000}", "DN/{FY}/{0000}", "SI/{FY}/{0000}", "PV/{FY}/{0000}"],
            DocumentNumbering.SeriesKinds.Select(DocumentNumbering.DefaultPattern));
    }

    [Fact]
    public void APatternPastSixteenCharacters_IsRefused()
    {
        var problem = DocumentNumbering.PatternProblem("INV/{YYYY}-27/{00000}", true, 2026, 1);

        Assert.Equal(new SeriesProblem(SeriesProblemKind.TooLong, "INV/2026-27/00001", 17), problem);
    }

    [Fact]
    public void TheSamplePattern_FitsGstsSixteenCharacters()
    {
        Assert.Null(DocumentNumbering.PatternProblem("INV/{FY}/{0000}", true, 2026, 462));
        Assert.Equal(SeriesProblemKind.TooLong, DocumentNumbering.PatternProblem("INVOICE/{FY}/{0000}", true, 2026, 462)?.Kind);
    }

    [Theory]
    [InlineData("INV/{FY}")]
    [InlineData("")]
    [InlineData("INV/{0}/{00}")]
    public void APatternNeedsOneRunningNumber(string pattern)
    {
        Assert.Equal(SeriesProblemKind.NoRunningNumber, DocumentNumbering.PatternProblem(pattern, true, 2026, 1)?.Kind);
    }

    [Theory]
    [InlineData("INV #{FY}{0000}")]
    [InlineData("INV_{FY}_{0000}")]
    [InlineData("INV/{MM}/{0000}")]
    public void OnlyLettersDigitsSlashAndDash_AreAllowed(string pattern)
    {
        Assert.Equal(SeriesProblemKind.BadCharacters, DocumentNumbering.PatternProblem(pattern, true, 2026, 1)?.Kind);
    }

    [Fact]
    public void APatternWithoutAYear_IsRefusedOnlyWhenNumbersStartAgainInApril()
    {
        Assert.Equal(SeriesProblemKind.NeedsYear, DocumentNumbering.PatternProblem("INV-{0000}", true, 2026, 1)?.Kind);
        Assert.Null(DocumentNumbering.PatternProblem("INV-{0000}", false, 2026, 1));
        Assert.Null(DocumentNumbering.PatternProblem("INV-{YYYY}-{0000}", true, 2026, 1));
    }

    [Fact]
    public void PlaceholdersIgnoreCase()
    {
        Assert.Equal("INV/26-27/0001", DocumentNumbering.Format("INV/{fy}/{0000}", 2026, 1));
        Assert.Null(DocumentNumbering.PatternProblem("INV/{fy}/{0000}", true, 2026, 1));
    }

    #endregion

    #region Next numbers

    [Fact]
    public void TheSampleCompany_GetsTheNextNumbersTheWindowShows()
    {
        var numbering = new DocumentNumbering(Sample());

        Assert.Equal(
            ["INV/26-27/0462", "BOS/26-27/0001", "CN/26-27/0010", "DN/26-27/0001", "SI/26-27/0012", "PV/26-27/0012"],
            DocumentNumbering.SeriesKinds.Select(k => numbering.Peek(k, Today)));
    }

    [Fact]
    public void Claim_TakesTheNumberAndRemembersIt()
    {
        var data = Sample();
        var numbering = new DocumentNumbering(data);

        var claimed = numbering.Claim(IndiaDocumentKind.TaxInvoice, Today);

        Assert.Equal("INV/26-27/0462", claimed.Number);
        Assert.Equal(IndiaDocumentKind.TaxInvoice, claimed.Series.Kind);
        Assert.Equal(2026, claimed.Series.Year);
        Assert.Equal(462, claimed.Series.Number);
        // The invoice isn't in the books yet, as while it is being sent, but its number is not given out again.
        Assert.Equal("INV/26-27/0463", numbering.Peek(IndiaDocumentKind.TaxInvoice, Today));
    }

    [Fact]
    public void ACancelledNumber_StaysUsed()
    {
        var data = India();
        Numbered(data, IndiaDocumentKind.TaxInvoice, 1, December, "INV");
        Numbered(data, IndiaDocumentKind.TaxInvoice, 2, December, "INV", InvoiceStatus.Cancelled);

        Assert.Equal("INV/26-27/0003", new DocumentNumbering(data).Peek(IndiaDocumentKind.TaxInvoice, Today));
    }

    [Fact]
    public void NumbersStartAgainAtOneEachApril()
    {
        var data = Sample();
        var numbering = new DocumentNumbering(data);

        Assert.Equal("INV/26-27/0462", numbering.Claim(IndiaDocumentKind.TaxInvoice, new DateTime(2027, 3, 31)).Number);
        Assert.Equal("INV/27-28/0001", numbering.Claim(IndiaDocumentKind.TaxInvoice, new DateTime(2027, 4, 1)).Number);
        Assert.Equal("INV/27-28/0002", numbering.Claim(IndiaDocumentKind.TaxInvoice, new DateTime(2027, 4, 2)).Number);
        // A late invoice dated in March still follows on in the old year.
        Assert.Equal("INV/26-27/0463", numbering.Claim(IndiaDocumentKind.TaxInvoice, new DateTime(2027, 3, 31)).Number);
    }

    [Fact]
    public void WithoutTheAprilRestart_NumbersCarryOnAcrossTheYear()
    {
        var data = Sample();
        var numbering = new DocumentNumbering(data);
        numbering.SetRestartEachApril(false);

        Assert.Equal("INV/26-27/0462", numbering.Claim(IndiaDocumentKind.TaxInvoice, new DateTime(2027, 3, 31)).Number);
        Assert.Equal("INV/27-28/0463", numbering.Claim(IndiaDocumentKind.TaxInvoice, new DateTime(2027, 4, 1)).Number);
    }

    [Fact]
    public void EachKind_HasItsOwnSeries()
    {
        var numbering = new DocumentNumbering(India());

        Assert.Equal("INV/26-27/0001", numbering.Claim(IndiaDocumentKind.TaxInvoice, Today).Number);
        Assert.Equal("CN/26-27/0001", numbering.Claim(IndiaDocumentKind.CreditNote, Today).Number);
        Assert.Equal("INV/26-27/0002", numbering.Claim(IndiaDocumentKind.TaxInvoice, Today).Number);
        Assert.Equal("BOS/26-27/0001", numbering.Claim(IndiaDocumentKind.BillOfSupply, Today).Number);
    }

    [Fact]
    public void AnInvoiceWithoutGst_UsesTheTaxInvoiceSeries()
    {
        var numbering = new DocumentNumbering(India(registered: false));

        var claimed = numbering.Claim(IndiaDocumentKind.Invoice, Today);

        Assert.Equal("INV/26-27/0001", claimed.Number);
        Assert.Equal(IndiaDocumentKind.TaxInvoice, claimed.Series.Kind);
        Assert.Equal("INV/26-27/0002", numbering.Peek(IndiaDocumentKind.TaxInvoice, Today));
    }

    [Fact]
    public void ANumberAlreadyInTheBooks_IsSkipped()
    {
        var data = India();
        // Brought in from a spreadsheet with its number, so it isn't part of the series.
        data.Invoices.Add(new Invoice { Id = "INV/26-27/0001", InvoiceNumber = "INV/26-27/0001", IssueDate = December });

        Assert.Equal("INV/26-27/0002", new DocumentNumbering(data).Claim(IndiaDocumentKind.TaxInvoice, Today).Number);
    }

    [Fact]
    public void ATakenSet_KeepsABatchApartBeforeAnyIsAdded()
    {
        var data = India();
        var taken = IdGenerator.TakenSet(data.Invoices.SelectMany(i => new[] { i.Id, i.InvoiceNumber }));
        var numbering = new DocumentNumbering(data);

        var first = numbering.Claim(IndiaDocumentKind.TaxInvoice, Today, taken);
        var second = numbering.Claim(IndiaDocumentKind.TaxInvoice, Today, taken);

        Assert.Equal("INV/26-27/0001", first.Number);
        Assert.Equal("INV/26-27/0002", second.Number);
        Assert.Contains("INV/26-27/0002", taken);
    }

    [Fact]
    public void ChangingThePattern_KeepsSavedNumbersAndCarriesOnTheCount()
    {
        var data = Sample();
        var numbering = new DocumentNumbering(data);

        numbering.SetPattern(IndiaDocumentKind.TaxInvoice, "DH-{FY}-{00000}");

        Assert.Equal("DH-26-27-00462", numbering.Claim(IndiaDocumentKind.TaxInvoice, Today).Number);
        Assert.Contains(data.Invoices, i => i.InvoiceNumber == "INV/26-27/0461");
    }

    [Fact]
    public void ReleasingTheLastNumber_GivesItToTheNextDocument()
    {
        var numbering = new DocumentNumbering(Sample());
        var claimed = numbering.Claim(IndiaDocumentKind.TaxInvoice, Today);

        numbering.Release(claimed.Series);

        Assert.Equal("INV/26-27/0462", numbering.Peek(IndiaDocumentKind.TaxInvoice, Today));
    }

    [Fact]
    public void ReleasingAnEarlierNumber_ChangesNothing()
    {
        var numbering = new DocumentNumbering(Sample());
        var first = numbering.Claim(IndiaDocumentKind.TaxInvoice, Today);
        numbering.Claim(IndiaDocumentKind.TaxInvoice, Today);

        numbering.Release(first.Series);

        Assert.Equal("INV/26-27/0464", numbering.Peek(IndiaDocumentKind.TaxInvoice, Today));
    }

    [Fact]
    public void SettingTheNextNumber_MovesTheSeriesOn()
    {
        var numbering = new DocumentNumbering(Sample());

        numbering.SetNextNumber(IndiaDocumentKind.TaxInvoice, Today, 500);

        Assert.Equal("INV/26-27/0500", numbering.Claim(IndiaDocumentKind.TaxInvoice, Today).Number);
        Assert.Equal("INV/26-27/0501", numbering.Peek(IndiaDocumentKind.TaxInvoice, Today));
    }

    [Fact]
    public void ANextNumberAlreadyUsed_IsRefused()
    {
        var numbering = new DocumentNumbering(Sample());

        Assert.Equal(new SeriesProblem(SeriesProblemKind.AlreadyUsed, "INV/26-27/0461"),
            numbering.NextNumberProblem(IndiaDocumentKind.TaxInvoice, Today, 461));
    }

    [Fact]
    public void ANextNumberBeforeTheLastOneUsed_IsRefused()
    {
        var numbering = new DocumentNumbering(Sample());

        Assert.Equal(new SeriesProblem(SeriesProblemKind.BeforeLastUsed, "INV/26-27/0461"),
            numbering.NextNumberProblem(IndiaDocumentKind.TaxInvoice, Today, 300));
        Assert.Equal(SeriesProblemKind.NumberTooSmall, numbering.NextNumberProblem(IndiaDocumentKind.TaxInvoice, Today, 0)?.Kind);
        Assert.Null(numbering.NextNumberProblem(IndiaDocumentKind.TaxInvoice, Today, 462));
    }

    [Fact]
    public void LastYearsNumbers_DontStopANextNumberThisYear()
    {
        var numbering = new DocumentNumbering(Sample());

        Assert.Null(numbering.NextNumberProblem(IndiaDocumentKind.TaxInvoice, new DateTime(2027, 4, 1), 1));
    }

    #endregion

    #region Which documents

    [Theory]
    [InlineData("regular", true, IndiaDocumentKind.TaxInvoice)]
    [InlineData("composition", true, IndiaDocumentKind.BillOfSupply)]
    [InlineData("regular", false, IndiaDocumentKind.Invoice)]
    public void ANewInvoice_FollowsTheGstRegistration(string filingMethod, bool registered, IndiaDocumentKind kind)
    {
        Assert.Equal(kind, new DocumentNumbering(India(filingMethod, registered)).KindForNewInvoice());
    }

    [Fact]
    public void OnlyAnIndianCompany_UsesSeries()
    {
        var canada = new CompanyData();
        canada.Settings.Company.Country = "Canada";

        Assert.NotNull(DocumentNumbering.For(India()));
        Assert.Null(DocumentNumbering.For(canada));
        Assert.Null(DocumentNumbering.For(new CompanyData()));
    }

    [Fact]
    public void NumberedDocuments_ListEveryNumberWithItsCancellation()
    {
        var documents = new DocumentNumbering(Sample()).NumberedDocuments()
            .Where(d => d.Series.Kind == IndiaDocumentKind.TaxInvoice).ToList();

        Assert.Equal(64, documents.Count);
        Assert.Equal("INV/26-27/0398", documents.MinBy(d => d.Series.Number)!.Number);
        Assert.Equal("INV/26-27/0461", documents.MaxBy(d => d.Series.Number)!.Number);
        Assert.Equal(63, documents.Count(d => !d.IsCancelled));
    }

    [Fact]
    public void Cancelling_KeepsTheDocumentAndItsNumber_AndUndoPutsItBack()
    {
        var data = Sample();
        var invoice = data.Invoices.First(i => i.InvoiceNumber == "INV/26-27/0438");

        var undo = DocumentNumbering.Cancel(invoice);

        Assert.Equal(InvoiceStatus.Cancelled, invoice.Status);
        Assert.Equal("Cancelled", invoice.History.Last().Action);
        Assert.Contains(invoice, data.Invoices);
        Assert.True(DocumentNumbering.CancelsInsteadOfDeleting(invoice));

        undo();

        Assert.Equal(InvoiceStatus.Sent, invoice.Status);
        Assert.Empty(invoice.History);
    }

    [Fact]
    public void AnInvoiceOutsideASeries_IsDeletedAsBefore()
    {
        Assert.False(DocumentNumbering.CancelsInsteadOfDeleting(new Invoice { Id = "INV-2026-00001" }));
    }

    #endregion

    #region Invoices numbered through IdGenerator

    [Fact]
    public void AnIndianInvoice_TakesItsSeriesNumberAsIdAndNumber()
    {
        var data = Sample();
        var ids = new IdGenerator(data);

        Assert.Equal(("INV/26-27/0462", "INV/26-27/0462"), ids.PeekNextInvoice(Today));
        var id = ids.NextInvoiceId(issueDate: Today);

        Assert.Equal("INV/26-27/0462", id);
        Assert.Equal("INV/26-27/0462", ids.NextInvoiceNumber());
        Assert.Equal(462, ids.LastInvoiceSeries!.Number);
        Assert.Equal(0, data.IdCounters.Invoice);
    }

    [Fact]
    public void ACompositionDealersInvoice_IsABillOfSupply()
    {
        var ids = new IdGenerator(India("composition"));

        Assert.Equal("BOS/26-27/0001", ids.NextInvoiceId(issueDate: Today));
        Assert.Equal(IndiaDocumentKind.BillOfSupply, ids.LastInvoiceSeries!.Kind);
    }

    [Fact]
    public void AnotherCountrysInvoice_IsNumberedAsBefore()
    {
        var data = new CompanyData();
        data.Settings.Company.Country = "Canada";
        var ids = new IdGenerator(data);
        var year = DateTime.UtcNow.Year;

        Assert.Equal($"INV-{year}-00001", ids.NextInvoiceId(issueDate: Today));
        Assert.Equal($"#INV-{year}-00001", ids.NextInvoiceNumber());
        Assert.Null(ids.LastInvoiceSeries);
        Assert.Null(data.Settings.DocumentSeries);
    }

    [Fact]
    public void ReleasingAnIndianInvoice_GivesItsNumberBack()
    {
        var data = Sample();
        var ids = new IdGenerator(data);
        var invoice = new Invoice { Id = ids.NextInvoiceId(issueDate: Today), Series = ids.LastInvoiceSeries };

        ids.ReleaseInvoiceNumber(invoice);

        Assert.Equal("INV/26-27/0462", new IdGenerator(data).NextInvoiceId(issueDate: Today));
    }

    [Fact]
    public void AQuoteConvertedByAnIndianBusiness_GetsASeriesNumber()
    {
        var data = Sample();

        var invoice = QuoteConversionService.BuildDraftInvoice(new Quote { Id = "QUO-1", CustomerId = "CUS-1" }, data, Today);

        Assert.Equal("INV/26-27/0462", invoice.Id);
        Assert.Equal("INV/26-27/0462", invoice.InvoiceNumber);
        Assert.Equal(462, invoice.Series!.Number);
    }

    [Fact]
    public void ARecurringInvoice_TakesANewSeriesNumberForItsOwnDate()
    {
        var data = Sample();
        var template = new Invoice
        {
            Id = "INV/26-27/0461", InvoiceNumber = "INV/26-27/0461", CustomerId = "CUS-1",
            Series = new SeriesNumber { Kind = IndiaDocumentKind.TaxInvoice, Year = 2026, Number = 461 }
        };
        var schedule = new RecurringInvoice { Id = "REC-INV-00001", CustomerId = "CUS-1", Template = template };

        var invoice = RecurringInvoiceService.CloneInvoiceFrom(schedule, new DateTime(2027, 4, 1), data, new IdGenerator(data));

        Assert.Equal("INV/27-28/0001", invoice.InvoiceNumber);
        Assert.Equal(2027, invoice.Series!.Year);
        Assert.Equal(1, invoice.Series.Number);
    }

    #endregion

    #region Saving

    [Fact]
    public void TheSeriesAndTheirPlace_SurviveSaving()
    {
        var data = Sample();
        var numbering = new DocumentNumbering(data);
        numbering.Claim(IndiaDocumentKind.TaxInvoice, Today);
        numbering.SetPattern(IndiaDocumentKind.CreditNote, "CRN/{FY}/{000}");

        var json = JsonSerializer.Serialize(data);
        var loaded = JsonSerializer.Deserialize<CompanyData>(json)!;
        var reloaded = new DocumentNumbering(loaded);

        Assert.Contains("\"kind\":\"TaxInvoice\"", json);
        Assert.Equal("INV/26-27/0463", reloaded.Peek(IndiaDocumentKind.TaxInvoice, Today));
        Assert.Equal("CRN/26-27/010", reloaded.Peek(IndiaDocumentKind.CreditNote, Today));
        Assert.Equal(438, loaded.Invoices.First(i => i.InvoiceNumber == "INV/26-27/0438").Series!.Number);
    }

    [Fact]
    public void AnInvoiceOutsideASeries_SavesNoSeries()
    {
        var json = JsonSerializer.Serialize(new Invoice { Id = "INV-2026-00001" });

        Assert.DoesNotContain("\"series\"", json);
    }

    #endregion
}
