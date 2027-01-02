using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.Incoming;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Routes;
using ArgoBooks.Core.EInvoicing.Settings;

namespace ArgoBooks.Core.EInvoicing.Mexican;

/// <summary>Who a received CFDI is made out to, from the company's side.</summary>
public enum CfdiAddressee
{
    /// <summary>The company's own RFC, or the company has no RFC to compare with.</summary>
    Company,

    /// <summary>Another business's or person's RFC.</summary>
    OtherRfc,

    /// <summary>The general public's RFC, XAXX010101000, which a business can't deduct.</summary>
    GeneralPublic
}

/// <summary>Turns a supplier's CFDI XML file into an incoming invoice, and checks it against the company's RFC and with the SAT.</summary>
public static class MexicoIncoming
{
    // The notes are constants because the incoming window translates them when it shows them.
    public const string CreditNoteNote = "This CFDI de egreso is a credit note from the supplier, so it isn't added as a new expense. Match it to the expense it credits, then lower that expense.";
    public const string PaymentNote = "This CFDI de pago is the supplier's receipt for a payment on an invoice paid later. It isn't a bill, so it isn't added as an expense; match it to the expense it pays to keep it there.";
    public const string TransferNote = "This CFDI de traslado goes with goods on the move and charges nothing, so it isn't added as an expense.";
    public const string PayrollNote = "This CFDI de nómina is a payroll receipt, not a bill, so it isn't added as an expense.";
    public const string UnstampedNote = "This file has no SAT stamp (timbre fiscal digital), so it isn't a valid CFDI yet. Ask the supplier for the stamped XML.";

    /// <summary>The warning for a CFDI made out to another RFC, with {0} its RFC and {1} the company's.</summary>
    public const string OtherRfcWarning = "This CFDI is made out to RFC {0}, not to your company's RFC {1}. Only a CFDI made out to your RFC backs an expense for tax, so ask the supplier for a new one.";

    /// <summary>The warning for a CFDI made out to the general public, with {0} the company's RFC.</summary>
    public const string GeneralPublicWarning = "This CFDI is made out to the general public (RFC XAXX010101000), not to your company, so it doesn't back an expense for tax. Ask the supplier for one made out to your RFC {0}.";

    /// <summary>The incoming invoice a CFDI file gives, or null when the file is not a CFDI. A CFDI that is no bill is listed to look at, with a note saying what it is.</summary>
    public static IncomingEInvoice? FromFile(byte[] content, string fileName, DateTime receivedAt)
    {
        if (CfdiReader.Facts(content) is not { } facts)
            return null;

        var document = facts.IsBill ? CfdiReader.Document(facts, content) : null;
        var note = facts.Type switch
        {
            CfdiTypes.Egreso => CreditNoteNote,
            CfdiTypes.Pago => PaymentNote,
            CfdiTypes.Traslado => TransferNote,
            CfdiTypes.Nomina => PayrollNote,
            _ => null
        };
        if (facts.Uuid == null)
            note = UnstampedNote;

        var currency = facts.Type == CfdiTypes.Pago ? facts.PaymentsCurrency ?? "MXN" : facts.Currency;
        return new IncomingEInvoice
        {
            Country = EInvoiceCountry.Mexico,
            Source = IncomingEInvoiceSource.File,
            ReceivedAt = receivedAt,
            SupplierName = facts.IssuerName.Length > 0 ? facts.IssuerName : facts.IssuerRfc,
            SupplierTaxId = facts.IssuerRfc.Length > 0 ? facts.IssuerRfc : null,
            Number = facts.Number,
            IssueDate = facts.IssuedAt == default ? null : facts.IssuedAt.Date,
            DueDate = document?.DueDate?.ToDateTime(TimeOnly.MinValue),
            Total = facts.Type == CfdiTypes.Pago ? facts.PaymentsTotal ?? 0m : facts.Total,
            Currency = currency is "XXX" or "" ? "MXN" : currency,
            SystemId = facts.Uuid,
            Format = EInvoiceSourceFormat.Cfdi,
            Profile = CfdiReader.ProfileOf(facts),
            FileName = fileName,
            File = content,
            Status = note == null ? IncomingEInvoiceStatus.New : IncomingEInvoiceStatus.NeedsALook,
            Note = note
        };
    }

    /// <summary>True when a CFDI with the same folio fiscal is already listed, however its file was saved.</summary>
    public static bool IsKnown(CompanyData data, IncomingEInvoice item) =>
        item.Format == EInvoiceSourceFormat.Cfdi && item.SystemId != null
        && (data.IncomingEInvoices ?? []).Any(i => i.Format == EInvoiceSourceFormat.Cfdi && string.Equals(i.SystemId, item.SystemId, StringComparison.OrdinalIgnoreCase));

    /// <summary>The company's RFC, which it keeps as its home tax registration.</summary>
    public static string? CompanyRfc(CompanyData data) =>
        EInvoiceSettingsDraft.HomeRegistration(data)?.Number is { } number && Normal(number) is { Length: > 0 } rfc ? rfc : null;

    /// <summary>Who the CFDI is made out to, compared with the company's RFC.</summary>
    public static CfdiAddressee ReceiverOf(CompanyData data, CfdiFacts facts)
    {
        var receiver = Normal(facts.ReceiverRfc);
        if (receiver == SatCatalogs.GeneralPublicRfc)
            return CfdiAddressee.GeneralPublic;
        return CompanyRfc(data) is { } own && receiver.Length > 0 && receiver != own ? CfdiAddressee.OtherRfc : CfdiAddressee.Company;
    }

    /// <summary>True when the SAT status check is switched on and the CFDI carries what it asks for.</summary>
    public static bool CanCheckStatus(IncomingEInvoice item) =>
        EInvoicingRelease.Mexico && item.Format == EInvoiceSourceFormat.Cfdi && CfdiReader.Facts(item.File) is { } facts && SatStatusClient.Expression(facts) != null;

    /// <summary>Asks the SAT about the CFDI and keeps its answer on the incoming invoice; null when the check is off or the SAT could not be reached.</summary>
    public static async Task<CfdiSatStatus?> CheckStatusAsync(CompanyData data, IncomingEInvoice item, HttpClient? http = null, TimeProvider? clock = null,
        CancellationToken cancellationToken = default)
    {
        if (!CanCheckStatus(item) || SatStatusClient.Expression(CfdiReader.Facts(item.File)!) is not { } expression)
            return null;
        var status = await new SatStatusClient(http ?? EInvoiceRouteContext.SharedHttp, clock).CheckAsync(expression, cancellationToken);
        if (status == null)
            return null;
        item.SatStatus = status;
        data.MarkAsModified();
        return status;
    }

    // Letters, digits and the & some RFCs carry, upper case, so a space or hyphen typed into the registration still matches.
    private static string Normal(string? rfc) => new((rfc ?? string.Empty).Where(c => char.IsLetterOrDigit(c) || c == '&').Select(char.ToUpperInvariant).ToArray());
}
