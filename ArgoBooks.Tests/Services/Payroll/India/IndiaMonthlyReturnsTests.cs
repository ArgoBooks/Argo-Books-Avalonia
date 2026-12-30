using System.Text;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll.India;
using ArgoBooks.Core.Services.Payroll.India;
using ArgoBooks.Core.Services.Payroll.India.Rates;
using ArgoBooks.Tests.Services.Payroll.Us.Rates;
using NPOI.HSSF.UserModel;
using NPOI.SS.UserModel;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.India;

/// <summary>December's ECR and ESI contribution file for the sample shop, as P9 previews them, and marking each month as filed.</summary>
public class IndiaMonthlyReturnsTests : IDisposable
{
    private readonly string _cache = Path.Combine(Path.GetTempPath(), "argo-india-returns-" + Guid.NewGuid().ToString("N"));
    private readonly IndiaPayrollRateService _rates;
    private readonly CompanyData _shop;

    public IndiaMonthlyReturnsTests()
    {
        _rates = new IndiaPayrollRateService(new UsCachePlatformService(_cache));
        _shop = IndiaSampleYear.Shop(_rates);
    }

    public void Dispose()
    {
        if (Directory.Exists(_cache))
            Directory.Delete(_cache, true);
        GC.SuppressFinalize(this);
    }

    [Fact]
    public void DecembersEcr_HasALinePerPfMember_AsTheDesignPreviewsIt()
    {
        List<string> lines = IndiaEcrFile.Members(_shop, IndiaSampleYear.December).Select(IndiaEcrFile.Line).ToList();

        Assert.Equal(6, lines.Count);
        Assert.Equal("101234567890#~#Priya Kulkarni#~#125000#~#25000#~#0#~#25000#~#3000#~#0#~#3000#~#0#~#0", lines[1]);
        Assert.Equal("100987654321#~#Vikas More#~#21290#~#17032#~#17032#~#17032#~#2044#~#1419#~#625#~#1#~#0", lines[4]);
        Assert.Equal("101234567803#~#Sneha Joshi#~#19500#~#15500#~#15500#~#15500#~#1860#~#1291#~#569#~#0#~#0", lines[2]);
        Assert.Empty(IndiaEcrFile.Problems(_shop, IndiaSampleYear.December));
    }

    [Fact]
    public void TheEcrFile_IsPlainTextWithWindowsLineEnds_AndNoHeader()
    {
        byte[] bytes = IndiaEcrFile.Write(IndiaEcrFile.Members(_shop, IndiaSampleYear.December));
        string text = Encoding.UTF8.GetString(bytes);

        Assert.NotEqual(0xEF, bytes[0]);
        Assert.StartsWith("101234567801#~#Rahul Patil#~#52000#~#", text);
        Assert.EndsWith("\r\n", text);
        Assert.Equal(6, text.Split("\r\n", StringSplitOptions.RemoveEmptyEntries).Length);
        Assert.Equal("ECR MHPUN0123456000 2026-12.txt", IndiaEcrFile.FileName(IndiaSampleYear.December, "MHPUN0123456000"));
    }

    [Fact]
    public void AMemberWithoutAUan_StopsTheEcr()
    {
        _shop.Employees.Single(e => e.Id == "EMP-006").India!.Uan = "";

        IndiaEcrProblem problem = Assert.Single(IndiaEcrFile.Problems(_shop, IndiaSampleYear.December));

        Assert.Equal(("Meena Gaikwad", IndiaEcrIssue.NoUan), (problem.EmployeeName, problem.Issue));
    }

    [Fact]
    public void DecembersEsiFile_HasTheFourInsuredPeople()
    {
        List<IndiaEsiMember> members = IndiaEsiContributionFile.Members(_shop, IndiaSampleYear.December);

        Assert.Equal(
            ["3415678901,Sneha Joshi,31,15500,,", "3412233445,Amit Shinde,31,12400,,", "3412345678,Vikas More,30,17032,,", "3419988776,Meena Gaikwad,31,11500,,"],
            members.Select(IndiaEsiContributionFile.PreviewLine));
        Assert.Empty(IndiaEsiContributionFile.Problems(_shop, IndiaSampleYear.December));
    }

    [Fact]
    public void TheEsiFile_IsAnExcelWorkbook_WithTheHeadingRowAndTextCells()
    {
        byte[] bytes = IndiaEsiContributionFile.Write(IndiaEsiContributionFile.Members(_shop, IndiaSampleYear.December));

        using var workbook = new HSSFWorkbook(new MemoryStream(bytes));
        ISheet sheet = workbook.GetSheetAt(0);
        Assert.Equal("IP Number", sheet.GetRow(0).GetCell(0).StringCellValue);
        Assert.Equal(5, sheet.PhysicalNumberOfRows);
        Assert.Equal("3412345678", sheet.GetRow(3).GetCell(0).StringCellValue);
        Assert.Equal("30", sheet.GetRow(3).GetCell(2).StringCellValue);
        Assert.Equal("17032", sheet.GetRow(3).GetCell(3).StringCellValue);
        Assert.Equal("ESI contributions 2026-12.xls", IndiaEsiContributionFile.FileName(IndiaSampleYear.December));
    }

