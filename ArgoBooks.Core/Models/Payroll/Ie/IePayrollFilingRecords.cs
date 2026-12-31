namespace ArgoBooks.Core.Models.Payroll.Ie;

/// <summary>What an Irish company has done about its payroll returns: payments, returns marked as filed, RPN and AEPN imports, payroll submissions, MyFutureFund files, Enhanced Reporting files and monthly statements accepted.</summary>
public sealed record IePayrollFilingRecords
{
    [JsonPropertyName("payments")]
    public List<PayrollPayment> Payments { get; set; } = [];

    [JsonPropertyName("returns")]
    public List<PayrollFiledReturn> Returns { get; set; } = [];

    [JsonPropertyName("rpnImports")]
    public List<IeRpnImport> RpnImports { get; set; } = [];

    [JsonPropertyName("aepnImports")]
    public List<IeAepnImport> AepnImports { get; set; } = [];

    [JsonPropertyName("submissions")]
    public List<IeSubmission> Submissions { get; set; } = [];

    [JsonPropertyName("mffFiles")]
    public List<IeMffFile> MffFiles { get; set; } = [];

    [JsonPropertyName("errFiles")]
    public List<IeErrFile> ErrFiles { get; set; } = [];

    [JsonPropertyName("statementsAccepted")]
    public List<IeStatementAccepted> StatementsAccepted { get; set; } = [];

    /// <summary>Nothing recorded, so dropping the records loses nothing.</summary>
    [JsonIgnore]
    public bool IsEmpty =>
        Payments.Count == 0 && Returns.Count == 0 && RpnImports.Count == 0 && AepnImports.Count == 0
        && Submissions.Count == 0 && MffFiles.Count == 0 && ErrFiles.Count == 0 && StatementsAccepted.Count == 0;

    /// <summary>A copy whose lists and entries are its own.</summary>
    public IePayrollFilingRecords Copy() => new()
    {
        Payments = Payments.Select(p => p with { }).ToList(),
        Returns = Returns.Select(r => r with { }).ToList(),
        RpnImports = RpnImports.Select(i => i with { }).ToList(),
        AepnImports = AepnImports.Select(i => i with { }).ToList(),
        Submissions = Submissions.Select(s => s.Copy()).ToList(),
        MffFiles = MffFiles.Select(f => f with { }).ToList(),
        ErrFiles = ErrFiles.Select(f => f with { }).ToList(),
        StatementsAccepted = StatementsAccepted.Select(s => s with { }).ToList(),
    };
}

/// <summary>An RPN file imported from ROS, with what came of it.</summary>
public sealed record IeRpnImport
{
    [JsonPropertyName("importedAt")]
    public DateTime ImportedAt { get; set; }

    [JsonPropertyName("fileName")]
    public string FileName { get; set; } = string.Empty;

    [JsonPropertyName("taxYear")]
    public int TaxYear { get; set; }

    /// <summary>The RPNs the file held.</summary>
    [JsonPropertyName("rpns")]
    public int Rpns { get; set; }

    /// <summary>The RPNs matched to an employee by PPSN and Employment ID.</summary>
    [JsonPropertyName("matched")]
    public int Matched { get; set; }

    /// <summary>The rows Revenue marked NOT FOUND.</summary>
    [JsonPropertyName("notFound")]
    public int NotFound { get; set; }

    /// <summary>The RPNs no employee matched, or older than the one already held.</summary>
    [JsonPropertyName("skipped")]
    public int Skipped { get; set; }
}

/// <summary>An AEPN file imported from the MyFutureFund portal, with what came of it.</summary>
public sealed record IeAepnImport
{
    [JsonPropertyName("importedAt")]
    public DateTime ImportedAt { get; set; }

    [JsonPropertyName("fileName")]
    public string FileName { get; set; } = string.Empty;

    [JsonPropertyName("entries")]
    public int Entries { get; set; }

    [JsonPropertyName("matched")]
    public int Matched { get; set; }

    [JsonPropertyName("skipped")]
    public int Skipped { get; set; }
}

/// <summary>A payroll submission made for a run: the file, its status and Revenue's response.</summary>
public sealed record IeSubmission
{
    [JsonPropertyName("runId")]
    public string RunId { get; set; } = string.Empty;

    [JsonPropertyName("runReference")]
    public string RunReference { get; set; } = string.Empty;

    [JsonPropertyName("submissionId")]
    public string SubmissionId { get; set; } = string.Empty;

    [JsonPropertyName("kind")]
    public IeSubmissionKind Kind { get; set; }

    [JsonPropertyName("madeAt")]
    public DateTime MadeAt { get; set; }

    [JsonPropertyName("fileName")]
    public string FileName { get; set; } = string.Empty;

    [JsonPropertyName("status")]
    public IeSubmissionStatus Status { get; set; }

