using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.Building;
using ArgoBooks.Core.EInvoicing.Checks;
using ArgoBooks.Core.EInvoicing.Corrections;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Routes;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;

namespace ArgoBooks.Core.EInvoicing.Issuing;

/// <summary>A country module that picks the EN 16931 rule set its documents are checked against, or none when its own format's rules replace them.</summary>
public interface IEInvoiceCoreProfile
{
    EInvoiceProfile? CoreProfile(CompanyData data, EInvoiceDocument document);
}

public static partial class EInvoiceIssuer
{
    /// <summary>The rule set a country's documents are checked against when its module doesn't pick one.</summary>
    public static EInvoiceProfile DefaultProfile(EInvoiceCountry country) => country switch
    {
        EInvoiceCountry.Romania => EInvoiceProfile.CiusRo,
        EInvoiceCountry.Croatia => EInvoiceProfile.HrCius,
        EInvoiceCountry.Slovakia => EInvoiceProfile.PeppolBis,
        _ => EInvoiceProfile.En16931
    };

    static partial void RunCoreChecks(CompanyData data, EInvoiceDocument document, EInvoiceCountry country, List<EInvoiceProblem> problems)
    {
        var profile = EInvoiceModules.For(country) is IEInvoiceCoreProfile picks ? picks.CoreProfile(data, document) : DefaultProfile(country);
        if (profile is { } chosen)
            problems.AddRange(EInvoiceChecks.Run(document, chosen));
    }

    static partial void BuildCorrectionDocument(CompanyData data, Invoice invoice, CorrectionNote note, EInvoiceCountry country, ref EInvoiceDocument? document)
    {
        if (note.After == null)
            return;

        var kind = note.Correction ?? (note.Kind == DocumentKind.CreditNote ? CorrectionKind.CreditPart : CorrectionKind.ChargeMore);
        var target = CorrectionDocuments.For(country, kind);
        // A new invoice that charges more, as Romania issues, holds only what is added, as the booked note does.
        var addsOnly = !target.CitesOriginal && target.TypeCode == EInvoiceTypeCodes.Invoice;
        // Fixing details credits the whole invoice before a new one is issued, as the booked note does.
        IReadOnlyList<Models.Common.LineItem> after = kind == CorrectionKind.FixDetails && target.Credits ? [] : note.After;
        document = EInvoiceBuilder.FromCorrection(data, invoice, after, addsOnly ? EInvoiceTypeCodes.DebitNote : target.TypeCode, note.Number, note.Date,
            note.ReasonText, target.CitesOriginal ? note.OriginalSystemId ?? CorrectionNotes.SystemIdOf(invoice) : null, linesBefore: note.Before);
        if (addsOnly)
            document.TypeCode = target.TypeCode;
        if (!target.CitesOriginal)
            document.PrecedingInvoices.Clear();
    }
}
