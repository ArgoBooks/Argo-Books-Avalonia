namespace ArgoBooks.Core.Models.Payroll.Sg.Rates;

/// <summary>Where IRAS's IR8A import template is and what it must look like, its bank list, and when the IR8A is due.</summary>
public sealed class SgIr8aRules
{
    [JsonPropertyName("templateUrl")]
    public string TemplateUrl { get; set; } = string.Empty;

    /// <summary>The text in the template's cell A1, such as "version 1.0".</summary>
    [JsonPropertyName("templateVersion")]
    public string TemplateVersion { get; set; } = string.Empty;

    /// <summary>The headers of the template's row 5 in order, which a downloaded template must match before it is filled.</summary>
    [JsonPropertyName("headers")]
    public List<string> Headers { get; set; } = [];

    [JsonPropertyName("banks")]
    public List<SgBank> Banks { get; set; } = [];

    /// <summary>The number of employees at which an employer must join the Auto-Inclusion Scheme.</summary>
    [JsonPropertyName("aisThreshold")]
    public int AisThreshold { get; set; }

    [JsonPropertyName("dueMonth")]
    public int DueMonth { get; set; }

    [JsonPropertyName("dueDay")]
    public int DueDay { get; set; }

    [JsonPropertyName("maxRecordsPerFile")]
    public int MaxRecordsPerFile { get; set; }
}

/// <summary>A bank as the IR8A template's dropdown names it, with IRAS's code for it.</summary>
public sealed class SgBank
{
    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("code")]
    public string Code { get; set; } = string.Empty;
}
