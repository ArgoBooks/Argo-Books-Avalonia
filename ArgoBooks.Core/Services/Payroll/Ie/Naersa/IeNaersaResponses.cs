using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using ArgoBooks.Core.Services.Payroll.Ie.Ros;

namespace ArgoBooks.Core.Services.Payroll.Ie.Naersa;

/// <summary>An answer from NAERSA: the data section read, the body as it came for X1's readers, and the trace id NAERSA's support asks for.</summary>
public sealed record IeNaersaReply<T>(T Value, string Body, string TraceId)
{
    public int StatusCode { get; init; } = 200;

    /// <summary>NAERSA found nothing for the request (MFFERR091), so the value is empty rather than the call failed.</summary>
    public bool NoData { get; init; }

    /// <summary>The answer's errorDetails, without the blank entry NAERSA's successful samples carry.</summary>
    public IReadOnlyList<IeNaersaMessage> Messages { get; init; } = [];
}

/// <summary>The handshake's answer, which NAERSA sends as a quoted sentence in braces rather than JSON.</summary>
public sealed class IeNaersaHandshake
{
    /// <summary>"Handshake successful." when the certificate may act for the employer or agent.</summary>
    public string Message { get; init; } = string.Empty;
}

/// <summary>One batch of the AEPN download (spec 3.1); X1's importer reads the reply's body to update the employees.</summary>
public sealed class IeNaersaAepnBatch
{
    [JsonPropertyName("requestType")]
    public string RequestType { get; init; } = string.Empty;

    /// <summary>The employments on the whole AEPN, across every batch.</summary>
    [JsonPropertyName("totalCount")]
    public int TotalCount { get; init; }

    [JsonPropertyName("batchNumber")]
    public int BatchNumber { get; init; } = 1;

    [JsonPropertyName("maxBatchNumber")]
    public int MaxBatchNumber { get; init; } = 1;

    [JsonPropertyName("aepnResponseBody")]
    public IeNaersaAepnBody? AepnResponseBody { get; init; }

    [JsonIgnore]
    public IReadOnlyList<IeNaersaAepnRecord> Records => AepnResponseBody?.AepnDataset ?? [];
}

public sealed class IeNaersaAepnBody
{
    [JsonPropertyName("aepnDataset")]
    public List<IeNaersaAepnRecord> AepnDataset { get; init; } = [];
}

/// <summary>One employment on the AEPN.</summary>
public sealed class IeNaersaAepnRecord
{
    [JsonPropertyName("employeePPSN")]
    public string EmployeePpsn { get; init; } = string.Empty;

    [JsonPropertyName("employmentID")]
    [JsonConverter(typeof(IeRosTextConverter))]
    public string EmploymentId { get; init; } = string.Empty;

    [JsonPropertyName("employeeFirstName")]
    public string EmployeeFirstName { get; init; } = string.Empty;

    [JsonPropertyName("employeeFamilyName")]
    public string EmployeeFamilyName { get; init; } = string.Empty;

    /// <summary>Such as "Active", "Opted Out", "Suspended" or "Left Employment - Extended".</summary>
    [JsonPropertyName("enrolmentStatus")]
    public string EnrolmentStatus { get; init; } = string.Empty;

    [JsonPropertyName("aepnEnrolmentDate")]
    [JsonConverter(typeof(IeNaersaDateConverter))]
    public DateTime? AepnEnrolmentDate { get; init; }

    [JsonPropertyName("aepnDownloadDateTime")]
    [JsonConverter(typeof(IeNaersaDateConverter))]
    public DateTime? AepnDownloadDateTime { get; init; }

    [JsonPropertyName("aepnIssueDate")]
    [JsonConverter(typeof(IeNaersaDateConverter))]
    public DateTime? AepnIssueDate { get; init; }

    [JsonPropertyName("aepnNumber")]
    public int AepnNumber { get; init; }

    [JsonPropertyName("aepnChangeEvent")]
    [JsonConverter(typeof(IeNaersaOptionalTextConverter))]
    public string? AepnChangeEvent { get; init; }

    [JsonPropertyName("erContributionRate")]
    public decimal ErContributionRate { get; init; }

    [JsonPropertyName("eeContributionRate")]
    public decimal EeContributionRate { get; init; }
}

/// <summary>The contribution upload's acknowledgement (spec 3.2): the file arrived, and checkstatus says what NAERSA made of it.</summary>
public sealed class IeNaersaAcknowledgement
{
    [JsonPropertyName("fileAcknowledged")]
    public bool FileAcknowledged { get; init; }

    [JsonPropertyName("acknowledgementNumber")]
    [JsonConverter(typeof(IeRosTextConverter))]
    public string AcknowledgementNumber { get; init; } = string.Empty;
}