    [JsonPropertyName("sentAt")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? SentAt { get; set; }

    /// <summary>The line item ids the submission sent.</summary>
    [JsonPropertyName("lineItemIds")]
    public List<string> LineItemIds { get; set; } = [];

    /// <summary>The line item ids a correction or deletion asked Revenue to delete.</summary>
    [JsonPropertyName("lineItemIdsToDelete")]
    public List<string> LineItemIdsToDelete { get; set; } = [];

    [JsonPropertyName("response")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IeSubmissionResponse? Response { get; set; }

    /// <summary>A copy whose lists and response are its own.</summary>
    public IeSubmission Copy() => this with
    {
        LineItemIds = [.. LineItemIds],
        LineItemIdsToDelete = [.. LineItemIdsToDelete],
        Response = Response?.Copy(),
    };
}

/// <summary>Revenue's response to a payroll submission: its totals and each error and warning.</summary>
public sealed record IeSubmissionResponse
{
    [JsonPropertyName("importedAt")]
    public DateTime ImportedAt { get; set; }

    [JsonPropertyName("tax")]
    public decimal Tax { get; set; }

    [JsonPropertyName("prsi")]
    public decimal Prsi { get; set; }

    [JsonPropertyName("usc")]
    public decimal Usc { get; set; }

    [JsonPropertyName("lpt")]
    public decimal Lpt { get; set; }

    /// <summary>The payslips Revenue accepted.</summary>
    [JsonPropertyName("payslips")]
    public int Payslips { get; set; }

    [JsonPropertyName("errors")]
    public List<IeSubmissionMessage> Errors { get; set; } = [];

    [JsonPropertyName("warnings")]
    public List<IeSubmissionMessage> Warnings { get; set; } = [];

    public IeSubmissionResponse Copy() => this with
    {
        Errors = Errors.Select(e => e with { }).ToList(),
        Warnings = Warnings.Select(w => w with { }).ToList(),
    };
}

/// <summary>One error or warning in Revenue's response, with the payslip it is about.</summary>
public sealed record IeSubmissionMessage
{
    [JsonPropertyName("lineItemId")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? LineItemId { get; set; }

    [JsonPropertyName("code")]
    public string Code { get; set; } = string.Empty;

    [JsonPropertyName("description")]
    public string Description { get; set; } = string.Empty;

    /// <summary>The field in the submission the message points at.</summary>
    [JsonPropertyName("path")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Path { get; set; }
}

/// <summary>A MyFutureFund contribution file made for a run.</summary>
public sealed record IeMffFile
{
    [JsonPropertyName("runId")]
    public string RunId { get; set; } = string.Empty;

    [JsonPropertyName("submissionId")]
    public string SubmissionId { get; set; } = string.Empty;

    [JsonPropertyName("fileName")]
    public string FileName { get; set; } = string.Empty;

    [JsonPropertyName("madeAt")]
    public DateTime MadeAt { get; set; }

    [JsonPropertyName("uploadedAt")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? UploadedAt { get; set; }
}

/// <summary>An Enhanced Reporting file made for a month or a payment date.</summary>
public sealed record IeErrFile
{
    /// <summary>The first day of the month the file covers; null when it covers one payment date.</summary>
    [JsonPropertyName("month")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? Month { get; set; }

    [JsonPropertyName("paymentDate")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? PaymentDate { get; set; }

    [JsonPropertyName("submissionId")]
    public string SubmissionId { get; set; } = string.Empty;

    [JsonPropertyName("fileName")]
    public string FileName { get; set; } = string.Empty;

    [JsonPropertyName("madeAt")]
    public DateTime MadeAt { get; set; }

    [JsonPropertyName("sentAt")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? SentAt { get; set; }

    /// <summary>The items the file sent, which a later correction file compares against.</summary>
    [JsonPropertyName("items")]
    public List<IeErrItem> Items { get; set; } = [];

    /// <summary>The line item ids the file asked Revenue to delete.</summary>
    [JsonPropertyName("lineItemIdsToDelete")]
    public List<string> LineItemIdsToDelete { get; set; } = [];
}

/// <summary>One expense or benefit an Enhanced Reporting file sent.</summary>
public sealed record IeErrItem
{
    [JsonPropertyName("lineItemId")]
    public string LineItemId { get; set; } = string.Empty;

    /// <summary>What the item came from, such as a pay run line's Other pay or a small benefit, so a later file can tell it changed.</summary>
    [JsonPropertyName("key")]
    public string Key { get; set; } = string.Empty;

    [JsonPropertyName("employeeId")]
    public string EmployeeId { get; set; } = string.Empty;

    [JsonPropertyName("ppsn")]
    public string Ppsn { get; set; } = string.Empty;

    [JsonPropertyName("employmentId")]
    public string EmploymentId { get; set; } = string.Empty;

    /// <summary>Revenue's category code, such as SMALL_BENEFITS_EXEMPTION.</summary>
    [JsonPropertyName("category")]
    public string Category { get; set; } = string.Empty;

    [JsonPropertyName("subCategory")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SubCategory { get; set; }

    [JsonPropertyName("paymentDate")]
    public DateTime PaymentDate { get; set; }

    [JsonPropertyName("days")]
    public int Days { get; set; }

    [JsonPropertyName("amount")]
    public decimal Amount { get; set; }
}

/// <summary>A monthly statement accepted in ROS, which fixes the month's return.</summary>
public sealed record IeStatementAccepted
{
    /// <summary>The first day of the month the statement is for.</summary>
    [JsonPropertyName("month")]
    public DateTime Month { get; set; }

    [JsonPropertyName("acceptedOn")]
    public DateTime AcceptedOn { get; set; }
}
