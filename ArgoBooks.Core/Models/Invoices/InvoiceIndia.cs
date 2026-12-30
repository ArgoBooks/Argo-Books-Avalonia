using ArgoBooks.Core.Models.Common;

namespace ArgoBooks.Core.Models.Invoices;

/// <summary>What an Indian company's invoice keeps besides its lines: the document it is, where it is supplied, reverse charge and how the goods travel.</summary>
public sealed class InvoiceIndia
{
    [JsonPropertyName("kind")]
    public IndiaDocumentKind Kind { get; set; } = IndiaDocumentKind.TaxInvoice;

    /// <summary>The GST state code of the place of supply, such as "27", or "96" for an export.</summary>
    [JsonPropertyName("placeOfSupply")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? PlaceOfSupply { get; set; }

    /// <summary>True when the customer pays the GST to the government, so the total leaves it out.</summary>
    [JsonPropertyName("reverseCharge")]
    public bool ReverseCharge { get; set; }

    /// <summary>What was added to the total to reach whole rupees, negative when it was rounded down.</summary>
    [JsonPropertyName("roundOff")]
    public decimal RoundOff { get; set; }

    [JsonPropertyName("vehicleNumber")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? VehicleNumber { get; set; }

    [JsonPropertyName("distanceKm")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? DistanceKm { get; set; }

    [JsonPropertyName("transporter")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Transporter { get; set; }

    /// <summary>The transporter's document number, such as a lorry receipt.</summary>
    [JsonPropertyName("transportDocument")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? TransportDocument { get; set; }

    [JsonPropertyName("ewayBillNumber")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? EwayBillNumber { get; set; }

    /// <summary>The port the exported goods leave from, such as INNSA1.</summary>
    [JsonPropertyName("portCode")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? PortCode { get; set; }

    [JsonPropertyName("shippingBillNumber")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ShippingBillNumber { get; set; }

    [JsonPropertyName("shippingBillDate")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? ShippingBillDate { get; set; }

    /// <summary>Where the goods are delivered when it is not the customer's own address.</summary>
    [JsonPropertyName("shipTo")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Address? ShipTo { get; set; }

    /// <summary>The TCS the invoice collects on goods such as scrap, one row for each kind, or null when it collects none.</summary>
    [JsonPropertyName("tcs")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<InvoiceTcs>? Tcs { get; set; }

    /// <summary>The TCS the total includes.</summary>
    [JsonIgnore]
    public decimal TcsTotal => Tcs?.Sum(t => t.Tcs) ?? 0m;

    /// <summary>A copy the caller owns.</summary>
    public InvoiceIndia Copy()
    {
        var copy = (InvoiceIndia)MemberwiseClone();
        copy.Tcs = Tcs?.Select(t => t with { }).ToList();
        copy.ShipTo = ShipTo == null ? null : new Address
        {
            Street = ShipTo.Street, City = ShipTo.City, State = ShipTo.State, ZipCode = ShipTo.ZipCode, Country = ShipTo.Country
        };
        return copy;
    }
}