/// <summary>The contributionUploadStatus values the checkstatus schema lists.</summary>
public enum IeNaersaUploadStatus
{
    NoDataFound,
    Success,
    InProgress,
    Error,
    SuccessWithWarnings,
    PartialSuccessWithErrors,
    PartialSuccessWithErrorsAndWarnings,
    Unknown,
}

/// <summary>checkstatus's answer (spec 3.3); errors or warnings mean errordetails has the lines.</summary>
public sealed class IeNaersaStatus
{
    public const string NoDataFoundText = "No Data Found";

    [JsonPropertyName("contributionUploadStatus")]
    public string ContributionUploadStatus { get; init; } = string.Empty;

    [JsonIgnore]
    public IeNaersaUploadStatus Status => ContributionUploadStatus.Trim().ToLowerInvariant() switch
    {
        "no data found" => IeNaersaUploadStatus.NoDataFound,
        "success" => IeNaersaUploadStatus.Success,
        "in-progress" or "in progress" => IeNaersaUploadStatus.InProgress,
        "error" => IeNaersaUploadStatus.Error,
        "success with warnings" => IeNaersaUploadStatus.SuccessWithWarnings,
        "partial success with errors" => IeNaersaUploadStatus.PartialSuccessWithErrors,
        "partial success with errors and warnings" => IeNaersaUploadStatus.PartialSuccessWithErrorsAndWarnings,
        _ => IeNaersaUploadStatus.Unknown,
    };

    [JsonIgnore]
    public bool HasErrors => Status is IeNaersaUploadStatus.Error or IeNaersaUploadStatus.PartialSuccessWithErrors or IeNaersaUploadStatus.PartialSuccessWithErrorsAndWarnings;

    [JsonIgnore]
    public bool HasWarnings => Status is IeNaersaUploadStatus.SuccessWithWarnings or IeNaersaUploadStatus.PartialSuccessWithErrorsAndWarnings;

    /// <summary>NAERSA is still validating the file.</summary>
    [JsonIgnore]
    public bool IsPending => Status == IeNaersaUploadStatus.InProgress;
}

/// <summary>One error or warning errordetails gives, with the line it refers to for a record-level one.</summary>
public sealed class IeNaersaValidation
{
    [JsonPropertyName("code")]
    [JsonConverter(typeof(IeRosTextConverter))]
    public string Code { get; init; } = string.Empty;

    [JsonPropertyName("message")]
    public string Message { get; init; } = string.Empty;

    [JsonPropertyName("lineItemID")]
    [JsonConverter(typeof(IeNaersaOptionalTextConverter))]
    public string? LineItemId { get; init; }
}

/// <summary>errordetails' answer (spec 3.4): what stopped the file or its lines, and the warnings on lines NAERSA kept.</summary>
public sealed class IeNaersaErrorDetails
{
    [JsonPropertyName("contributionErrors")]
    public List<IeNaersaValidation> ContributionErrors { get; init; } = [];

    [JsonPropertyName("contributionWarnings")]
    public List<IeNaersaValidation> ContributionWarnings { get; init; } = [];

    /// <summary>Refused lines, which go again in a later file.</summary>
    [JsonPropertyName("recordErrors")]
    public List<IeNaersaValidation> RecordErrors { get; init; } = [];

    [JsonPropertyName("recordWarnings")]
    public List<IeNaersaValidation> RecordWarnings { get; init; } = [];
}

/// <summary>reconsummary's answer (spec 3.5): the contributions NAERSA holds for up to three months of pay dates.</summary>
public sealed class IeNaersaReconSummary
{
    [JsonPropertyName("periodSummary")]
    public IeNaersaPeriodSummary PeriodSummary { get; init; } = new();

    [JsonPropertyName("payrollRunDetails")]
    public List<IeNaersaRunSummary> PayrollRunDetails { get; init; } = [];
}

public sealed class IeNaersaPeriodSummary
{
    [JsonPropertyName("countPayrollRuns")]
    public int CountPayrollRuns { get; init; }

    [JsonPropertyName("totalEEContributions")]
    public decimal TotalEEContributions { get; init; }

    [JsonPropertyName("totalERContributions")]
    public decimal TotalERContributions { get; init; }
}

public sealed class IeNaersaRunSummary
{
    [JsonPropertyName("payrollRunReference")]
    public string PayrollRunReference { get; init; } = string.Empty;

    [JsonPropertyName("taxYear")]
    public int TaxYear { get; init; }

    [JsonPropertyName("contributionSubmissionDate")]
    [JsonConverter(typeof(IeNaersaDateConverter))]
    public DateTime? ContributionSubmissionDate { get; init; }

    [JsonPropertyName("countLineItemsWithSuccess")]
    public int CountLineItemsWithSuccess { get; init; }

    [JsonPropertyName("countLineItemsWithError")]
    public int CountLineItemsWithError { get; init; }

    [JsonPropertyName("totalEEContributionsWithSuccess")]
    public decimal TotalEEContributionsWithSuccess { get; init; }

