using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.Models.Invoices;

namespace ArgoBooks.Core.EInvoicing.Corrections;

/// <summary>One document a correction issues.</summary>
/// <param name="TypeCode">The EN 16931 document type (BT-3): 380 invoice, 381 credit note, 383 debit note or 384 corrected invoice.</param>
/// <param name="CountryType">The country's own name for the document, such as KOR, MODIFY, STORNO, TD04, TD05 or 5.1.</param>
/// <param name="Name">The name the corrective window shows, in plain English, translated when shown.</param>
/// <param name="FollowedByNewInvoice">True when the country fixes the invoice by crediting it in full and issuing a new one with the right details.</param>
/// <param name="CitesOriginal">True when the document points at the invoice it corrects; false for a new invoice that stands on its own.</param>
public sealed record CorrectionDocument(string TypeCode, string CountryType, string Name, bool FollowedByNewInvoice = false, bool CitesOriginal = true)
{
    /// <summary>True when the document takes money off the invoice, so it books a credit note payment rather than a sale.</summary>
    public bool Credits => TypeCode == EInvoiceTypeCodes.CreditNote;
}

/// <summary>Which document each country issues for each kind of correction (design 4.3).</summary>
public static class CorrectionDocuments
{
    // The names are constants because the corrective window translates them, and the translation tool reads constants.
    public const string KorName = "Corrective invoice (KOR)";
    public const string ModifyName = "Modification (MODIFY)";
    public const string StornoName = "Cancellation (STORNO)";
    public const string Td04Name = "Credit note (TD04)";
    public const string Td05Name = "Debit note (TD05)";
    public const string GreekCreditName = "Credit note (5.1)";
    public const string GreekNewInvoiceName = "New invoice citing the MARK";
    public const string CreditNoteName = "Credit note (381)";
    public const string CorrectedInvoiceName = "Corrected invoice (384)";
    public const string DebitNoteName = "Debit note (383)";
    public const string NewInvoiceName = "New invoice (380)";
    public const string MexicanCreditName = "Credit note (CFDI de egreso)";
    public const string MexicanDebitName = "Debit note (CFDI de ingreso)";
    public const string MexicanCancelName = "Cancellation with the SAT";
    public const string MexicanReplacementName = "Replacement CFDI";
    public const string ColombianCreditName = "Credit note (nota crédito)";
    public const string ColombianDebitName = "Debit note (nota débito)";
    public const string PeruvianCreditName = "Nota de crédito electrónica";
    public const string PeruvianDebitName = "Nota de débito electrónica";
    public const string ChileanCreditName = "Nota de crédito electrónica (61)";
    public const string ChileanDebitName = "Nota de débito electrónica (56)";
    public const string SpanishDifferenceName = "Rectifying invoice by differences (R1)";
    public const string SpanishSubstitutionName = "Rectifying invoice by substitution (R1)";
    public const string BrazilCancelName = "Cancellation event (e101101)";
    public const string BrazilSubstituteName = "Substitute NFS-e (substituição)";
    public const string FbrDebitNoteName = "FBR debit note";
    public const string FbrNewInvoiceName = "New sales tax invoice";

    private static readonly CorrectionDocument Kor = new(EInvoiceTypeCodes.CreditNote, "KOR", KorName);
    private static readonly CorrectionDocument KorMore = new(EInvoiceTypeCodes.Corrected, "KOR", KorName);
    private static readonly CorrectionDocument Credit381 = new(EInvoiceTypeCodes.CreditNote, EInvoiceTypeCodes.CreditNote, CreditNoteName);
    private static readonly CorrectionDocument Corrected384 = new(EInvoiceTypeCodes.Corrected, EInvoiceTypeCodes.Corrected, CorrectedInvoiceName);

