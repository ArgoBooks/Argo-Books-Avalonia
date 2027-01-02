using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.Croatian;
using ArgoBooks.Core.EInvoicing.Details;
using ArgoBooks.Core.EInvoicing.Poland;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.InvoiceTemplates;

namespace ArgoBooks.Core.EInvoicing.Printing;

/// <summary>What each e-invoicing country requires on the customer's copy; Hungary, Romania and Slovakia require nothing beyond the invoice itself.</summary>
public static partial class EInvoicePrint
{
    /// <summary>Croatia's Fiscalisation Act article 29 wording for a document before the invoice that shows payment details.</summary>
    public const string CroatianQuoteNotice = "OVO NIJE FISKALIZIRANI RAČUN";

    /// <summary>A.1112/2025 article 5(6)(a): the business could not reach its provider, so the copy carries no MARK, UID or authentication code.</summary>
    public const string GreekFailure1 = "Απώλεια Διασύνδεσης Επιχείρησης - Παρόχου - Transmission Failure_1";

    /// <summary>A.1112/2025 article 5(6)(b): the provider could not reach AADE, so the copy carries no MARK or authentication code.</summary>
    public const string GreekFailure2 = "Απώλεια Διασύνδεσης Παρόχου - ΑΑΔΕ - Transmission Failure_2";

    /// <summary>The note on the copy of an Italian invoice that SdI delivers to the customer's own channel.</summary>
    public const string ItalianCourtesyCopy = "Copia di cortesia: l'originale è la fattura elettronica trasmessa tramite il Sistema di Interscambio.";

    /// <summary>Provvedimento 433608/2022 points 3.3 and 3.4: the customer is told the original waits in their reserved area on the Agenzia delle entrate website.</summary>
    public const string ItalianReservedArea = "Copia della fattura elettronica: l'originale è messo a sua disposizione dal Sistema di Interscambio nell'area riservata del sito web dell'Agenzia delle entrate.";

    /// <summary>What the invoice's printed copy carries, or null when its country adds nothing.</summary>
    public static EInvoicePrintout? For(CompanyData data, Invoice invoice, ITranslationProvider? t = null)
    {
        if (Issued(data, invoice.EInvoice) is not { } record)
            return null;
        if (record.Country == EInvoiceCountry.Colombia)
            return ColombianInvoice(data, invoice, record);
        var printout = new EInvoicePrintout();
        AddCountry(printout, data, record, data.GetCustomer(invoice.CustomerId), invoice.EInvoiceDetails, invoice.OriginalCurrency,
            t ?? DefaultTranslationProvider.Instance);
        return printout.IsEmpty ? null : printout;
    }

    /// <summary>What a corrective document's printed copy carries: the invoice it corrects and why, then its country's marks.</summary>
    public static EInvoicePrintout? ForNote(CompanyData data, CorrectionNote note, Invoice? original, ITranslationProvider? t = null)
    {
        if (Issued(data, note.EInvoice) is not { } record)
            return null;
        t ??= DefaultTranslationProvider.Instance;
        if (record.Country == EInvoiceCountry.Mexico)
            return MexicanNote(data, note, original, record, t);
        if (record.Country == EInvoiceCountry.Colombia)
            return ColombianNote(note, original, record);
        if (record.Country == EInvoiceCountry.Spain)
            return SpanishNote(note, original);
        var printout = new EInvoicePrintout();
        if (original != null)
            printout.Field(t.Translate("Corrects invoice"), $"{original.InvoiceNumber}, {Date(original.IssueDate)}");
        printout.Field(OriginalIdLabel(record.Country, t), note.OriginalSystemId);
        printout.Field(t.Translate("Reason"), note.ReasonText);
        AddCountry(printout, data, record, data.GetCustomer(note.CustomerId), original?.EInvoiceDetails, original?.OriginalCurrency, t);
        return printout.IsEmpty ? null : printout;
    }

