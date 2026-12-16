using System.Text.Json.Serialization;
using ArgoBooks.Core.Enums;

namespace ArgoBooks.Core.Models.Entities;

/// <summary>The form line the user chose for an expense category, replacing the name-based guess.</summary>
public class TaxCategoryLine
{
    [JsonPropertyName("categoryId")]
    public string CategoryId { get; set; } = string.Empty;

    [JsonPropertyName("form")]
    public TaxForm Form { get; set; }

    /// <summary>A line code from <c>TaxLines</c>, or <c>TaxLines.LeftOut</c>.</summary>
    [JsonPropertyName("line")]
    public string Line { get; set; } = string.Empty;
}
