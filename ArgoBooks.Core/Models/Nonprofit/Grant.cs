namespace ArgoBooks.Core.Models.Nonprofit;

/// <summary>Where a grant stands with its funder. Whether an awarded grant is running or has ended follows from its dates.</summary>
public enum GrantStage
{
    Applied,
    Awarded,
    Declined,

    /// <summary>The final report is accepted and nothing more is owed either way.</summary>
    Closed
}

public enum GrantReportKind
{
    Interim,
    Final
}

/// <summary>Money a funder gave for a purpose, with its dates, budget, payments and the reports the funder asks for.</summary>
public sealed class Grant
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    /// <summary>The funder, kept as a customer so its payments are recorded like any other revenue.</summary>
    [JsonPropertyName("funderId")]
    public string FunderId { get; set; } = string.Empty;

    /// <summary>The funder's own number for the grant, printed on every report to it.</summary>
    [JsonPropertyName("funderReference")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? FunderReference { get; set; }

    [JsonPropertyName("fundId")]
    public string FundId { get; set; } = string.Empty;

    [JsonPropertyName("amount")]
    public decimal Amount { get; set; }

    [JsonPropertyName("startDate")]
    public DateTime StartDate { get; set; }

    [JsonPropertyName("endDate")]
    public DateTime EndDate { get; set; }

    /// <summary>What the funder allows the money to be spent on, in the grant agreement's words.</summary>
    [JsonPropertyName("purpose")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Purpose { get; set; }

    [JsonPropertyName("stage")]
    public GrantStage Stage { get; set; }

    /// <summary>When the funder expects to decide on an application.</summary>
    [JsonPropertyName("decisionExpected")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? DecisionExpected { get; set; }

    /// <summary>The person at the funder the reports go to.</summary>
    [JsonPropertyName("contact")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Contact { get; set; }

    [JsonPropertyName("budget")]
    public List<GrantBudgetLine> Budget { get; set; } = [];

    [JsonPropertyName("installments")]
    public List<GrantInstallment> Installments { get; set; } = [];

    [JsonPropertyName("reports")]
    public List<GrantReport> Reports { get; set; } = [];

    [JsonPropertyName("notes")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Notes { get; set; }
}

/// <summary>One line of the budget the funder approved, against one expense category.</summary>
public sealed class GrantBudgetLine
{
    [JsonPropertyName("categoryId")]
    public string CategoryId { get; set; } = string.Empty;

    [JsonPropertyName("amount")]
    public decimal Amount { get; set; }

    [JsonPropertyName("note")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Note { get; set; }
}

/// <summary>A payment the funder makes, and the revenue record it arrived as once it has.</summary>
public sealed class GrantInstallment
{
    [JsonPropertyName("dueDate")]
    public DateTime DueDate { get; set; }

    [JsonPropertyName("amount")]
    public decimal Amount { get; set; }

    /// <summary>What must happen before the funder pays, such as accepting the final report.</summary>
    [JsonPropertyName("condition")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Condition { get; set; }

    [JsonPropertyName("revenueId")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? RevenueId { get; set; }
}

/// <summary>A report the funder asks for, covering a period of the grant.</summary>
public sealed class GrantReport
{
    [JsonPropertyName("kind")]
    public GrantReportKind Kind { get; set; }

    [JsonPropertyName("periodStart")]
    public DateTime PeriodStart { get; set; }

    [JsonPropertyName("periodEnd")]
    public DateTime PeriodEnd { get; set; }

    [JsonPropertyName("dueDate")]
    public DateTime DueDate { get; set; }

    [JsonPropertyName("sentOn")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? SentOn { get; set; }

    /// <summary>What the organization writes to the funder about spending that differs from the budget.</summary>
    [JsonPropertyName("explanation")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Explanation { get; set; }
}