    /// <summary>What a quote's printed copy carries, which only a Croatian company's quote with payment details needs.</summary>
    public static EInvoicePrintout? ForQuote(CompanyData data) =>
        CroatianQuotes.ShowsPaymentDetails(data) ? new EInvoicePrintout().Notice(CroatianQuoteNotice) : null;

    // Only a record in the company's own country prints, and a document the tax system refused was never issued, so a refused CFDI prints as not stamped.
    private static EInvoiceRecord? Issued(CompanyData data, EInvoiceRecord? record) =>
        record != null && EInvoiceCountries.Of(data) == record.Country
                       && (record.Status is not (EInvoiceStatus.Rejected or EInvoiceStatus.NotNeeded)
                           || record is { Country: EInvoiceCountry.Mexico, Status: EInvoiceStatus.Rejected })
            ? record
            : null;

    private static void AddCountry(EInvoicePrintout printout, CompanyData data, EInvoiceRecord record, Customer? customer,
        InvoiceEInvoiceDetails? details, string? currency, ITranslationProvider t)
    {
        switch (record.Country)
        {
            case EInvoiceCountry.Poland:
                Poland(printout, record);
                break;
            case EInvoiceCountry.Greece:
                Greece(printout, record, details, t);
                break;
            case EInvoiceCountry.Croatia:
                Croatia(printout, data, record, details, t);
                break;
            case EInvoiceCountry.Italy:
                Italy(printout, data, record, customer);
                break;
            case EInvoiceCountry.Mexico:
                Mexico(printout, data, record, customer, details, currency, null, t);
                break;
        }
    }

    /// <summary>KSeF's QR code I under the KSeF number, or OFFLINE until it has one, and for an offline invoice QR code II under CERTYFIKAT.</summary>
    private static void Poland(EInvoicePrintout printout, EInvoiceRecord record)
    {
        if (string.IsNullOrWhiteSpace(record.Ids.QrUrl))
            return;
        printout.Qr(record.Ids.QrUrl, string.IsNullOrWhiteSpace(record.Ids.KsefNumber) ? KsefQr.OfflineLabel : record.Ids.KsefNumber);
        if (record.Offline)
            printout.Qr(record.Ids.QrUrl2, KsefQr.CertificateLabel);
    }

    /// <summary>A.1112/2025 article 5(5) and (6): provider, issue time, MARK, UID, authentication code, the provider's licence and the QR code.</summary>
    private static void Greece(EInvoicePrintout printout, EInvoiceRecord record, InvoiceEInvoiceDetails? details, ITranslationProvider t)
    {
        var ids = record.Ids;
        var noProvider = record.Offline && ids.Mark == null;
        var noTaxSystem = !noProvider && ids.Mark == null && ids.Uid != null;
        if (!noProvider && !noTaxSystem && ids.Mark == null)
            return;

        if (noProvider)
            printout.Notice(GreekFailure1);
        else if (noTaxSystem)
            printout.Notice(GreekFailure2);
        printout.Field(t.Translate("Issue time"), Time(details?.IssueTime, record.IssuedAt));
        if (!noProvider)
        {
            printout.Field("MARK", ids.Mark);
            printout.Field("UID", ids.Uid);
            if (!noTaxSystem)
                printout.Field(t.Translate("Authentication code"), ids.AuthenticationCode);
        }
        printout.Field(t.Translate("Provider"), string.Join(", ", new[] { ids.ProviderName, ids.ProviderWebsite }.Where(p => !string.IsNullOrWhiteSpace(p))));
        printout.Field(t.Translate("Provider licence"), ids.ProviderLicence);
        printout.Qr(ids.QrUrl, null);
    }

