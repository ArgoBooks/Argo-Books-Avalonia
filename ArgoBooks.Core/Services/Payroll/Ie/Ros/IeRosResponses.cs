using System.Text.Json;
using System.Text.Json.Serialization;

namespace ArgoBooks.Core.Services.Payroll.Ie.Ros;

/// <summary>An answer from ROS: the typed reading and the body as it came, which X1's and X2's importers read.</summary>
public sealed record IeRosReply<T>(T Value, string Body);

/// <summary>One error or warning in Revenue's error structure: a code (a number, or "N/A" for a schema error), the path in the request, and a description.</summary>
public sealed class IeRosMessage
{
    [JsonPropertyName("code")]
    [JsonConverter(typeof(IeRosTextConverter))]
    public string Code { get; init; } = string.Empty;

    [JsonPropertyName("path")]
    public string? Path { get; init; }

    [JsonPropertyName("description")]
    public string Description { get; init; } = string.Empty;

    /// <summary>Which customer an Enhanced Reporting validation is about, when it spans several.</summary>
    [JsonPropertyName("id")]
    public string? Id { get; init; }
}

/// <summary>A line item's errors or warnings: a refused payslip or Enhanced Reporting item, or one Revenue kept with a warning.</summary>
public sealed class IeRosLineMessages
{
    [JsonPropertyName("lineItemID")]
    public string LineItemId { get; init; } = string.Empty;

    [JsonPropertyName("errors")]
    public List<IeRosMessage> Errors { get; init; } = [];

    [JsonPropertyName("warnings")]
    public List<IeRosMessage> Warnings { get; init; } = [];
}

public sealed class IeHandshakeResponse
{
    [JsonPropertyName("connectionStatus")]
    public string ConnectionStatus { get; init; } = string.Empty;
}

public sealed class IeRosEmployeeId
{
    [JsonPropertyName("employeePpsn")]
    public string EmployeePpsn { get; init; } = string.Empty;

    [JsonPropertyName("employmentID")]
    [JsonConverter(typeof(IeRosTextConverter))]
    public string EmploymentId { get; init; } = string.Empty;
}

/// <summary>Look up RPN's answer; the RPNs themselves are read by <see cref="IeRpnImporter"/> from the reply's body.</summary>
public sealed class IeLookupRpnResponse
{
    [JsonPropertyName("employerName")]
    public string? EmployerName { get; init; }

    [JsonPropertyName("employerRegistrationNumber")]
    public string? EmployerRegistrationNumber { get; init; }

    [JsonPropertyName("agentTain")]
    public string? AgentTain { get; init; }

    [JsonPropertyName("taxYear")]
    public int TaxYear { get; init; }

    [JsonPropertyName("totalRPNCount")]
    public int TotalRpnCount { get; init; }

    /// <summary>When Revenue says the RPNs were correct, as it writes it (such as 2019-01-09T11:58:02.000+0000).</summary>
    [JsonPropertyName("dateTimeEffective")]
    public string? DateTimeEffective { get; init; }

    [JsonPropertyName("rpns")]
    public List<JsonElement> Rpns { get; init; } = [];

    [JsonPropertyName("noRPNs")]
    public List<IeRosEmployeeId> NoRpns { get; init; } = [];

    [JsonPropertyName("validationErrors")]
    public List<IeRosMessage> ValidationErrors { get; init; } = [];
}

/// <summary>New RPN's answer: an RPN for each new employment Revenue registered, and the ones it couldn't.</summary>
public sealed class IeNewRpnResponse
{
    [JsonPropertyName("employerName")]
    public string? EmployerName { get; init; }

    [JsonPropertyName("employerRegistrationNumber")]
    public string? EmployerRegistrationNumber { get; init; }

    [JsonPropertyName("agentTain")]
    public string? AgentTain { get; init; }

    [JsonPropertyName("dateTimeEffective")]
    public string? DateTimeEffective { get; init; }

    [JsonPropertyName("rpns")]
    public List<JsonElement> Rpns { get; init; } = [];

