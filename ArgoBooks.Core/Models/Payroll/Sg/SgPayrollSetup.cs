namespace ArgoBooks.Core.Models.Payroll.Sg;

/// <summary>The employer's Singapore payroll setup, kept on the company information.</summary>
public class SgPayrollSetup
{
    /// <summary>The business's Unique Entity Number, which the IR8A carries.</summary>
    [JsonPropertyName("uen")]
    public string Uen { get; set; } = string.Empty;

    /// <summary>The CPF Submission Number, the UEN followed by the payment type and a serial, which the CPF submission carries.</summary>
    [JsonPropertyName("cpfSubmissionNumber")]
    public string CpfSubmissionNumber { get; set; } = string.Empty;

    /// <summary>The usual work week, which a new employee starts with.</summary>
    [JsonPropertyName("workWeek")]
    public SgWorkWeek WorkWeek { get; set; }

    [JsonPropertyName("restDay")]
    public DayOfWeek RestDay { get; set; } = DayOfWeek.Sunday;

    [JsonPropertyName("payDay")]
    public SgPayDay PayDay { get; set; }

    /// <summary>The business takes Community Chest donations from the pay of employees who sign up.</summary>
    [JsonPropertyName("communityChest")]
    public bool CommunityChest { get; set; }

    /// <summary>Registered for the Auto-Inclusion Scheme, which sends the year's IR8A figures to IRAS as a file.</summary>
    [JsonPropertyName("aisRegistered")]
    public bool AisRegistered { get; set; }

    /// <summary>The person who signs the IR8A declaration.</summary>
    [JsonPropertyName("declarantName")]
    public string DeclarantName { get; set; } = string.Empty;

    [JsonPropertyName("declarantDesignation")]
    public string DeclarantDesignation { get; set; } = string.Empty;

    [JsonPropertyName("declarantPhone")]
    public string DeclarantPhone { get; set; } = string.Empty;

    [JsonPropertyName("declarantEmail")]
    public string DeclarantEmail { get; set; } = string.Empty;

    /// <summary>The kinds of pay the business uses; empty means <see cref="SgPayItem.Defaults"/>.</summary>
    [JsonPropertyName("payItems")]
    public List<SgPayItem> PayItems { get; set; } = [];
}
