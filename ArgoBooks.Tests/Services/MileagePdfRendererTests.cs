using System.Text;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Mileage;
using ArgoBooks.Core.Services.Mileage;
using Xunit;

namespace ArgoBooks.Tests.Services;

public class MileagePdfRendererTests
{
    private static readonly Trip[] Trips =
    [
        new() { Id = "TR-00001", Date = new DateTime(2025, 3, 4), WhereTo = "Client site", Purpose = "Meeting", Distance = 42.5m },
        new() { Id = "TR-00002", Date = new DateTime(2025, 2, 1), WhereTo = "Supplier", Purpose = "Pick up stock", Distance = 18m },
    ];

    private static void AssertPdf(byte[] pdf)
    {
        Assert.NotEmpty(pdf);
        Assert.Equal("%PDF", Encoding.ASCII.GetString(pdf, 0, 4));
    }

    [Fact]
    public void AMileageLog_Renders()
    {
        var readings = new MileageYear { Year = 2025, Vehicle = "Ford Transit", OdometerStart = 10000m, OdometerEnd = 14000m };
        var summary = new MileageSummary(2025, DistanceUnit.Kilometres, 2, 60.5m, true, 4000m);

        AssertPdf(MileagePdfRenderer.Render(summary, readings, Trips, new CompanyInfo { Name = "Acme" }));
    }

    [Fact]
    public void AMileageLogWithoutReadings_Renders()
    {
        var summary = new MileageSummary(2025, DistanceUnit.Miles, 2, 60.5m, false, null);

        AssertPdf(MileagePdfRenderer.Render(summary, null, Trips, new CompanyInfo { Name = "Acme" }));
    }

    [Fact]
    public void FileName_IsMileageAndTheYear()
    {
        Assert.Equal("Mileage-2025.pdf", MileagePdfRenderer.FileName(2025));
    }
}
