using System.Globalization;
using System.Text.Json;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.Details;
using ArgoBooks.Core.EInvoicing.Mexican;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;

namespace ArgoBooks.Core.EInvoicing.Printing;

/// <summary>Mexico's printed CFDI (representación impresa): CFF article 29-A and RMF 2027 rule 2.7.1.7, with the QR code of Anexo 20 rubro I.D.</summary>
public static partial class EInvoicePrint
{
    /// <summary>RMF 2027 rule 2.7.1.7 fraction III: the legend on every printed copy of a CFDI.</summary>
    public const string MexicanLegend = "Este documento es una representación impresa de un CFDI";

    public const string MexicanNotStamped = "NOT STAMPED YET. This copy is not a valid CFDI until it carries the SAT's stamp.";
    public const string MexicanTestStamp = "Stamped in Facturapi's test mode. It never reached the SAT and is not a valid CFDI.";

    public const string MexicanIssuerRegimeLabel = "Issuer's tax regime (régimen fiscal)";
    public const string MexicanPlaceOfIssueLabel = "Place of issue (lugar de expedición)";
    public const string MexicanCustomerRfcLabel = "Customer's RFC";
    public const string MexicanCustomerRegimeLabel = "Customer's tax regime (régimen fiscal)";
    public const string MexicanCustomerPostalCodeLabel = "Customer's fiscal postal code";
    public const string MexicanUseLabel = "Use of the CFDI (uso CFDI)";
    public const string MexicanPaymentMethodLabel = "Payment method (método de pago)";
    public const string MexicanPaymentFormLabel = "Payment form (forma de pago)";
    public const string MexicanCurrencyLabel = "Currency (moneda)";
    public const string MexicanExchangeRateLabel = "Exchange rate (tipo de cambio)";
    public const string MexicanRelatedLabel = "Related CFDI (CFDI relacionado)";
    public const string MexicanFolioFiscalLabel = "Folio fiscal (UUID)";
    public const string MexicanIssuedOnLabel = "Issued on";
    public const string MexicanStampedOnLabel = "Stamped on";
    public const string MexicanIssuerCertificateLabel = "Issuer's CSD certificate number";
    public const string MexicanSatCertificateLabel = "SAT certificate number";
    public const string MexicanIssuerSealLabel = "Digital seal of the CFDI (sello digital del CFDI)";
    public const string MexicanSatSealLabel = "SAT's seal (sello digital del SAT)";
    public const string MexicanOriginalStringLabel = "Original string of the SAT's certification (cadena original del complemento de certificación digital del SAT)";
    public const string MexicanCancelledLabel = "Folio fiscal of the cancelled CFDI";
    public const string MexicanMotiveLabel = "Cancellation motive (motivo de cancelación)";

    // c_TipoRelacion as catCFDI_V_4_20261231.xls publishes it.
    private static readonly Dictionary<string, string> MexicanRelations = new()
    {
        ["01"] = "Nota de crédito de los documentos relacionados",
        ["02"] = "Nota de débito de los documentos relacionados",
        ["03"] = "Devolución de mercancía sobre facturas o traslados previos",
        ["04"] = "Sustitución de los CFDI previos",
        ["05"] = "Traslados de mercancías facturados previamente",
        ["06"] = "Factura generada por los traslados previos",
        ["07"] = "CFDI por aplicación de anticipo"
    };

