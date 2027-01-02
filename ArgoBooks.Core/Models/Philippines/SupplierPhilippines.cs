using System.Text.Json.Serialization;

namespace ArgoBooks.Core.Models.Philippines;

/// <summary>A Philippine company's supplier it withholds expanded withholding tax from, with the ATC that sets the rate, and the payee's own name when it is a person.</summary>
public sealed record SupplierPhilippines
{
    /// <summary>True when the business keeps back tax from each payment to this supplier and pays it to the BIR.</summary>
    [JsonPropertyName("withholds")]
    public bool Withholds { get; init; }

    /// <summary>The alphanumeric tax code of what the business pays for, such as WC100 for rent paid to a corporation.</summary>
    [JsonPropertyName("atc")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Atc { get; init; }

    /// <summary>A person's last name as BIR registered it, which the 2307 and the alphalist print in place of a registered name.</summary>
    [JsonPropertyName("lastName")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? LastName { get; init; }

    [JsonPropertyName("firstName")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? FirstName { get; init; }

    [JsonPropertyName("middleName")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? MiddleName { get; init; }
}

/// <summary>The expanded withholding tax kept back from one payment to a supplier, fixed when the payment was saved.</summary>
public sealed record BirExpenseWithholding
{
    [JsonPropertyName("atc")]
    public string Atc { get; init; } = string.Empty;

    /// <summary>The rate in percent, such as 5 for 5%.</summary>
    [JsonPropertyName("rate")]
    public decimal Rate { get; init; }

    /// <summary>The income payment the tax is worked out on: the amount before VAT.</summary>
    [JsonPropertyName("base")]
    public decimal Base { get; init; }

    [JsonPropertyName("tax")]
    public decimal Tax { get; init; }
}