    [JsonPropertyName("noRPNs")]
    public List<IeRosEmployeeId> NoRpns { get; init; } = [];

    [JsonPropertyName("validationErrors")]
    public List<IeRosMessage> ValidationErrors { get; init; } = [];
}

/// <summary>The answer to a payroll or Enhanced Reporting submission: acknowledged for checking, or rejected with the reasons.</summary>
public sealed class IeRosAcknowledgement
{
    [JsonPropertyName("acknowledgementStatus")]
    public string AcknowledgementStatus { get; init; } = string.Empty;

    /// <summary>Revenue's id for an acknowledged request, for its technical support.</summary>
    [JsonPropertyName("acknowledgementID")]
    public string? AcknowledgementId { get; init; }

    [JsonPropertyName("validationErrors")]
    public List<IeRosMessage> ValidationErrors { get; init; } = [];

    [JsonPropertyName("validationWarnings")]
    public List<IeRosMessage> ValidationWarnings { get; init; } = [];

    public bool IsAcknowledged => string.Equals(AcknowledgementStatus, "ACKNOWLEDGED", StringComparison.OrdinalIgnoreCase);

    /// <summary>Revenue already holds a submission with this id, so its result is checked rather than sent again.</summary>
    public bool IsDuplicate => ValidationErrors.Any(e => e.Code == IeRosCodes.DuplicateSubmission);
}

public sealed class IePayrollSubmissionSummary
{
    [JsonPropertyName("taxOnIncome")]
    public decimal TaxOnIncome { get; init; }

    [JsonPropertyName("prsi")]
    public decimal Prsi { get; init; }

    [JsonPropertyName("usc")]
    public decimal Usc { get; init; }

    [JsonPropertyName("lpt")]
    public decimal Lpt { get; init; }

    [JsonPropertyName("payslipCount")]
    public long PayslipCount { get; init; }

    [JsonPropertyName("payslipToDeleteCount")]
    public long PayslipToDeleteCount { get; init; }
}

/// <summary>Check Payroll Submission's answer: pending, or completed with Revenue's totals and the payslips it refused or warned about.</summary>
public sealed class IeCheckPayrollSubmissionResponse
{
    [JsonPropertyName("submissionID")]
    public string SubmissionId { get; init; } = string.Empty;

    /// <summary>PENDING, COMPLETED, PROCESSED or NOT_ACKNOWLEDGED, as Revenue sends it.</summary>
    [JsonPropertyName("status")]
    public string? Status { get; init; }

    [JsonPropertyName("submissionSummary")]
    public IePayrollSubmissionSummary? SubmissionSummary { get; init; }

    [JsonPropertyName("invalidPayslips")]
    public List<IeRosLineMessages> InvalidPayslips { get; init; } = [];

    [JsonPropertyName("payslipWarnings")]
    public List<IeRosLineMessages> PayslipWarnings { get; init; } = [];

    [JsonPropertyName("validationErrors")]
    public List<IeRosMessage> ValidationErrors { get; init; } = [];

    public bool IsPending => string.Equals(Status, "PENDING", StringComparison.OrdinalIgnoreCase);
}

public sealed class IeErrSubmissionSummary
{
    [JsonPropertyName("amount")]
    public decimal Amount { get; init; }

    [JsonPropertyName("expensesBenefitsCount")]
    public long Count { get; init; }

    [JsonPropertyName("expensesBenefitsToDeleteCount")]
    public long ToDeleteCount { get; init; }
}

/// <summary>Check ERR Submission's answer: pending, or completed with the total and the items Revenue refused or warned about.</summary>
public sealed class IeCheckErrSubmissionResponse
{
    [JsonPropertyName("submissionID")]
    public string SubmissionId { get; init; } = string.Empty;

    /// <summary>PENDING or COMPLETED, as Revenue sends it.</summary>
    [JsonPropertyName("status")]
    public string? Status { get; init; }