    /// <summary>The particulars a CFDI's printed copy repeats, then once the SAT has stamped it the stamp, its seals, the cadena original and the QR code.</summary>
    /// <param name="currency">The document's currency, which an empty value leaves as the company's own.</param>
    /// <param name="relation">The CFDI a note relates to, printed until the stamped XML names it.</param>
    /// <param name="note">True for a credit or debit note, whose use and payment terms only its stamped XML gives.</param>
    private static void Mexico(EInvoicePrintout printout, CompanyData data, EInvoiceRecord record, Customer? customer,
        InvoiceEInvoiceDetails? details, string? currency, CfdiRelation? relation, ITranslationProvider t, bool note = false)
    {
        var stamp = CfdiStamp.Of(record);
        if (stamp == null && record.Status != EInvoiceStatus.Accepted)
            printout.Notice(t.Translate(MexicanNotStamped));
        else if (stamp != null && record.Environment == EInvoiceEnvironment.Test)
            printout.Notice(t.Translate(MexicanTestStamp));
        else if (stamp != null)
            printout.Notice(MexicanLegend);

        var relations = stamp?.Relations is { Count: > 0 } stamped ? stamped : relation == null ? [] : [relation];
        foreach (var related in relations)
            printout.Field(t.Translate(MexicanRelatedLabel), $"{Coded(related.Relationship, code => MexicanRelations.GetValueOrDefault(code ?? string.Empty))}: {string.Join(", ", related.Uuids)}");

        var cfdi = stamp == null ? Unstamped(data, record, customer, details, currency, note) : Stamped(stamp);
        printout.Field(t.Translate(MexicanIssuerRegimeLabel), Coded(cfdi.IssuerRegimen, SatCatalogs.RegimenName));
        printout.Field(t.Translate(MexicanPlaceOfIssueLabel), cfdi.PlaceOfIssue);
        // The customer block already prints the customer's own RFC, so only another one, such as the general public's, is added here.
        if (!string.Equals(cfdi.ReceiverRfc, customer?.TaxNumber?.Trim(), StringComparison.OrdinalIgnoreCase))
            printout.Field(t.Translate(MexicanCustomerRfcLabel), cfdi.ReceiverRfc);
        printout.Field(t.Translate(MexicanCustomerRegimeLabel), Coded(cfdi.ReceiverRegimen, SatCatalogs.RegimenName));
        printout.Field(t.Translate(MexicanCustomerPostalCodeLabel), cfdi.ReceiverPostalCode);
        printout.Field(t.Translate(MexicanUseLabel), Coded(cfdi.Use, SatCatalogs.UseName));
        printout.Field(t.Translate(MexicanPaymentMethodLabel), Coded(cfdi.PaymentMethod, SatCatalogs.PaymentMethodName));
        printout.Field(t.Translate(MexicanPaymentFormLabel), Coded(cfdi.PaymentForm, SatCatalogs.PaymentFormName));
        printout.Field(t.Translate(MexicanCurrencyLabel), cfdi.Currency);
        if (!string.IsNullOrWhiteSpace(cfdi.ExchangeRate) && !string.Equals(cfdi.Currency, "MXN", StringComparison.OrdinalIgnoreCase))
            printout.Field(t.Translate(MexicanExchangeRateLabel), $"1 {cfdi.Currency} = {cfdi.ExchangeRate} MXN");

        if (stamp == null)
        {
            printout.Field(t.Translate(MexicanFolioFiscalLabel), record.Ids.Uuid);
            printout.Field(t.Translate(MexicanSatCertificateLabel), record.Ids.SatCertificateNumber);
            return;
        }

        printout.Field(t.Translate(MexicanFolioFiscalLabel), stamp.Uuid);
        printout.Field(t.Translate(MexicanIssuedOnLabel), stamp.IssuedAt?.Replace('T', ' '));
        printout.Field(t.Translate(MexicanStampedOnLabel), stamp.StampedAt.Replace('T', ' '));
        printout.Field(t.Translate(MexicanIssuerCertificateLabel), stamp.IssuerCertificateNumber);
        printout.Field(t.Translate(MexicanSatCertificateLabel), stamp.SatCertificateNumber);
        printout.Text(t.Translate(MexicanIssuerSealLabel), stamp.Seal ?? stamp.CfdSeal);
        printout.Text(t.Translate(MexicanSatSealLabel), stamp.SatSeal);
        printout.Text(t.Translate(MexicanOriginalStringLabel), stamp.OriginalString);
        printout.Qr(stamp.VerificationUrl, null);
    }