    [Fact]
    public void SomeoneWhoLeftInTheMonth_HasTheLeftServiceCodeAndTheirLastDay()
    {
        _shop.Employees.Single(e => e.Id == "EMP-006").EndDate = new DateTime(2026, 12, 18);

        IndiaEsiMember meena = IndiaEsiContributionFile.Members(_shop, IndiaSampleYear.December).Single(m => m.EmployeeId == "EMP-006");

        Assert.Equal(IndiaEsiContributionFile.LeftService, meena.ReasonCode);
        Assert.EndsWith(",2,18/12/2026", IndiaEsiContributionFile.PreviewLine(meena));
    }

    [Fact]
    public void AnInsuredPersonWithoutAnIpNumber_StopsTheEsiFile()
    {
        _shop.Employees.Single(e => e.Id == "EMP-004").India!.EsiNumber = "12345";

        Assert.Equal(IndiaEsiIssue.NoIpNumber, Assert.Single(IndiaEsiContributionFile.Problems(_shop, IndiaSampleYear.December)).Issue);
    }

    [Fact]
    public void TheYearsMonths_AreListedLatestFirst_EachDueOnThe15th()
    {
        List<DateTime> months = IndiaMonthlyReturns.Months(_shop, new DateTime(2026, 4, 1));

        Assert.Equal(9, months.Count);
        Assert.Equal(IndiaSampleYear.December, months[0]);
        IndiaMonthlyReturn ecr = IndiaMonthlyReturns.For(_shop, IndiaPayrollReturnKind.Ecr, IndiaSampleYear.December)!;
        Assert.Equal((26_608m, 6, new DateTime(2027, 1, 15)), (ecr.Amount, ecr.Members, ecr.Due));
        Assert.False(ecr.IsFiled);
        Assert.Equal(4, IndiaMonthlyReturns.For(_shop, IndiaPayrollReturnKind.EsiContributions, IndiaSampleYear.December)!.Members);
    }

    [Fact]
    public void MarkingAMonthFiled_KeepsTheTrrn_AndUndoPutsBackTheEarlierMark()
    {
        var november = new DateTime(2026, 11, 1);
        IndiaFilingMarked first = IndiaMonthlyReturns.MarkFiled(_shop, IndiaPayrollReturnKind.Ecr, november, new DateTime(2026, 12, 11), null);
        IndiaFilingMarked second = IndiaMonthlyReturns.MarkFiled(_shop, IndiaPayrollReturnKind.Ecr, november, new DateTime(2026, 12, 12), " 2051312000123 ");

        IndiaMonthlyReturn filed = IndiaMonthlyReturns.For(_shop, IndiaPayrollReturnKind.Ecr, november)!;
        Assert.Equal((true, new DateTime(2026, 12, 12), "2051312000123"), (filed.IsFiled, filed.FiledOn, filed.Reference));
        Assert.Single(_shop.IndiaPayrollFilings!.Returns);

        IndiaMonthlyReturns.Undo(_shop, second);
        Assert.Equal(new DateTime(2026, 12, 11), IndiaMonthlyReturns.For(_shop, IndiaPayrollReturnKind.Ecr, november)!.FiledOn);

        IndiaMonthlyReturns.Undo(_shop, first);
        Assert.Null(_shop.IndiaPayrollFilings);

        IndiaMonthlyReturns.Redo(_shop, first);
        IndiaMonthlyReturns.Redo(_shop, second);
        Assert.Equal("2051312000123", Assert.Single(_shop.IndiaPayrollFilings!.Returns).Reference);
    }

    [Fact]
    public void PayingTheChallan_CountsTheMonthAsFiled()
    {
        var november = new DateTime(2026, 11, 1);
        IndiaAgencyOwed owed = IndiaRemittances.ForRuns(_shop, _rates.GetForDate).Single(o => o.AgencyId == "esic" && o.PeriodStart == november);

        IndiaRemittances.Record(_shop, owed, new IndiaPaymentDetails(new DateTime(2026, 12, 12), "2614532"));

        IndiaMonthlyReturn esi = IndiaMonthlyReturns.For(_shop, IndiaPayrollReturnKind.EsiContributions, november)!;
        Assert.Equal((true, new DateTime(2026, 12, 12), "2614532"), (esi.IsFiled, esi.FiledOn, esi.Reference));
    }
}