    /// <summary>Fiscalisation Act article 7 marks on a fiscalised receipt, with no JIR while the Tax Administration can't be reached (article 21).</summary>
    private static void Croatia(EInvoicePrintout printout, CompanyData data, EInvoiceRecord record, InvoiceEInvoiceDetails? details, ITranslationProvider t)
    {
        var ids = record.Ids;
        if (record.Format != EInvoiceFormat.CisRacun || string.IsNullOrWhiteSpace(ids.Zki))
            return;

        printout.Field(t.Translate("Time of issue"), CroatianTime(ids.QrUrl) ?? Time(details?.IssueTime, record.IssuedAt));
        if (details?.CroatiaOperatorOib is { Length: > 0 } oib)
        {
            var name = data.Settings.EInvoicing?.Croatia?.Operators.FirstOrDefault(o => o.Oib == oib)?.Name;
            printout.Field(t.Translate("Operator"), string.IsNullOrWhiteSpace(name) ? oib : name);
        }
        printout.Field(t.Translate("Payment method"), CroatianPayment(details?.CroatiaPaymentMethod));
        printout.Field("JIR", ids.Jir);
        printout.Field("ZKI", ids.Zki);
        printout.Qr(ids.QrUrl, null);
    }

    /// <summary>The four payment marks in the words the Fiscalisation Act gives them.</summary>
    public static string CroatianPayment(string? mark) => mark switch
    {
        "G" => "Novčanice",
        "K" => "Kartica",
        "T" => "Transakcijski račun",
        _ => "Ostalo"
    };

    // The QR address holds the exact time the ZKI was signed with, as datv=yyyyMMdd_HHmm.
    private static string? CroatianTime(string? qrUrl)
    {
        var at = qrUrl?.IndexOf("datv=", StringComparison.Ordinal) ?? -1;
        if (at < 0 || qrUrl!.Length < at + 18)
            return null;
        return DateTime.TryParseExact(qrUrl.Substring(at + 5, 13), "yyyyMMdd_HHmm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var time)
            ? time.ToString("HH:mm", CultureInfo.InvariantCulture)
            : null;
    }

    /// <summary>Provvedimento 433608/2022 point 3: a domestic customer's copy says where the original is. A customer abroad gets the copy as the invoice.</summary>
    private static void Italy(EInvoicePrintout printout, CompanyData data, EInvoiceRecord record, Customer? customer)
    {
        var country = Countries.Find(InvoiceParticulars.CustomerCountry(data, customer))?.Code;
        if (!string.IsNullOrEmpty(country) && country != "IT")
            return;
        printout.Notice(InReservedArea(record, customer) ? ItalianReservedArea : ItalianCourtesyCopy);
    }

    // SdI leaves the invoice in the reserved area for a consumer, for a business with no code or PEC, and when delivery failed.
    private static bool InReservedArea(EInvoiceRecord record, Customer? customer)
    {
        if (record.Status == EInvoiceStatus.AcceptedNotDelivered || customer == null || CustomerKind.IsConsumer(customer))
            return true;
        var code = customer.EInvoicing?.CodiceDestinatario?.Trim();
        return (string.IsNullOrEmpty(code) || code == "0000000") && string.IsNullOrWhiteSpace(customer.EInvoicing?.Pec);
    }

    private static string OriginalIdLabel(EInvoiceCountry country, ITranslationProvider t) => country switch
    {
        EInvoiceCountry.Poland => t.Translate("KSeF number of the corrected invoice"),
        EInvoiceCountry.Greece => t.Translate("MARK of the corrected invoice"),
        EInvoiceCountry.Italy => t.Translate("SdI identifier of the corrected invoice"),
        _ => string.Format(CultureInfo.InvariantCulture, t.Translate("{0} reference of the corrected invoice"), EInvoiceCountries.SystemName(country))
    };

    private static string? Time(TimeOnly? time, DateTime? issuedAt)
    {
        if (time is { } t)
            return t.ToString("HH:mm", CultureInfo.InvariantCulture);
        if (issuedAt is not { } at)
            return null;
        var utc = at.Kind == DateTimeKind.Local ? at.ToUniversalTime() : DateTime.SpecifyKind(at, DateTimeKind.Utc);
        return TimeZoneInfo.ConvertTimeFromUtc(utc, TimeZoneInfo.Local).ToString("HH:mm", CultureInfo.InvariantCulture);
    }

    private static string Date(DateTime date) => date.ToString("MMMM d, yyyy", CultureInfo.InvariantCulture);
}