    /// <summary>A Mexican credit or debit note prints like an invoice with the CFDI it relates to; a cancellation prints the CFDI it cancels and the SAT's motive.</summary>
    private static EInvoicePrintout? MexicanNote(CompanyData data, CorrectionNote note, Invoice? original, EInvoiceRecord record, ITranslationProvider t)
    {
        var printout = new EInvoicePrintout();
        if (original != null)
            printout.Field(t.Translate("Corrects invoice"), $"{original.InvoiceNumber}, {Date(original.IssueDate)}");
        var uuid = note.OriginalSystemId ?? original?.EInvoice?.Ids.Uuid;
        if (note.Correction is CorrectionKind.CancelInFull or CorrectionKind.FixDetails)
        {
            printout.Field(t.Translate(MexicanCancelledLabel), uuid);
            printout.Field(t.Translate(MexicanMotiveLabel), Coded(note.SatMotive, code => SatCatalogs.CancellationMotives.FirstOrDefault(m => m.Code == code)?.Name));
            printout.Field(t.Translate("Reason"), note.ReasonText);
            return printout.IsEmpty ? null : printout;
        }

        printout.Field(t.Translate("Reason"), note.ReasonText);
        var debit = note.Correction == CorrectionKind.ChargeMore || (note.Correction == null && note.Kind == DocumentKind.DebitNote);
        var relation = string.IsNullOrWhiteSpace(uuid) ? null : new CfdiRelation(debit ? "02" : "01", [uuid]);
        Mexico(printout, data, record, data.GetCustomer(note.CustomerId), null, original?.OriginalCurrency, relation, t, note: true);
        return printout.IsEmpty ? null : printout;
    }

    private sealed record CfdiParticulars(string? IssuerRegimen, string? PlaceOfIssue, string? ReceiverRfc, string? ReceiverRegimen,
        string? ReceiverPostalCode, string? Use, string? PaymentMethod, string? PaymentForm, string? Currency, string? ExchangeRate);

    private static CfdiParticulars Stamped(CfdiStamp stamp) => new(stamp.IssuerRegimen, stamp.PlaceOfIssue, stamp.ReceiverRfc, stamp.ReceiverRegimen,
        stamp.ReceiverPostalCode, stamp.Use, stamp.PaymentMethod, stamp.PaymentForm, stamp.Currency, stamp.ExchangeRate);

    // Before the stamp the copy shows what the company and the customer hold, with the general public's RFC, régimen and use for a customer without an RFC.
    private static CfdiParticulars Unstamped(CompanyData data, EInvoiceRecord record, Customer? customer, InvoiceEInvoiceDetails? details,
        string? currency, bool note)
    {
        var mexico = data.Settings.EInvoicing?.Mexico;
        var generalPublic = string.IsNullOrWhiteSpace(customer?.TaxNumber) || customer.EInvoicing?.IsConsumer == true;
        var code = (string.IsNullOrWhiteSpace(currency) ? data.Settings.Localization.Currency : currency).Trim().ToUpperInvariant();
        return new CfdiParticulars(
            mexico?.RegimenFiscal,
            mexico?.PostalCode,
            generalPublic ? SatCatalogs.GeneralPublicRfc : customer!.TaxNumber!.Trim(),
            generalPublic ? "616" : customer!.EInvoicing?.MexicoRegimenFiscal,
            generalPublic ? null : customer!.EInvoicing?.MexicoPostalCode,
            note ? null : generalPublic ? "S01" : details?.MexicoUsoCfdi ?? customer!.EInvoicing?.MexicoUsoCfdi,
            details?.MexicoMetodoPago,
            details?.MexicoFormaPago,
            code,
            code == "MXN" ? null : RequestedRate(record));
    }

    // Facturapi's create-invoice request carries the rate the CFDI is stamped with as its exchange field.
    private static string? RequestedRate(EInvoiceRecord record)
    {
        if (record.File is not { Length: > 0 } file)
            return null;
        try
        {
            using var json = JsonDocument.Parse(file);
            return json.RootElement.ValueKind == JsonValueKind.Object && json.RootElement.TryGetProperty("exchange", out var rate)
                   && rate.ValueKind == JsonValueKind.Number && rate.GetDecimal() > 0
                ? rate.GetDecimal().ToString(CultureInfo.InvariantCulture)
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string? Coded(string? code, Func<string?, string?> name) =>
        string.IsNullOrWhiteSpace(code) ? null : name(code) is { } named ? $"{code} · {named}" : code;
}
