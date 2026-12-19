namespace ArgoBooks.Core.Models.Payroll.Us;

public enum UsFormKind
{
    W2,
    Form941,
    Form944,
    Form940,
    StateWithholding,
    StateUnemployment,
    Local,
}

/// <summary>A US payroll form the business has filed, with the figures it reported.</summary>
public class UsFiledForm
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("form")]
    public UsFormKind Form { get; set; }

    [JsonPropertyName("year")]
    public int Year { get; set; }

    [JsonPropertyName("quarter")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? Quarter { get; set; }

    [JsonPropertyName("jurisdiction")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Jurisdiction { get; set; }

    [JsonPropertyName("filedAt")]
    public DateTime FiledAt { get; set; }

    [JsonPropertyName("figures")]
    public Dictionary<string, decimal> Figures { get; set; } = [];

    /// <summary>The employees a W-2 filing's SSA file held, so a file the SSA did not process can be taken back; null when the W-2s were last filed another way.</summary>
    [JsonPropertyName("ssaFileEmployeeIds")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? SsaFileEmployeeIds { get; set; }

    /// <summary>When the W-2s were filed before that SSA file, or null when it was the first.</summary>
    [JsonPropertyName("filedBeforeSsaFile")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? FiledBeforeSsaFile { get; set; }
}
