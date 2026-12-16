using System.Text;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Mileage;
using ArgoBooks.Core.Models.TaxReturn;
using ArgoBooks.Core.Services.TaxReturn;
using Xunit;

namespace ArgoBooks.Tests.Services;

public class TaxSummaryPdfRendererTests
{
    private static TaxSummary Summary(TaxForm form)
    {
        string line = form == TaxForm.T2125 ? "8521" : "C8";
        var sources = new[] { new TaxSummarySource("Advertising", 1240m) };
        var lines = new List<TaxSummaryLine>
        {
            new(TaxLines.Find(form, line)!, 1240m, "A detail line", sources),
            new(TaxLines.For(form).First(l => l.Kind == TaxLineKind.Total), null, null, []),
        };

        return new TaxSummary(form, 2025, form == TaxForm.T2125 ? "CAD" : "USD", false,
            [new TaxSummarySection("Expenses", lines)], [], ["A note."], [],
            new TaxSummaryYear { Year = 2025, VehiclePercent = 85, HomePercent = 10, HomeSquareFeet = 1000, BusinessSquareFeet = 100 },
            true, true, 0m);
    }

    [Theory]
    [InlineData(TaxForm.T2125)]
    [InlineData(TaxForm.ScheduleC)]
    public void ATaxSummary_Renders(TaxForm form)
    {
        byte[] pdf = TaxSummaryPdfRenderer.Render(Summary(form), new CompanyInfo { Name = "Acme" });

        Assert.NotEmpty(pdf);
        Assert.Equal("%PDF", Encoding.ASCII.GetString(pdf, 0, 4));
    }

    [Fact]
    public void ASummaryWithTheMileageLogAndStandardRate_Renders()
    {
        var baseSummary = Summary(TaxForm.ScheduleC);
        var summary = baseSummary with
        {
            Mileage = new MileageSummary(2025, DistanceUnit.Miles, 3, 4000m, true, 10000m),
            Inputs = new TaxSummaryYear { Year = 2025, VehiclePercent = 85, UseStandardMileageRate = true },
        };

        byte[] pdf = TaxSummaryPdfRenderer.Render(summary, new CompanyInfo { Name = "Acme" });

        Assert.Equal("%PDF", Encoding.ASCII.GetString(pdf, 0, 4));
    }

    [Fact]
    public void FileName_NamesTheFormAndYear()
    {
        Assert.Equal("T2125-2025.pdf", TaxSummaryPdfRenderer.FileName(Summary(TaxForm.T2125)));
        Assert.Equal("ScheduleC-2025.pdf", TaxSummaryPdfRenderer.FileName(Summary(TaxForm.ScheduleC)));
    }
}
