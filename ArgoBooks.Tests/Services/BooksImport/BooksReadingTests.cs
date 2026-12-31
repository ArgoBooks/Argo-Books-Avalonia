using ArgoBooks.Core.Services.BooksImport;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Tests.Services.SalesTax;
using Xunit;
using static ArgoBooks.Tests.Services.BooksImport.BooksImportTestKit;

namespace ArgoBooks.Tests.Services.BooksImport;

/// <summary>The pieces both readers share: amounts, dates and headings as the programs write them, and the tax codes they are matched to.</summary>
public class BooksReadingTests
{
    [Theory]
    [InlineData("$1,234.50", 1234.50)]
    [InlineData("-$1,500.00", -1500)]
    [InlineData("(45.00)", -45)]
    [InlineData("2,400.00", 2400)]
    [InlineData("12", 12)]
    public void Amounts_AreReadWithSignsAndCommas(string text, double expected)
    {
        Assert.Equal((decimal)expected, BooksTable.ParseAmount(text));
    }

    [Fact]
    public void ABlankAmount_IsNone()
    {
        Assert.Null(BooksTable.ParseAmount(" "));
    }

    [Theory]
    [InlineData("3/11/2026", true, 2026, 11, 3)]
    [InlineData("11/3/2026", false, 2026, 11, 3)]
    [InlineData("2026-11-03", true, 2026, 11, 3)]
    [InlineData("3 Nov 2026", false, 2026, 11, 3)]
    [InlineData("03/11/26", true, 2026, 11, 3)]
    public void Dates_AreReadInTheWaysTheExportsWriteThem(string text, bool dayFirst, int year, int month, int day)
    {
        Assert.Equal(new DateTime(year, month, day), BooksTable.ParseDate(text, dayFirst));
    }

    [Fact]
    public void ADateWithADayOverTwelve_SettlesTheOrderForTheFile()
    {
        Assert.True(BooksTable.DayFirst(["01/02/2026", "13/02/2026"], fallback: false));
        Assert.False(BooksTable.DayFirst(["01/02/2026", "02/13/2026"], fallback: true));
        Assert.True(BooksTable.DayFirst(["01/02/2026"], fallback: true));
    }

    [Fact]
    public void MyobGroupedHeadings_TakeTheirGroupName()
    {
        var table = Table("{}\r\nAddr 1 - Line 1\t- Line 2\t- City\tNotes\tTerms \u2013 Payment is Due\t- Balance Due Days\r\nA\tB\tC\tD\t2\t30\r\n");

        Assert.Equal(["addr1line1", "addr1line2", "addr1city", "notes", "termspaymentisdue", "termsbalanceduedays"], table.Keys);
        Assert.Equal("30", table.Text(table.Rows.Single(), "termsbalanceduedays"));
    }

    private static BooksTable Table(string text)
    {
        var path = Path.Combine(Path.GetTempPath(), "argo-books-table-" + Guid.NewGuid().ToString("N") + ".txt");
        File.WriteAllText(path, text);
        try
        {
            return BooksTable.Read(path)!;
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void ABlankLine_IsKeptAsTheStartOfTheNextTransaction()
    {
        var rows = BooksTable.ReadText("a,b\r\n1,2\r\n\r\n3,4\r\n");

        Assert.Equal(3, rows.Count);
        Assert.False(rows[1].AfterBlank);
        Assert.True(rows[2].AfterBlank);
    }

    [Fact]
    public void QuotedCells_KeepTheirCommasAndLineBreaks()
    {
        var rows = BooksTable.ReadText("a,b\r\n\"Printer paper, box\",\"two\nlines\"\r\n");

        Assert.Equal("Printer paper, box", rows[1].Cells[0]);
        Assert.Equal("two\nlines", rows[1].Cells[1]);
    }

    [Fact]
    public void HeadingKeys_ReadGstAsTaxAndHashAsNumber()
    {
        Assert.Equal("taxcode", BooksTable.Key("GST Code"));
        Assert.Equal("invoiceno", BooksTable.Key("Invoice #"));
        Assert.Equal("colastname", BooksTable.Key("Co./Last Name"));
    }

    [Fact]
    public void MyobTerms_GiveTheDueDate()
    {
        var table = Table("{}\r\nTerms \u2013 Payment is Due\t- Balance Due Days\r\n2\t30\r\n3\t5\r\n4\t10\r\n5\t15\r\n0\t0\r\n");
        var date = new DateTime(2026, 11, 20);

        Assert.Equal(new DateTime(2026, 12, 20), MyobExportReader.DueDate(table, table.Rows[0], date));
        Assert.Equal(new DateTime(2026, 12, 5), MyobExportReader.DueDate(table, table.Rows[1], date));
        Assert.Equal(new DateTime(2026, 12, 10), MyobExportReader.DueDate(table, table.Rows[2], date));
        Assert.Equal(new DateTime(2026, 12, 15), MyobExportReader.DueDate(table, table.Rows[3], date));
        Assert.Equal(date, MyobExportReader.DueDate(table, table.Rows[4], date));
    }

    [Theory]
    [InlineData(BooksSource.Xero, "AU", "Australia", "au-ato", "AUD")]
    [InlineData(BooksSource.Xero, "NZ", "New Zealand", "nz-ird", "NZD")]
    [InlineData(BooksSource.Xero, "GB", "United Kingdom", "gb-hmrc", "GBP")]
    [InlineData(BooksSource.Myob, "AU", "Australia", "au-ato", "AUD")]
    [InlineData(BooksSource.Myob, "NZ", "New Zealand", "nz-ird", "NZD")]
    public void EveryMatchedCode_IsOneArgoBooksHas(BooksSource source, string code, string country, string agency, string currency)
    {
        var catalog = new TaxCodeCatalog(Company(country, code, agency, currency), SalesTaxTestRules.Service("AU", "NZ", "GB"));
        var ids = BooksTaxCodes.MatchedIds(source, code).ToList();

        Assert.NotEmpty(ids);
        Assert.All(ids, id => Assert.NotNull(catalog.Resolve(id, new DateTime(2026, 11, 1))));
    }

    [Theory]
    [InlineData(BooksSource.Xero, "AU", "GST on Expenses", "AU:gst")]
    [InlineData(BooksSource.Xero, "AU", "INPUTTAXED", "AU:input-taxed")]
    [InlineData(BooksSource.Xero, "NZ", "15% GST on Expenses", "NZ:gst")]
    [InlineData(BooksSource.Xero, "GB", "20% (VAT on Expenses)", "GB:standard")]
    [InlineData(BooksSource.Xero, "GB", "Reverse Charge Expenses (20%)", "GB:reverse-charge-purchase")]
    [InlineData(BooksSource.Myob, "AU", "FRE", "AU:gst-free")]
    [InlineData(BooksSource.Myob, "NZ", "S15", "NZ:gst")]
    public void ProgramRates_MatchArgoBooksCodes(BooksSource source, string country, string rate, string expected)
    {
        Assert.Equal(expected, BooksTaxCodes.Match(source, country, rate));
    }

    [Fact]
    public void ARateNotKnown_IsLeftForTheAmounts()
    {
        Assert.Null(BooksTaxCodes.Match(BooksSource.Xero, "AU", "GST on Imports"));
        Assert.Null(BooksTaxCodes.Match(BooksSource.Myob, "GB", "GST"));
        Assert.Equal("AU:gst", BooksTaxCodes.Match(BooksSource.Myob, "AU", "GS1", new Dictionary<string, decimal> { ["GS1"] = 10m }));
    }
}
