using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;

namespace ArgoBooks.Core.Models.Entities;

/// <summary>
/// Represents a supplier.
/// </summary>
public class Supplier : BaseEntity, IAvatarOwner
{
    /// <summary>
    /// Supplier/company name.
    /// </summary>
    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// Primary contact person name.
    /// </summary>
    [JsonPropertyName("contactPerson")]
    public string ContactPerson { get; set; } = string.Empty;

    /// <summary>
    /// Supplier address.
    /// </summary>
    [JsonPropertyName("address")]
    public Address Address { get; set; } = new();

    /// <summary>
    /// Supplier website URL.
    /// </summary>
    [JsonPropertyName("website")]
    public string Website { get; set; } = string.Empty;

    /// <summary>
    /// Payment terms (e.g., Net 30).
    /// </summary>
    [JsonPropertyName("paymentTerms")]
    public string PaymentTerms { get; set; } = string.Empty;

    /// <summary>
    /// Notes about the supplier.
    /// </summary>
    [JsonPropertyName("notes")]
    public string Notes { get; set; } = string.Empty;

    /// <summary>Whether this supplier is a contractor who gets a year-end tax slip.</summary>
    [JsonPropertyName("isContractor")]
    public bool IsContractor { get; set; }

    /// <summary>Whether the contractor is a person, a business or a corporation.</summary>
    [JsonPropertyName("contractorKind")]
    public ContractorKind ContractorKind { get; set; } = ContractorKind.Person;

    /// <summary>The person's first name as it appears on their tax slip.</summary>
    [JsonPropertyName("taxGivenName")]
    public string TaxGivenName { get; set; } = string.Empty;

    /// <summary>The person's last name as it appears on their tax slip.</summary>
    [JsonPropertyName("taxSurname")]
    public string TaxSurname { get; set; } = string.Empty;

    /// <summary>The registered name of a business or corporation, when it differs from <see cref="Name"/>.</summary>
    [JsonPropertyName("taxLegalName")]
    public string TaxLegalName { get; set; } = string.Empty;

    /// <summary>The SIN, business number, SSN or EIN, stored as <c>ContractorDetails.Normalize</c> leaves it.</summary>
    [JsonPropertyName("taxNumber")]
    public string TaxNumber { get; set; } = string.Empty;

    /// <summary>An Indian company's supplier's GST status, GSTIN, reverse-charge supply, PAN and TDS.</summary>
    [JsonPropertyName("india")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public India.SupplierIndia? India { get; set; }

    /// <summary>
    /// Relative path (within the company temp directory) to the supplier's avatar image,
    /// or null if no avatar is set. May be a user-uploaded file or a favicon auto-fetched
    /// from the supplier's website. When null, initials are displayed instead.
    /// </summary>
    [JsonPropertyName("avatarFileName")]
    public string? AvatarFileName { get; set; }

    /// <summary>A Philippine company's withholding on this supplier: whether it keeps back tax from each payment, the ATC, and a person's registered name.</summary>
    [JsonPropertyName("philippines")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Philippines.SupplierPhilippines? Philippines { get; set; }

    /// <summary>True for Singapore Customs, whose import permits carry the import GST to IRAS, so its bills stay out of the InvoiceNow data the business sends.</summary>
    [JsonPropertyName("singaporeCustoms")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool IsSingaporeCustoms { get; set; }
}