    [JsonPropertyName("expenseBenefitSubmissionSummary")]
    public IeErrSubmissionSummary? Summary { get; init; }

    [JsonPropertyName("invalidExpensesBenefits")]
    public List<IeRosLineMessages> InvalidItems { get; init; } = [];

    [JsonPropertyName("expenseBenefitWarnings")]
    public List<IeRosLineMessages> Warnings { get; init; } = [];

    [JsonPropertyName("validationErrors")]
    public List<IeRosMessage> ValidationErrors { get; init; } = [];

    public bool IsPending => string.Equals(Status, "PENDING", StringComparison.OrdinalIgnoreCase);
}

public sealed class IeReturnPeriod
{
    [JsonPropertyName("periodStartDate")]
    public DateTime PeriodStartDate { get; init; }

    [JsonPropertyName("periodEndDate")]
    public DateTime PeriodEndDate { get; init; }
}

/// <summary>Revenue's totals for the period, employer and employee PRSI together.</summary>
public sealed class IeReturnsPeriodSummary
{
    [JsonPropertyName("taxOnIncome")]
    public decimal TaxOnIncome { get; init; }

    [JsonPropertyName("prsi")]
    public decimal Prsi { get; init; }

    [JsonPropertyName("usc")]
    public decimal Usc { get; init; }

    [JsonPropertyName("lpt")]
    public decimal Lpt { get; init; }
}

public sealed class IeReturnsPayrollRun
{
    [JsonPropertyName("payrollRunReference")]
    public string PayrollRunReference { get; init; } = string.Empty;

    [JsonPropertyName("runDate")]
    public DateTime RunDate { get; init; }

    /// <summary>The run has pay dates in other periods too; only this period's figures are counted.</summary>
    [JsonPropertyName("multiPeriod")]
    public bool MultiPeriod { get; init; }

    [JsonPropertyName("taxOnIncome")]
    public decimal TaxOnIncome { get; init; }

    [JsonPropertyName("prsi")]
    public decimal Prsi { get; init; }

    [JsonPropertyName("usc")]
    public decimal Usc { get; init; }

    [JsonPropertyName("lpt")]
    public decimal Lpt { get; init; }
}

/// <summary>The returns reconciliation: Revenue's return for a period with each payroll run in it, for the Monthly statement tab to check against.</summary>
public sealed class IeReturnsReconciliationResponse
{
    [JsonPropertyName("employerReg")]
    public string? EmployerRegistrationNumber { get; init; }

    [JsonPropertyName("agentTAIN")]
    public string? AgentTain { get; init; }

    [JsonPropertyName("returnPeriod")]
    public IeReturnPeriod? ReturnPeriod { get; init; }

    /// <summary>When the return was accepted, deemed or amended, as Revenue writes it.</summary>
    [JsonPropertyName("dateLastUpdated")]
    public string? DateLastUpdated { get; init; }

    [JsonPropertyName("version")]
    public string? Version { get; init; }

    [JsonPropertyName("periodSummary")]
    public IeReturnsPeriodSummary? PeriodSummary { get; init; }

    [JsonPropertyName("payrollRunDetails")]
    public List<IeReturnsPayrollRun> PayrollRuns { get; init; } = [];

    [JsonPropertyName("validationErrors")]
    public List<IeRosMessage> ValidationErrors { get; init; } = [];
}

/// <summary>Reads a value Revenue sends as a string in one answer and a number in another, such as error codes.</summary>
internal sealed class IeRosTextConverter : JsonConverter<string>
{
    public override string? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => reader.TokenType switch
    {
        JsonTokenType.String => reader.GetString(),
        JsonTokenType.Number => NumberText(ref reader),
        JsonTokenType.Null => null,
        _ => throw new JsonException("Expected a string or a number."),
    };

    public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options) => writer.WriteStringValue(value);

    private static string NumberText(ref Utf8JsonReader reader)
    {
        using JsonDocument number = JsonDocument.ParseValue(ref reader);
        return number.RootElement.GetRawText();
    }
}
