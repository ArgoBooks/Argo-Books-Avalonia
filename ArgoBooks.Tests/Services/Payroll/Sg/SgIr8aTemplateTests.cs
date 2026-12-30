using System.IO.Compression;
using System.Net;
using System.Text;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll.Sg;
using ArgoBooks.Core.Models.Payroll.Sg.Rates;
using ArgoBooks.Core.Services.Payroll.Sg;
using ClosedXML.Excel;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Sg;

/// <summary>IRAS's IR8A import workbook is fetched, checked against the edition and filled with the sample company, leaving the rest of the workbook as IRAS made it.</summary>
public class SgIr8aTemplateTests : IDisposable
{
    private static readonly string[] GreyColumns = ["T", "W", "Y", "AE", "AF", "AG", "AH"];

    private readonly string _cache = Path.Combine(Path.GetTempPath(), $"argo-sg-ir8a-{Guid.NewGuid():N}");

    private static SgIr8aRules Rules => SgIr8aTestWorkbook.Rules;

    public void Dispose()
    {
        if (Directory.Exists(_cache))
        {
            Directory.Delete(_cache, recursive: true);
        }

        GC.SuppressFinalize(this);
    }

    [Fact]
    public void Fill_SampleYear_WritesRowsSixToTwelve()
    {
        byte[] file = Assert.Single(SgIr8aTemplate.Fill(SgIr8aTestWorkbook.Build(), SgIr8a.For(SgIr8aSampleCompany.Build(), 2026), Rules));

        using XLWorkbook book = Open(file);
        IXLWorksheet ws = book.Worksheet(SgIr8aTemplate.Ir8aSheet);
        Assert.Equal([1d, 2d, 3d, 4d, 5d, 6d, 7d], Enumerable.Range(6, 7).Select(r => ws.Cell(r, 1).GetDouble()));
        Assert.True(ws.Cell("A13").Value.IsBlank);

        Assert.Equal("NRIC", ws.Cell("B6").GetString());
        Assert.Equal("S7812345A", ws.Cell("C6").GetString());
        Assert.Equal("Farah Rahman", ws.Cell("D6").GetString());
        Assert.Equal("Female", ws.Cell("E6").GetString());
        Assert.Equal("1978-03-14", ws.Cell("F6").GetString());
        Assert.Equal("Managing director", ws.Cell("G6").GetString());
        Assert.Equal("Local Address", ws.Cell("H6").GetString());
        Assert.Equal("Blk 5 Jalan Sultan, #04-12", ws.Cell("I6").GetString());
        Assert.Equal("199005", ws.Cell("J6").GetString());
        Assert.Equal("DBS/POSB", ws.Cell("N6").GetString());
        Assert.Equal(XLDataType.Number, ws.Cell("O6").DataType);
        Assert.Equal(108_000d, ws.Cell("O6").GetDouble());
        Assert.Equal(9_000d, ws.Cell("P6").GetDouble());
        Assert.Equal(20_400d, ws.Cell("AO6").GetDouble());
        Assert.Equal(97d, ws.Cell("AP6").GetDouble());
        Assert.Equal(194d, ws.Cell("AQ6").GetDouble());
        Assert.Equal(0d, ws.Cell("AD6").GetDouble());
        Assert.Equal(0d, ws.Cell("AR6").GetDouble());
        Assert.True(ws.Cell("U6").Value.IsBlank);
        Assert.True(ws.Cell("R6").Value.IsBlank);
        Assert.True(ws.Cell("Q6").Value.IsBlank);

        Assert.Equal(1_800d, ws.Cell("U8").GetDouble());
        Assert.Equal(28_988d, ws.Cell("O9").GetDouble());
        Assert.Equal("2026-07-01", ws.Cell("L10").GetString());
        Assert.Equal("310123", ws.Cell("J10").GetString());
        Assert.Equal("OCBC", ws.Cell("N10").GetString());
        Assert.Equal(2_800d, ws.Cell("AO10").GetDouble());
        Assert.True(ws.Cell("H7").Value.IsBlank);
        Assert.Equal("FIN", ws.Cell("B12").GetString());
        Assert.Equal(22_021d, ws.Cell("O12").GetDouble());
        Assert.True(ws.Cell("AO12").Value.IsBlank);
        Assert.Equal(38d, ws.Cell("AQ12").GetDouble());

        Assert.Equal("version 1.0", ws.Cell("A1").GetString());
        Assert.Equal(Rules.Headers, Enumerable.Range(1, 44).Select(c => ws.Cell(5, c).GetString()));
        Assert.True(HasIdTypeList(ws));
        foreach (string column in GreyColumns)
        {
            Assert.All(Enumerable.Range(6, 7), row => Assert.True(ws.Cell(column + row).Value.IsBlank));
        }
    }