    /// <summary>The document a country issues for a kind of correction.</summary>
    public static CorrectionDocument For(EInvoiceCountry country, CorrectionKind kind) => (country, kind) switch
    {
        (EInvoiceCountry.Poland, CorrectionKind.CreditPart or CorrectionKind.CancelInFull) => Kor,
        (EInvoiceCountry.Poland, _) => KorMore,

        (EInvoiceCountry.Hungary, CorrectionKind.CancelInFull) => new(EInvoiceTypeCodes.CreditNote, "STORNO", StornoName),
        (EInvoiceCountry.Hungary, CorrectionKind.CreditPart) => new(EInvoiceTypeCodes.CreditNote, "MODIFY", ModifyName),
        (EInvoiceCountry.Hungary, _) => new(EInvoiceTypeCodes.Corrected, "MODIFY", ModifyName),

        (EInvoiceCountry.Italy, CorrectionKind.ChargeMore) => new(EInvoiceTypeCodes.DebitNote, "TD05", Td05Name),
        (EInvoiceCountry.Italy, CorrectionKind.FixDetails) => new(EInvoiceTypeCodes.CreditNote, "TD04", Td04Name, FollowedByNewInvoice: true),
        (EInvoiceCountry.Italy, _) => new(EInvoiceTypeCodes.CreditNote, "TD04", Td04Name),

        (EInvoiceCountry.Greece, CorrectionKind.ChargeMore) => new(EInvoiceTypeCodes.DebitNote, "1.6", GreekNewInvoiceName),
        (EInvoiceCountry.Greece, CorrectionKind.FixDetails) => new(EInvoiceTypeCodes.CreditNote, "5.1", GreekCreditName, FollowedByNewInvoice: true),
        (EInvoiceCountry.Greece, _) => new(EInvoiceTypeCodes.CreditNote, "5.1", GreekCreditName),

        (EInvoiceCountry.Romania, CorrectionKind.ChargeMore) => new(EInvoiceTypeCodes.Invoice, EInvoiceTypeCodes.Invoice, NewInvoiceName, CitesOriginal: false),
        (EInvoiceCountry.Romania, CorrectionKind.FixDetails) => Credit381 with { FollowedByNewInvoice = true },
        (EInvoiceCountry.Romania, _) => Credit381,

        (EInvoiceCountry.Mexico, CorrectionKind.CreditPart) => new(EInvoiceTypeCodes.CreditNote, "E", MexicanCreditName),
        (EInvoiceCountry.Mexico, CorrectionKind.ChargeMore) => new(EInvoiceTypeCodes.DebitNote, "I", MexicanDebitName),
        (EInvoiceCountry.Mexico, CorrectionKind.CancelInFull) => new(EInvoiceTypeCodes.CreditNote, "02", MexicanCancelName),
        (EInvoiceCountry.Mexico, _) => new(EInvoiceTypeCodes.CreditNote, "01", MexicanReplacementName, FollowedByNewInvoice: true),

        (EInvoiceCountry.Colombia, CorrectionKind.ChargeMore) => new(EInvoiceTypeCodes.DebitNote, "92", ColombianDebitName),
        (EInvoiceCountry.Colombia, CorrectionKind.FixDetails) => new(EInvoiceTypeCodes.CreditNote, "91", ColombianCreditName, FollowedByNewInvoice: true),
        (EInvoiceCountry.Colombia, _) => new(EInvoiceTypeCodes.CreditNote, "91", ColombianCreditName),

        (EInvoiceCountry.Peru, CorrectionKind.ChargeMore) => new(EInvoiceTypeCodes.DebitNote, "08", PeruvianDebitName),
        (EInvoiceCountry.Peru, _) => new(EInvoiceTypeCodes.CreditNote, "07", PeruvianCreditName),

        (EInvoiceCountry.Chile, CorrectionKind.ChargeMore) => new(EInvoiceTypeCodes.DebitNote, "56", ChileanDebitName),
        (EInvoiceCountry.Chile, _) => new(EInvoiceTypeCodes.CreditNote, "61", ChileanCreditName),

        (EInvoiceCountry.Spain, CorrectionKind.ChargeMore) => new(EInvoiceTypeCodes.DebitNote, "R1", SpanishDifferenceName),
        (EInvoiceCountry.Spain, CorrectionKind.FixDetails) => new(EInvoiceTypeCodes.Corrected, "R1", SpanishSubstitutionName),
        (EInvoiceCountry.Spain, _) => new(EInvoiceTypeCodes.CreditNote, "R1", SpanishDifferenceName),
        // An NFS-e is never credited or topped up: it is cancelled, or a substitute with the right figures takes its place.
        (EInvoiceCountry.Brazil, CorrectionKind.CancelInFull) => new(EInvoiceTypeCodes.CreditNote, "e101101", BrazilCancelName),
        (EInvoiceCountry.Brazil, _) => new(EInvoiceTypeCodes.Corrected, "subst", BrazilSubstituteName),

        // FBR's only note type is the debit note, which takes value off the invoice it cites; more value goes on a new invoice.
        (EInvoiceCountry.Pakistan, CorrectionKind.ChargeMore) => new(EInvoiceTypeCodes.Invoice, "4", FbrNewInvoiceName, CitesOriginal: false),
        (EInvoiceCountry.Pakistan, CorrectionKind.FixDetails) => new(EInvoiceTypeCodes.CreditNote, "9", FbrDebitNoteName, FollowedByNewInvoice: true),
        (EInvoiceCountry.Pakistan, _) => new(EInvoiceTypeCodes.CreditNote, "9", FbrDebitNoteName),

        (EInvoiceCountry.SaudiArabia, CorrectionKind.ChargeMore) => new(EInvoiceTypeCodes.DebitNote, EInvoiceTypeCodes.DebitNote, DebitNoteName),
        (EInvoiceCountry.SaudiArabia or EInvoiceCountry.UnitedArabEmirates, CorrectionKind.FixDetails) => Credit381 with { FollowedByNewInvoice = true },
        (EInvoiceCountry.UnitedArabEmirates, CorrectionKind.ChargeMore) => new(EInvoiceTypeCodes.Invoice, EInvoiceTypeCodes.Invoice, NewInvoiceName, CitesOriginal: false),

        (_, CorrectionKind.CreditPart or CorrectionKind.CancelInFull) => Credit381,
        _ => Corrected384
    };

    /// <summary>The kind of note a correction is booked as: a credit note takes money off the invoice, and anything else adds to it or leaves it as it was.</summary>
    public static DocumentKind NoteKind(EInvoiceCountry country, CorrectionKind kind) =>
        For(country, kind).Credits ? DocumentKind.CreditNote : DocumentKind.DebitNote;
}
