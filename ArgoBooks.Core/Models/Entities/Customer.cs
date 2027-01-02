using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;

namespace ArgoBooks.Core.Models.Entities;

/// <summary>
/// Represents a customer in the system.
/// </summary>
public class Customer : BaseEntity, IAvatarOwner
{
    /// <summary>
    /// Customer name (person or company).
    /// </summary>
    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// Company name (if different from name).
    /// </summary>
    [JsonPropertyName("companyName")]
    public string? CompanyName { get; set; }

    /// <summary>
    /// Customer address.
    /// </summary>
    [JsonPropertyName("address")]
    public Address Address { get; set; } = new();

    /// <summary>
    /// Notes about the customer.
    /// </summary>
    [JsonPropertyName("notes")]
    public string Notes { get; set; } = string.Empty;

    /// <summary>The customer's VAT, GST or similar number, which marks it as a business for place-of-supply and reverse-charge rules.</summary>
    [JsonPropertyName("taxNumber")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? TaxNumber { get; set; }

    /// <summary>The donor's own tax number, which a nonprofit's donor documents print in countries whose rules ask for one.</summary>
    [JsonPropertyName("donorTaxId")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? DonorTaxId { get; set; }

    /// <summary>An Indian company's customer's GST status. Their GSTIN is <see cref="TaxNumber"/>.</summary>
    [JsonPropertyName("india")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public India.CustomerIndia? India { get; set; }

    /// <summary>Whether a Spanish company's customer withholds IRPF from its invoices. Null outside Spain until set.</summary>
    [JsonPropertyName("spain")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Spain.CustomerSpain? Spain { get; set; }

    /// <summary>A Brazilian company's customer's city and ISS withholding. Their CNPJ or CPF is <see cref="TaxNumber"/>.</summary>
    [JsonPropertyName("brazil")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Brazil.CustomerBrazil? Brazil { get; set; }
    /// <summary>A Pakistani company's customer's sales tax registration and province as FBR sees them. Their NTN or CNIC is <see cref="TaxNumber"/>.</summary>
    [JsonPropertyName("pakistan")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Pakistan.CustomerPakistan? Pakistan { get; set; }

    /// <summary>The customer's e-invoicing details, in a country with e-invoicing.</summary>
    [JsonPropertyName("eInvoicing")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public EInvoicing.Details.CustomerEInvoiceDetails? EInvoicing { get; set; }

    /// <summary>
    /// Free-form labels such as "Red Flag" or "2026". Their colours are kept once per company in
    /// <see cref="Models.CompanySettings.CustomerTagColors"/>.
    /// </summary>
    [JsonPropertyName("tags")]
    [JsonConverter(typeof(Services.TagListJsonConverter))]
    public List<string> Tags { get; set; } = [];

    /// <summary>
    /// Customer status.
    /// </summary>
    [JsonPropertyName("status")]
    public EntityStatus Status { get; set; } = EntityStatus.Active;

    /// <summary>
    /// The total an imported sheet gave. Reports and exports work out the total from the customer's sales instead.
    /// </summary>
    [JsonPropertyName("totalPurchases")]
    public decimal TotalPurchases { get; set; }

    /// <summary>
    /// Date of last transaction.
    /// </summary>
    [JsonPropertyName("lastTransactionDate")]
    public DateTime? LastTransactionDate { get; set; }

    /// <summary>
    /// Relative path (within the company temp directory) to the customer's avatar image,
    /// or null if no custom avatar is set. When null, initials are displayed instead.
    /// </summary>
    [JsonPropertyName("avatarFileName")]
    public string? AvatarFileName { get; set; }
}