    [Fact]
    public void Fill_EmployeeOnIr21_IsLeftOut()
    {
        CompanyData data = SgIr8aSampleCompany.Build();
        data.Employees.Single(e => e.Id == "EMP-007").Sg!.Leaving = SgIr8aSampleCompany.RizalLeaving(filedOn: new DateTime(2027, 1, 20), includes: [2026]);

        byte[] file = Assert.Single(SgIr8aTemplate.Fill(SgIr8aTestWorkbook.Build(), SgIr8a.For(data, 2026), Rules));

        using XLWorkbook book = Open(file);
        IXLWorksheet ws = book.Worksheet(SgIr8aTemplate.Ir8aSheet);
        Assert.Equal(6d, ws.Cell("A11").GetDouble());
        Assert.True(ws.Cell("A12").Value.IsBlank);
        Assert.DoesNotContain(Enumerable.Range(6, 200), row => ws.Cell(row, 3).GetString() == "G5123456T");
    }

    [Fact]
    public void Fill_201Employees_MakesFilesOf200And1()
    {
        SgIr8aFigures farah = SgIr8a.For(SgIr8aSampleCompany.Build(), 2026)[0];
        List<SgIr8aFigures> rows = Enumerable.Range(1, 201).Select(i => farah with { EmployeeId = $"E{i}", IdNumber = $"S{i:0000000}A" }).ToList();

        IReadOnlyList<byte[]> files = SgIr8aTemplate.Fill(SgIr8aTestWorkbook.Build(), rows, Rules);

        Assert.Equal(2, files.Count);
        using XLWorkbook first = Open(files[0]);
        IXLWorksheet one = first.Worksheet(SgIr8aTemplate.Ir8aSheet);
        Assert.Equal(200d, one.Cell("A205").GetDouble());
        Assert.Equal("S0000200A", one.Cell("C205").GetString());
        Assert.True(one.Cell("A206").Value.IsBlank);
        using XLWorkbook second = Open(files[1]);
        IXLWorksheet two = second.Worksheet(SgIr8aTemplate.Ir8aSheet);
        Assert.Equal(1d, two.Cell("A6").GetDouble());
        Assert.Equal("S0000201A", two.Cell("C6").GetString());
        Assert.True(two.Cell("A7").Value.IsBlank);
    }

    [Fact]
    public void Fill_NobodyToFile_MakesNoFile() =>
        Assert.Empty(SgIr8aTemplate.Fill(SgIr8aTestWorkbook.Build(), [], Rules));

