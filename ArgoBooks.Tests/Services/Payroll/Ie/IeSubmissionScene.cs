using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Ie;
using ArgoBooks.Core.Models.Payroll.Ie.Rates;
using ArgoBooks.Core.Services.Payroll.Ie;
using ArgoBooks.Core.Services.Payroll.Ie.Rates;
using ArgoBooks.Tests.Services.Payroll.Us.Rates;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Ie;

/// <summary>Corrib Bakehouse's January 2027 runs approved through the real service, with helpers that send their Revenue files and import Revenue's answers.</summary>
internal sealed class IeSubmissionScene : IDisposable
{
    public const string AppVersion = "2.0.28";

    public static readonly DateTime Morning = new(2027, 1, 29, 9, 0, 0);

    private readonly string _cache = Path.Combine(Path.GetTempPath(), "argo-ie-x2-" + Guid.NewGuid().ToString("N"));

    private int _minutes;

    public IeSubmissionScene(int weeks = 5, bool monthly = true)
    {
        Service = new IePayrollService(rates: new IePayrollRateService(new UsCachePlatformService(_cache)));
        Data = IeSampleCompany.Company();
        Weeks = IeSampleCompany.RunWeeks(Service, Data, weeks);
        January = monthly ? IeSampleCompany.January(Service, Data) : null!;
    }

    public IePayrollService Service { get; }

    public CompanyData Data { get; }

    public List<PayRun> Weeks { get; }

    public PayRun January { get; }

    public IePayrollRateTable Rates { get; } = IeTestRates.Edition2027();

    public PayRun Week(int number) => Weeks[number - 1];

    /// <summary>A minute later each time, so files made one after another keep their order.</summary>
    public DateTime Next() => Morning.AddMinutes(++_minutes);

    public IePayrollSubmission File(PayRun run) => IePayrollSubmissionFile.For(Data, run, Next(), AppVersion)!;

    public IeSubmission Record(IePayrollSubmission file) => IePayrollSubmissionFile.Record(Data, file).Submission!;

    /// <summary>Records the file and marks it uploaded without a response.</summary>
    public IeSubmission Send(IePayrollSubmission file)
    {
        IeSubmission recorded = Record(file);
        return IeSubmissionResponseImporter.MarkSent(Data, recorded, Next()).Submission!;
    }

    /// <summary>Records the file and imports Revenue's response accepting every payslip.</summary>
    public IeSubmission Accept(IePayrollSubmission file) => Answer(file, Completed(file));

    public IeSubmission Accept(PayRun run) => Accept(File(run));

    /// <summary>Records the file and imports the given response text.</summary>
    public IeSubmission Answer(IePayrollSubmission file, string response)
    {
        IeSubmission recorded = Record(file);
        IeResponseRead read = IeSubmissionResponseImporter.Read(Data, recorded, response, Next());
        Assert.Null(read.Stop);
        return IeSubmissionResponseImporter.Apply(Data, read).Submission!;
    }

    /// <summary>Weeks 1 to 4 sent and accepted, as the Revenue submissions window shows them on the morning of 29 January.</summary>
    public void AcceptWeeksOneToFour()
    {
        foreach (PayRun run in Weeks.Take(4))
            Accept(run);
    }

    /// <summary>Every January run sent and accepted.</summary>
    public void AcceptJanuary()
    {
        foreach (PayRun run in Weeks)
            Accept(run);
        Accept(January);
    }

    public static IePayLine Line(PayRun run, string employeeId) => run.Lines.Single(l => l.EmployeeId == employeeId).Ie!;

    /// <summary>Revenue's Check Payroll Submission response accepting the whole file, with Revenue's totals.</summary>
    public static string Completed(IePayrollSubmission file) => new JsonObject
    {
        ["submissionID"] = file.SubmissionId,
        ["status"] = "COMPLETED",
        ["submissionSummary"] = new JsonObject
        {
            ["taxOnIncome"] = file.TotalTax,
            ["prsi"] = file.TotalPrsi,
            ["usc"] = file.TotalUsc,
            ["lpt"] = file.TotalLpt,
            ["payslipCount"] = file.Payslips.Count,
            ["payslipToDeleteCount"] = file.LineItemIdsToDelete.Count,
        },
    }.ToJsonString();

    public static JsonElement Envelope() => IeFileFixtures.Json("ros", "ROS_Payroll_Reporting_JSON_Envelope_schema_pit3.json").RootElement;

    public static JsonElement Rest() => IeFileFixtures.Json("ros", "paye-employers-rest-api-pit3.json").RootElement;

    public static JsonElement Definition(string name) => Rest().GetProperty("definitions").GetProperty(name);

    /// <summary>Each property the expected JSON names, in the same order and with the same value, and no other.</summary>
    public static void AssertFields(string expected, JsonElement actual)
    {
        using JsonDocument want = JsonDocument.Parse(expected);
        Assert.Equal(want.RootElement.EnumerateObject().Select(p => p.Name), actual.EnumerateObject().Select(p => p.Name));
        foreach (JsonProperty property in want.RootElement.EnumerateObject())
        {
            JsonElement got = actual.GetProperty(property.Name);
            Assert.True(IeSchemaCheck.Same(property.Value, got), $"{property.Name}: expected {property.Value.GetRawText()}, got {got.GetRawText()}");
        }
    }

    /// <summary>The same JSON as the expected text, numbers compared as numbers.</summary>
    public static void AssertJson(string expected, JsonElement actual)
    {
        using JsonDocument want = JsonDocument.Parse(expected);
        Assert.True(IeSchemaCheck.Same(want.RootElement, actual), $"expected {want.RootElement.GetRawText()}, got {actual.GetRawText()}");
    }

    /// <summary>Whether the names come in the order the definition lists them, as Revenue's examples write them.</summary>
    public static void AssertInRevenueOrder(JsonElement definition, JsonElement actual)
    {
        List<string> order = [.. definition.GetProperty("properties").EnumerateObject().Select(p => p.Name)];
        List<int> places = [.. actual.EnumerateObject().Select(p => order.IndexOf(p.Name))];
        Assert.DoesNotContain(-1, places);
        Assert.Equal(places.Order(), places);
    }

    public static JsonElement Payslip(JsonElement file, string lineItemId) =>
        file.GetProperty("requestBody").GetProperty("payslips").EnumerateArray().Single(p => p.GetProperty("lineItemID").GetString() == lineItemId);

    public static string Money(decimal amount) => amount.ToString("0.00", CultureInfo.InvariantCulture);

    public void Dispose()
    {
        if (Directory.Exists(_cache))
            Directory.Delete(_cache, recursive: true);
    }
}
