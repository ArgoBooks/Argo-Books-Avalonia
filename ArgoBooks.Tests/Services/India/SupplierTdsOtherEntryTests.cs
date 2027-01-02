using System.Text.Json;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.AI;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.India;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Tests.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services.India;

/// <summary>TDS on Shree Ganesh Interiors' bills that come in without the expense window: from a spreadsheet, the AI import or a recurring schedule.</summary>
public class SupplierTdsOtherEntryTests : IDisposable
{
    private const string Ganesh = "SUP-006";
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"argo-tds-import-{Guid.NewGuid():N}.xlsx");

    public void Dispose()
    {
        if (File.Exists(_path))
            File.Delete(_path);
    }

    private static CompanyData Deshmukh()
    {
        var data = new CompanyData();
        data.Settings.Company.Country = "India";
        data.Settings.Company.BusinessType = CompanyInfo.SoleProprietorship;
        data.Settings.Company.India = new CompanyIndia { Pan = "AKXPD4821M", Tan = "PNED12345F", TurnoverLastYear = 2_40_00_000m };
        data.Settings.Localization.Currency = "INR";
        data.Suppliers.Add(new Supplier
        {
            Id = Ganesh, Name = "Shree Ganesh Interiors",
            India = new SupplierIndia { Pan = "AWZPS7711K", DeductTds = true, TdsPayment = TdsPayment.ContractWork }
        });
        data.InvalidateLookupCaches();
        return data;
    }

    private static Expense Bill(string id, DateTime date, decimal total) => new()
    {
        Id = id, Date = date, Description = "Carpentry", SupplierId = Ganesh, Quantity = 1, UnitPrice = total, Amount = total, Total = total, TotalUSD = total,
        OriginalCurrency = "INR", CreatedAt = date
    };

    [Fact(DisplayName = "Section 3's bills imported from a spreadsheet, December's first, take ₹450, nothing and ₹630")]
    public async Task SpreadsheetImport_WorksOutEachBillsTds_OldestFirst()
    {
        var source = Deshmukh();
        source.Expenses.Add(Bill("PUR-003", new DateTime(2026, 12, 22), 38_000m));
        source.Expenses.Add(Bill("PUR-001", new DateTime(2026, 10, 18), 45_000m));
        source.Expenses.Add(Bill("PUR-002", new DateTime(2026, 11, 25), 25_000m));
        await new SpreadsheetExportService().ExportToExcelAsync(_path, source, ["Expenses"], null, null);

        var target = Deshmukh();
        await new SpreadsheetImportService().ImportFromExcelAsync(_path, target, new ImportOptions());

        var tds = target.Expenses.ToDictionary(e => e.Id, e => e.Tds?.Total);
        Assert.Equal(450m, tds["PUR-001"]);
        Assert.Equal(0m, tds["PUR-002"]);
        Assert.Equal(630m, tds["PUR-003"]);
        Assert.Equal(250m, target.Expenses.Single(e => e.Id == "PUR-003").Tds!.OnEarlierBills);
    }

    [Fact]
    public void AiImport_WorksOutTheBillsTds()
    {
        var data = Deshmukh();
        var chunk = new LlmProcessedData { EntityType = SpreadsheetSheetType.Expenses };
        chunk.Entities.Add(JsonDocument.Parse("""{ "id": "PUR-001", "date": "2026-10-18", "supplierId": "SUP-006", "description": "Carpentry", "quantity": 1, "unitPrice": 45000, "total": 45000 }""").RootElement.Clone());

        new SpreadsheetImportService().ImportProcessedEntities(data, [chunk], "Expenses");

        Assert.Equal(450m, Assert.Single(data.Expenses).Tds?.Total);
    }

    [Fact]
    public void AnImportOutsideIndia_LeavesExpensesWithoutTds()
    {
        var data = Deshmukh();
        data.Settings.Company.Country = "Canada";
        var chunk = new LlmProcessedData { EntityType = SpreadsheetSheetType.Expenses };
        chunk.Entities.Add(JsonDocument.Parse("""{ "id": "PUR-001", "date": "2026-10-18", "supplierId": "SUP-006", "description": "Carpentry", "quantity": 1, "unitPrice": 45000, "total": 45000 }""").RootElement.Clone());

        new SpreadsheetImportService().ImportProcessedEntities(data, [chunk], "Expenses");

        Assert.Null(Assert.Single(data.Expenses).Tds);
    }

    [Fact(DisplayName = "A monthly ₹25,000 contract bill takes nothing until January's passes ₹1,00,000 for the year, then catches up November's and December's")]
    public void RecurringBills_TakeTheirOwnTds_NotTheTemplates()
    {
        var data = Deshmukh();
        var october = Bill("PUR-001", new DateTime(2026, 10, 18), 45_000m);
        october.Tds = Core.Services.India.SupplierTds.DeductionFor(data, october);
        data.Expenses.Add(october);
        var template = Bill("PUR-002", new DateTime(2026, 10, 25), 25_000m);
        template.Tds = new SupplierTdsDeduction { Payment = TdsPayment.ContractWork, SectionCode = "1023", Rows = [new SupplierTdsRow { Base = 25_000m, Rate = 1m, Tds = 999m }] };
        data.RecurringTransactions.Add(new RecurringTransaction
        {
            Id = "REC-TXN-00001",
            Type = CategoryType.Expense,
            Frequency = Frequency.Monthly,
            StartDate = new DateTime(2026, 11, 25),
            NextDate = new DateTime(2026, 11, 25),
            ExpenseTemplate = template
        });

        var bills = RecurringTransactionService.GenerateDue(data, new DateTime(2027, 1, 26), rules: SalesTaxTestRules.Service("IN")).Cast<Expense>().ToList();

        Assert.Equal([new DateTime(2026, 11, 25), new DateTime(2026, 12, 25), new DateTime(2027, 1, 25)], bills.Select(b => b.Date));
        Assert.Equal([0m, 0m, 750m], bills.Select(b => b.Tds!.Total));
        Assert.Equal(500m, bills[2].Tds!.OnEarlierBills);
    }
}