    [Fact]
    public void Fill_Benefits_GoOnTheAppendix8ASheets()
    {
        CompanyData data = SgIr8aSampleCompany.Build();
        SgYearBenefits housing = SgIr8aSampleCompany.Housing();
        housing.ClubFees = 1_500m;
        data.Employees.Single(e => e.Id == "EMP-002").Sg!.Benefits.Add(housing);

        byte[] file = Assert.Single(SgIr8aTemplate.Fill(SgIr8aTestWorkbook.Build(), SgIr8a.For(data, 2026), Rules, SgIr8a.Benefits(data, 2026)));

        using XLWorkbook book = Open(file);
        IXLWorksheet places = book.Worksheet(SgIr8aTemplate.AccommodationSheet);
        Assert.Equal("NRIC", places.Cell("A2").GetString());
        Assert.Equal("S8023456B", places.Cell("B2").GetString());
        Assert.Equal("1", places.Cell("C2").GetString());
        Assert.Equal("Blk 88 Tiong Bahru Road, #10-21", places.Cell("D2").GetString());
        Assert.Equal("2026-01-01", places.Cell("E2").GetString());
        Assert.Equal("2026-12-31", places.Cell("F2").GetString());
        Assert.True(places.Cell("G2").Value.IsBlank);
        Assert.Equal(2d, places.Cell("H2").GetDouble());
        Assert.Equal(24_000d, places.Cell("L2").GetDouble());
        Assert.Equal(6_000d, places.Cell("N2").GetDouble());
        Assert.Equal(1_200d, places.Cell("P2").GetDouble());
        Assert.True(places.Cell("A3").Value.IsBlank);

        IXLWorksheet others = book.Worksheet(SgIr8aTemplate.HotelSheet);
        Assert.Equal("S8023456B", others.Cell("B2").GetString());
        Assert.Equal(1_500d, others.Cell("L2").GetDouble());
        Assert.True(others.Cell("D2").Value.IsBlank);
        Assert.True(others.Cell("A3").Value.IsBlank);
    }

    [Fact]
    public void LayoutProblem_TestWorkbook_IsNone() => Assert.Null(SgIr8aTemplate.LayoutProblem(SgIr8aTestWorkbook.Build(), Rules));

    [Theory]
    [InlineData("IR8A", "O5", "a) Gross Salary, Fees")]
    [InlineData("IR8A", "A1", "version 1.1")]
    [InlineData("IR8A", "AS5", "New column")]
    [InlineData("Appendix 8A(Accommodation)", "L1", "2d. Taxable Value of Residence")]
    public void LayoutProblem_ChangedCell_NamesIt(string sheet, string cell, string text)
    {
        byte[] changed = SgIr8aTestWorkbook.Build(b => b.Worksheet(sheet).Cell(cell).Value = text);

        Assert.Contains(cell, SgIr8aTemplate.LayoutProblem(changed, Rules));
    }

    [Fact]
    public void LayoutProblem_MissingSheet_NamesIt()
    {
        byte[] changed = SgIr8aTestWorkbook.Build(b => b.Worksheet(SgIr8aTemplate.HotelSheet).Delete());

        Assert.Contains(SgIr8aTemplate.HotelSheet, SgIr8aTemplate.LayoutProblem(changed, Rules));
    }

    [Fact]
    public void LayoutProblem_NotAWorkbook_SaysSo() =>
        Assert.NotNull(SgIr8aTemplate.LayoutProblem(Encoding.UTF8.GetBytes("<html>Not found</html>"), Rules));

    [Fact]
    public void Fill_ChangedHeader_WritesNothing()
    {
        byte[] changed = SgIr8aTestWorkbook.Build(b => b.Worksheet(SgIr8aTemplate.Ir8aSheet).Cell("O5").Value = "a) Gross Salary, Fees");

        Assert.Throws<SgPayrollNotSupportedException>(() => SgIr8aTemplate.Fill(changed, SgIr8a.For(SgIr8aSampleCompany.Build(), 2026), Rules));
    }

