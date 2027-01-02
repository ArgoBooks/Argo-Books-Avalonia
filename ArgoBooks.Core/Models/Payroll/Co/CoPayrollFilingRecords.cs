namespace ArgoBooks.Core.Models.Payroll.Co;

/// <summary>What a Colombian company has done about its payroll: nómina electrónica documents and their adjustments, and PILA and withholding payments.</summary>
public sealed record CoPayrollFilingRecords
{
    [JsonPropertyName("payments")]
    public List<PayrollPayment> Payments { get; set; } = [];

    [JsonPropertyName("nomina")]
    public List<CoNominaDocument> Documents { get; set; } = [];

    [JsonIgnore]
    public bool IsEmpty => Payments.Count == 0 && Documents.Count == 0;

    public CoPayrollFilingRecords Copy() => new()
    {
        Payments = Payments.Select(p => p with { }).ToList(),
        Documents = Documents.Select(d => d with { }).ToList(),
    };
}

/// <summary>One employee's nómina electrónica for a month, or a nota de ajuste that replaces or deletes one.</summary>
public sealed record CoNominaDocument
{
    [JsonPropertyName("number")]
    public string Number { get; set; } = string.Empty;

    [JsonPropertyName("kind")]
    public CoNominaKind Kind { get; set; }

    [JsonPropertyName("month")]
    public DateTime Month { get; set; }

    [JsonPropertyName("employeeId")]
    public string EmployeeId { get; set; } = string.Empty;

    [JsonPropertyName("employeeName")]
    public string EmployeeName { get; set; } = string.Empty;

    [JsonPropertyName("documentNumber")]
    public string DocumentNumber { get; set; } = string.Empty;

    [JsonPropertyName("earned")]
    public decimal Earned { get; set; }

    [JsonPropertyName("deductions")]
    public decimal Deductions { get; set; }

    /// <summary>The Código Único de Nómina Electrónica, a SHA-384 of the document's particulars.</summary>
    [JsonPropertyName("cune")]
    public string Cune { get; set; } = string.Empty;

    [JsonPropertyName("status")]
    public CoNominaStatus Status { get; set; }

    [JsonPropertyName("issuedAt")]
    public DateTimeOffset IssuedAt { get; set; }

    [JsonPropertyName("acceptedAt")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTimeOffset? AcceptedAt { get; set; }

    /// <summary>The document a nota de ajuste replaces or deletes.</summary>
    [JsonPropertyName("adjusts")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Adjusts { get; set; }

    [JsonPropertyName("adjustsCune")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? AdjustsCune { get; set; }

    [JsonPropertyName("reason")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Reason { get; set; }

    [JsonPropertyName("runId")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? RunId { get; set; }

    /// <summary>What DIAN or Dataico said was wrong, or why the document couldn't go yet.</summary>
    [JsonPropertyName("problem")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Problem { get; set; }

    /// <summary>True for a document sent to DIAN's test environment, which doesn't count.</summary>
    [JsonPropertyName("test")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Test { get; set; }

    /// <summary>The validated XML with DIAN's answer, as Dataico returns it.</summary>
    [JsonPropertyName("xml")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public byte[]? Xml { get; set; }
}

public enum CoNominaKind { Individual, Replace, Delete }

public enum CoNominaStatus { Draft, Sent, Accepted, Rejected, Replaced, Deleted }