    [JsonPropertyName("totalERContributionsWithSuccess")]
    public decimal TotalERContributionsWithSuccess { get; init; }

    [JsonPropertyName("totalEEContributionsWithError")]
    public decimal TotalEEContributionsWithError { get; init; }

    [JsonPropertyName("totalERContributionsWithError")]
    public decimal TotalERContributionsWithError { get; init; }
}

/// <summary>One batch of recondetails' answer (spec 3.6): each line NAERSA holds for a pay run and where it stands.</summary>
public sealed class IeNaersaReconDetails
{
    [JsonPropertyName("totalCount")]
    public int TotalCount { get; init; }

    [JsonPropertyName("batchNumber")]
    public int BatchNumber { get; init; } = 1;

    [JsonPropertyName("maxBatchNumber")]
    public int MaxBatchNumber { get; init; } = 1;

    [JsonPropertyName("scheduleMemberSummary")]
    public List<IeNaersaReconLine> ScheduleMemberSummary { get; init; } = [];
}

public sealed class IeNaersaReconLine
{
    [JsonPropertyName("submissionID")]
    [JsonConverter(typeof(IeRosTextConverter))]
    public string SubmissionId { get; init; } = string.Empty;

    [JsonPropertyName("lineitemID")]
    [JsonConverter(typeof(IeRosTextConverter))]
    public string LineItemId { get; init; } = string.Empty;

    [JsonPropertyName("employeePPSN")]
    public string EmployeePpsn { get; init; } = string.Empty;

    [JsonPropertyName("employeeFirstName")]
    public string EmployeeFirstName { get; init; } = string.Empty;

    [JsonPropertyName("employeeFamilyName")]
    public string EmployeeFamilyName { get; init; } = string.Empty;

    [JsonPropertyName("employmentID")]
    [JsonConverter(typeof(IeRosTextConverter))]
    public string EmploymentId { get; init; } = string.Empty;

    [JsonPropertyName("aepnNumber")]
    public int AepnNumber { get; init; }

    [JsonPropertyName("payDate")]
    [JsonConverter(typeof(IeNaersaDateConverter))]
    public DateTime? PayDate { get; init; }

    /// <summary>INVALID, CONDUE, SETTLED or DELETED.</summary>
    [JsonPropertyName("lineitemSubmissionStatus")]
    public string LineItemSubmissionStatus { get; init; } = string.Empty;

    [JsonPropertyName("lineitemSubmissionDate")]
    [JsonConverter(typeof(IeNaersaDateConverter))]
    public DateTime? LineItemSubmissionDate { get; init; }

    [JsonPropertyName("grossPay")]
    public decimal GrossPay { get; init; }

    [JsonPropertyName("erContribution")]
    public decimal ErContribution { get; init; }

    [JsonPropertyName("eeContribution")]
    public decimal EeContribution { get; init; }

    [JsonPropertyName("payReason")]
    [JsonConverter(typeof(IeNaersaOptionalTextConverter))]
    public string? PayReason { get; init; }

    [JsonPropertyName("exitDate")]
    [JsonConverter(typeof(IeNaersaDateConverter))]
    public DateTime? ExitDate { get; init; }
}

/// <summary>Reads NAERSA's "yyyy-MM-dd" and "yyyy-MM-dd HH:mm:ss" as written, and its empty strings as no date.</summary>
internal sealed class IeNaersaDateConverter : JsonConverter<DateTime?>
{
    public override bool HandleNull => true;

    public override DateTime? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => reader.TokenType switch
    {
        JsonTokenType.Null => null,
        JsonTokenType.String when string.IsNullOrWhiteSpace(reader.GetString()) => null,
        JsonTokenType.String => IeFileText.ParseDateTime(reader.GetString()) ?? throw new JsonException("Expected a date."),
        _ => throw new JsonException("Expected a date."),
    };

    public override void Write(Utf8JsonWriter writer, DateTime? value, JsonSerializerOptions options)
    {
        if (value is { } time)
            writer.WriteStringValue(time.ToString(time.TimeOfDay == TimeSpan.Zero ? "yyyy-MM-dd" : "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture));
        else
            writer.WriteNullValue();
    }
}

/// <summary>Reads text that may come as a number, with NAERSA's empty strings as nothing.</summary>
internal sealed class IeNaersaOptionalTextConverter : JsonConverter<string?>
{
    private static readonly IeRosTextConverter Text = new();

    public override bool HandleNull => true;

    public override string? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        string? text = Text.Read(ref reader, typeToConvert, options);
        return string.IsNullOrWhiteSpace(text) ? null : text.Trim();
    }

    public override void Write(Utf8JsonWriter writer, string? value, JsonSerializerOptions options)
    {
        if (value == null)
            writer.WriteNullValue();
        else
            writer.WriteStringValue(value);
    }
}