    [Fact]
    public async Task GetAsync_Downloaded_KeepsACopyForOffline()
    {
        byte[] template = SgIr8aTestWorkbook.Build();
        var online = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(template) });

        Assert.Equal(template, await SgIr8aTemplate.GetAsync(Rules, _cache, online));
        Assert.Equal(Rules.TemplateUrl, online.Requested.Single());
        Assert.Equal(template, await File.ReadAllBytesAsync(Path.Combine(_cache, SgIr8aTemplate.FileName)));
        Assert.Equal(template, await SgIr8aTemplate.GetAsync(Rules, _cache, Offline()));
    }

    [Fact]
    public async Task GetAsync_OfflineWithNoCopy_IsNull() => Assert.Null(await SgIr8aTemplate.GetAsync(Rules, _cache, Offline()));

    [Theory]
    [InlineData(HttpStatusCode.OK)]
    [InlineData(HttpStatusCode.NotFound)]
    public async Task GetAsync_AnswerNotAWorkbook_UsesTheCopyAndKeepsIt(HttpStatusCode status)
    {
        byte[] template = SgIr8aTestWorkbook.Build();
        Directory.CreateDirectory(_cache);
        string cached = Path.Combine(_cache, SgIr8aTemplate.FileName);
        await File.WriteAllBytesAsync(cached, template);
        var page = new StubHandler(_ => new HttpResponseMessage(status) { Content = new StringContent("<html>Not found</html>") });

        Assert.Equal(template, await SgIr8aTemplate.GetAsync(Rules, _cache, page));
        Assert.Equal(template, await File.ReadAllBytesAsync(cached));
    }

    [Fact]
    public void RealTemplate_MatchesTheBuiltInEdition() => Assert.Null(SgIr8aTemplate.LayoutProblem(RealTemplate(), Rules));

    [Fact]
    public void RealTemplate_FillKeepsItsLayoutAndValidations()
    {
        byte[] file = Assert.Single(SgIr8aTemplate.Fill(RealTemplate(), SgIr8a.For(SgIr8aSampleCompany.Build(), 2026), Rules));

        Assert.Null(SgIr8aTemplate.LayoutProblem(file, Rules));
        using (XLWorkbook book = Open(file))
        {
            IXLWorksheet ws = book.Worksheet(SgIr8aTemplate.Ir8aSheet);
            Assert.Equal("version 1.0", ws.Cell("A1").GetString());
            Assert.Equal(Rules.Headers, Enumerable.Range(1, 44).Select(c => ws.Cell(5, c).GetString()));
            Assert.True(HasIdTypeList(ws));
            Assert.Equal("S7812345A", ws.Cell("C6").GetString());
            Assert.Equal(108_000d, ws.Cell("O6").GetDouble());
            Assert.Equal(194d, ws.Cell("AQ6").GetDouble());
            Assert.Equal(7d, ws.Cell("A12").GetDouble());
            Assert.Equal(XLWorksheetVisibility.Hidden, book.Worksheet("DropDownList").Visibility);
        }

        // The bank list is an Excel 2010 validation that ClosedXML doesn't read, so the sheet's own XML is checked for it.
        using var zip = new ZipArchive(new MemoryStream(file), ZipArchiveMode.Read);
        string sheet = Part(zip, "xl/worksheets/sheet2.xml");
        Assert.Contains("<xm:sqref>N7:N205</xm:sqref>", sheet);
        Assert.Contains("DropDownList!$F$2:$F$171", sheet);
        Assert.Contains("<sheetProtection ", sheet);
        Assert.Contains("sqref=\"B6:B205\"", sheet);
        Assert.Contains("<definedName name=\"ID_Type\">DropDownList!$D$2:$D$7</definedName>", Part(zip, "xl/workbook.xml"));

        using var original = new ZipArchive(new MemoryStream(RealTemplate()), ZipArchiveMode.Read);
        Assert.Equal(original.Entries.Select(e => e.FullName).Order(), zip.Entries.Select(e => e.FullName).Order());
        Assert.All(original.Entries.Where(e => e.FullName != "xl/worksheets/sheet2.xml"), e => Assert.Equal(Part(original, e.FullName), Part(zip, e.FullName)));
    }

    private static byte[] RealTemplate() =>
        File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", "SgPayroll", SgIr8aTemplate.FileName));

    private static XLWorkbook Open(byte[] file) => new(new MemoryStream(file));

    private static bool HasIdTypeList(IXLWorksheet ws) =>
        ws.DataValidations.Any(v => v.AllowedValues == XLAllowedValues.List && v.Ranges.Any(r => r.RangeAddress.ToStringRelative() == "B6:B205"));

    private static string Part(ZipArchive zip, string name)
    {
        using var reader = new StreamReader(zip.GetEntry(name)!.Open());
        return reader.ReadToEnd();
    }

    private static StubHandler Offline() => new(_ => throw new HttpRequestException("No connection"));

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<string> Requested { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requested.Add(request.RequestUri!.ToString());
            return Task.FromResult(respond(request));
        }
    }
}
