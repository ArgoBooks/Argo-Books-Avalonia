using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Mileage;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ClosedXML.Excel;
using Xunit;

namespace ArgoBooks.Tests.Services;

/// <summary>Exporting the Trips sheet, and leaving it alone on import.</summary>
public class TripSpreadsheetTests : IDisposable
{
    private readonly List<string> _files = [];

    public void Dispose()
    {
        foreach (var file in _files)
        {
            try { File.Delete(file); }
            catch { /* A temp file left behind is not worth failing a test run over. */ }
        }
        GC.SuppressFinalize(this);
    }

    private string TempPath()
    {
        var path = Path.Combine(Path.GetTempPath(), $"argo-trips-{Guid.NewGuid():N}.xlsx");
        _files.Add(path);
        return path;
    }

    private static CompanyData DataWithTrips()
    {
        var data = new CompanyData();
        data.Settings.Company.Country = "Canada";
        data.Trips.Add(new Trip { Id = "TR-00001", Date = new DateTime(2026, 3, 4), WhereTo = "Client site", Purpose = "Meeting", Distance = 42.5m });
        data.Trips.Add(new Trip { Id = "TR-00002", Date = new DateTime(2026, 6, 9), WhereTo = "Supplier", Purpose = "Pick up stock", Distance = 18m });
        return data;
    }

    [Fact]
    public async Task Export_HasTheTripsSheetWithItsColumns()
    {
        var path = TempPath();

        await new SpreadsheetExportService().ExportToExcelAsync(path, DataWithTrips(), ["Trips"], null, null);

        using var workbook = new XLWorkbook(path);
        var sheet = workbook.Worksheet("Trips");
        var headers = Enumerable.Range(1, 9).Select(c => sheet.Cell(1, c).GetString()).ToArray();
        Assert.Equal(["ID", "Date", "Car", "Driver", "Where to", "Purpose", "Distance", "Unit", "Paid"], headers);
        Assert.Equal("TR-00001", sheet.Cell(2, 1).GetString());
        Assert.Equal("Client site", sheet.Cell(2, 5).GetString());
        Assert.Equal(42.5m, (decimal)sheet.Cell(2, 7).GetDouble());
        Assert.Equal("km", sheet.Cell(2, 8).GetString());
    }

    [Fact]
    public async Task TripsExport_HasCarDriverAndPaidColumns()
    {
        var data = DataWithTrips();
        data.Cars.Add(new Car { Id = "CAR-1", Name = "Van", Kind = CarKind.Business });
        data.Cars.Add(new Car { Id = "CAR-2", Name = "Sam's car", Kind = CarKind.Personal, OwnerName = "Sam Lee" });
        data.Trips[0].CarId = "CAR-1";
        data.Trips[1].CarId = "CAR-2";
        data.Trips.Add(new Trip { Id = "TR-00003", Date = new DateTime(2026, 7, 1), CarId = "CAR-2", Distance = 5m, PaidByExpenseId = "EXP-1", PaidAmount = 3m });
        data.Expenses.Add(new Expense { Id = "EXP-1", Date = new DateTime(2026, 7, 31) });
        var path = TempPath();

        await new SpreadsheetExportService().ExportToExcelAsync(path, data, ["Trips"], null, null);

        using var workbook = new XLWorkbook(path);
        var sheet = workbook.Worksheet("Trips");
        Assert.Equal("Van", sheet.Cell(2, 3).GetString());
        Assert.Equal("You", sheet.Cell(2, 4).GetString());
        Assert.Equal("", sheet.Cell(2, 9).GetString());
        Assert.Equal("Sam's car", sheet.Cell(3, 3).GetString());
        Assert.Equal("Sam Lee", sheet.Cell(3, 4).GetString());
        Assert.Equal("Owed", sheet.Cell(3, 9).GetString());
        Assert.Equal("Paid", sheet.Cell(4, 9).GetString());
    }

    [Fact]
    public async Task Export_TripsFollowTheDateRange()
    {
        var path = TempPath();

        await new SpreadsheetExportService().ExportToExcelAsync(path, DataWithTrips(), ["Trips"], new DateTime(2026, 3, 1), new DateTime(2026, 3, 31));

        using var workbook = new XLWorkbook(path);
        var sheet = workbook.Worksheet("Trips");
        Assert.Equal("TR-00001", sheet.Cell(2, 1).GetString());
        Assert.True(sheet.Cell(3, 1).IsEmpty());
    }

    [Fact]
    public async Task Import_SkipsTheTripsSheet()
    {
        var path = TempPath();
        await new SpreadsheetExportService().ExportToExcelAsync(path, DataWithTrips(), ["Expenses", "Trips"], null, null);
        var target = new CompanyData();

        await new SpreadsheetImportService().ImportFromExcelAsync(path, target);

        Assert.Empty(target.Trips);
        var match = ExportLayoutMatcher.Match(path);
        Assert.NotNull(match);
        var trips = match.Sheets.Single(s => s.SourceSheetName == "Trips");
        Assert.False(trips.IsIncluded);
        Assert.Equal("Trips are not imported. They are recorded on the Mileage page.", trips.UnsupportedReason);
    }
}
