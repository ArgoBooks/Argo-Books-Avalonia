namespace ArgoBooks.Core.EInvoicing.Mexican;

/// <summary>The SAT's c_TipoDeComprobante codes: what a CFDI is.</summary>
public static class CfdiTypes
{
    /// <summary>Ingreso: an invoice for a sale, or a debit note.</summary>
    public const string Ingreso = "I";

    /// <summary>Egreso: a credit note for a return, discount or bonus.</summary>
    public const string Egreso = "E";

    /// <summary>Traslado: goes with goods on the move and charges nothing.</summary>
    public const string Traslado = "T";

    /// <summary>Nómina: a payroll receipt.</summary>
    public const string Nomina = "N";

    /// <summary>Pago: the receipt for a payment on an invoice paid later.</summary>
    public const string Pago = "P";
}

/// <summary>A tax a CFDI moves or withholds: its c_Impuesto code, its factor (Tasa, Cuota or Exento), its rate or amount per unit, its base and the tax.</summary>
public sealed record CfdiTax(string Tax, string Factor, decimal? Rate, decimal Base, decimal Amount)
{
    public const string Isr = "001";
    public const string Iva = "002";
    public const string Ieps = "003";

    public const string Tasa = "Tasa";
    public const string Cuota = "Cuota";
    public const string Exento = "Exento";

    public bool IsExempt => Factor == Exento;
}

/// <summary>One concepto of a CFDI, with its own taxes.</summary>
public sealed class CfdiConcept
{
    /// <summary>The c_ClaveProdServ key.</summary>
    public string ProductKey { get; init; } = string.Empty;

    /// <summary>The supplier's own item number (NoIdentificacion).</summary>
    public string? ItemNumber { get; init; }

    public decimal Quantity { get; init; }

    /// <summary>The c_ClaveUnidad key, such as E48 or H87.</summary>
    public string UnitKey { get; init; } = string.Empty;

    public string Description { get; init; } = string.Empty;

    public decimal UnitValue { get; init; }

    /// <summary>Quantity times unit value, before the discount (Importe).</summary>
    public decimal Amount { get; init; }

    public decimal Discount { get; init; }

    /// <summary>The c_ObjetoImp code, which CFDI 3.3 does not have.</summary>
    public string? TaxObject { get; init; }

    public IReadOnlyList<CfdiTax> Transferred { get; init; } = [];
    public IReadOnlyList<CfdiTax> Withheld { get; init; } = [];
}

/// <summary>Everything Argo reads from a CFDI 4.0 or 3.3 XML file, in the SAT's own terms.</summary>
public sealed class CfdiFacts
{
    /// <summary>4.0 or 3.3.</summary>
    public string Version { get; init; } = string.Empty;

    /// <summary>One of <see cref="CfdiTypes"/>.</summary>
    public string Type { get; init; } = CfdiTypes.Ingreso;

    public string? Series { get; init; }
    public string? Folio { get; init; }

    /// <summary>Serie and Folio joined by a hyphen, either one alone, or the folio fiscal when the CFDI has neither.</summary>
    public string Number { get; init; } = string.Empty;

    /// <summary>When it was issued, in the local time of the place of issue.</summary>
    public DateTime IssuedAt { get; init; }

    /// <summary>The folio fiscal from the Timbre Fiscal Digital, or null for a file the SAT never stamped.</summary>
    public string? Uuid { get; init; }

    public DateTime? StampedAt { get; init; }

    /// <summary>The last eight characters of the issuer's seal, which the SAT's status service asks for.</summary>
    public string? SealTail { get; init; }

    public string IssuerRfc { get; init; } = string.Empty;
    public string IssuerName { get; init; } = string.Empty;

    /// <summary>The issuer's c_RegimenFiscal code.</summary>
    public string? IssuerRegimen { get; init; }

    public string ReceiverRfc { get; init; } = string.Empty;
    public string? ReceiverName { get; init; }

    /// <summary>The receiver's fiscal postal code, which CFDI 4.0 carries and 3.3 does not.</summary>
    public string? ReceiverPostalCode { get; init; }

    public string? ReceiverRegimen { get; init; }

    /// <summary>The c_UsoCFDI code the receiver asked for.</summary>
    public string? ReceiverUse { get; init; }

    /// <summary>The ISO 4217 code, or XXX for a CFDI with no money in it.</summary>
    public string Currency { get; init; } = "MXN";

    /// <summary>Pesos per unit of a foreign currency (TipoCambio).</summary>
    public decimal? ExchangeRate { get; init; }

    /// <summary>PUE or PPD.</summary>
    public string? PaymentMethod { get; init; }

    /// <summary>The c_FormaPago code, such as 03 for a transfer or 99 when not yet known.</summary>
    public string? PaymentForm { get; init; }

    /// <summary>The supplier's own payment terms, free text (CondicionesDePago).</summary>
    public string? PaymentConditions { get; init; }

    /// <summary>The postal code of the place of issue (LugarExpedicion).</summary>
    public string? PlaceOfIssue { get; init; }

    public decimal SubTotal { get; init; }
    public decimal Discount { get; init; }
    public decimal Total { get; init; }

    public IReadOnlyList<CfdiConcept> Concepts { get; init; } = [];

    /// <summary>The transferred taxes, one row for each tax, factor and rate, with the CFDI's own rounded totals where it gives them.</summary>
    public IReadOnlyList<CfdiTax> Transferred { get; init; } = [];

    /// <summary>The withheld taxes, one row for each tax.</summary>
    public IReadOnlyList<CfdiTax> Withheld { get; init; } = [];

    /// <summary>State and local taxes from the Impuestos Locales complement.</summary>
    public decimal LocalTransferred { get; init; }

    public decimal LocalWithheld { get; init; }

    public IReadOnlyList<CfdiRelation> Relations { get; init; } = [];

    /// <summary>For a CFDI de pago, the total of the payments it receipts, and their currency.</summary>
    public decimal? PaymentsTotal { get; init; }

    public string? PaymentsCurrency { get; init; }

    /// <summary>True for a CFDI de ingreso or egreso, the two kinds that charge or credit something.</summary>
    public bool IsBill => Type is CfdiTypes.Ingreso or CfdiTypes.Egreso;

    public decimal WithheldTotal => Withheld.Sum(w => w.Amount) + LocalWithheld;
}
