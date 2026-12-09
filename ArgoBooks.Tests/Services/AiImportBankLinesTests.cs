using System.Text.Json;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.AI;
using ArgoBooks.Core.Services;
using Xunit;

namespace ArgoBooks.Tests.Services;

/// <summary>
/// A bank statement sheet in an AI import goes to Bank Matching, read the way the Bank Matching
/// import reads a statement.
/// </summary>
public class AiImportBankLinesTests
{
    private static List<LlmProcessedData> Statement(params string[] lines) =>
    [
        new LlmProcessedData
        {
            EntityType = SpreadsheetSheetType.BankStatement,
            Entities = lines.Select(l => JsonDocument.Parse(l).RootElement.Clone()).ToList()
        }
    ];

    [Fact]
    public void DebitWrittenAsANegativeNumber_IsMoneyOut()
    {
        var data = new CompanyData();

        new SpreadsheetImportService().ImportProcessedEntities(data,
            Statement("""{"date":"2026-03-02","description":"Hardware store","debit":-45.20}"""), "Bank");

        Assert.Equal(-45.20m, data.BankImportSessions.Single().Lines.Single().Amount);
    }

    [Fact]
    public void StatementImportedAgain_SkipsTheLinesAlreadyHeld()
    {
        var data = new CompanyData();
        var service = new SpreadsheetImportService();
        var statement = Statement(
            """{"date":"2026-03-02","description":"Hardware store","amount":-45.20}""",
            """{"date":"2026-03-03","description":"Client deposit","amount":300}""");

        service.ImportProcessedEntities(data, statement, "Bank");
        var again = service.ImportProcessedEntities(data, statement, "Bank");

        Assert.Single(data.BankImportSessions);
        Assert.Equal(2, again.Skipped);
        Assert.Equal(0, again.BankMatchingImported);
    }
}
