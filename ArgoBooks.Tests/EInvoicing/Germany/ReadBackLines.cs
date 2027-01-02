using System.Globalization;
using ArgoBooks.Core.EInvoicing.Model;

namespace ArgoBooks.Tests.EInvoicing.German;

/// <summary>What a reader has to bring back from a UBL or CII file, one line per fact, so a written and a read document compare line by line.</summary>
internal static class ReadBackLines
{
    /// <summary>The document's parties, references, notes, totals, VAT rows, allowances, payment and lines, leaving out what only Argo keeps.</summary>
    public static List<string> Of(EInvoiceDocument d, bool withSpecification = false)
    {
        var lines = new List<string>
        {
            $"document {d.Number} {Day(d.IssueDate)} type {d.TypeCode} {d.Currency} due {Day(d.DueDate)}",
            $"buyer reference {d.BuyerReference}; order {d.OrderReference}; contract {d.ContractReference}; project {d.ProjectReference}; terms {d.PaymentTerms}",
            Party("seller", d.Seller),
            Party("buyer", d.Buyer),
            $"delivered {Day(d.Delivery?.Date)}",
            $"totals lines {N(d.Totals.LineNetTotal)} allowances {N(d.Totals.AllowanceTotal)} charges {N(d.Totals.ChargeTotal)} net {N(d.Totals.TaxExclusive)} "
            + $"vat {N(d.Totals.TaxTotal)} gross {N(d.Totals.TaxInclusive)} prepaid {N(d.Totals.Prepaid)} rounding {N(d.Totals.Rounding)} payable {N(d.Totals.Payable)}",
            $"correction reason {d.CorrectionReason}"
        };
        if (withSpecification)
            lines.Add($"specification {d.Specification}; process {d.BusinessProcess}");
        lines.AddRange(d.Notes.Select(n => $"note {n.SubjectCode} {n.Text}"));
        lines.AddRange(d.PrecedingInvoices.Select(p => $"corrects {p.Number} of {Day(p.IssueDate)}"));
        lines.AddRange(d.VatBreakdown.Select(v => $"vat row {v.Category} {N(v.Rate)}% on {N(v.TaxableAmount)} is {N(v.TaxAmount)} {v.ExemptionReasonCode} {v.ExemptionReason}"));
        lines.AddRange(d.AllowancesCharges.Select(a => $"{(a.IsCharge ? "charge" : "allowance")} {N(a.Amount)} {a.Reason} {a.VatCategory} {N(a.VatRate)}"));
        lines.AddRange(d.PaymentInstructions.Select(p => $"payment {p.MeansCode} to {string.Join(", ", p.CreditTransfers.Select(c => c.AccountId))} reference {p.RemittanceInformation}"));
        lines.AddRange(d.Lines.Select(l => $"line {l.Id} {l.Name}: {N(l.Quantity)} {l.UnitCode} at {N(l.NetPrice)} is {N(l.NetAmount)}, {l.VatCategory} {N(l.VatRate)}%"));
        return lines;
    }

    private static string Party(string role, EInvoiceParty p) =>
        $"{role} {p.Name}; VAT {p.VatId}; tax number {p.TaxRegistrationId}; registration {Id(p.LegalRegistrationId)}; address for e-invoices {Id(p.ElectronicAddress)}; "
        + $"{p.Address.Line1}, {p.Address.PostCode} {p.Address.City}, {p.Address.Subdivision} {p.Address.CountryCode}; "
        + $"contact {p.Contact?.Name}, {p.Contact?.Phone}, {p.Contact?.Email}";

    private static string Id(EInvoiceId? id) => id == null ? string.Empty : $"{id.Scheme}:{id.Value}";

    private static string Day(DateOnly? day) => day?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? string.Empty;

    // 100.00 and 100 mean the same amount, so trailing zeros don't count.
    private static string N(decimal? value) => value?.ToString("0.##########", CultureInfo.InvariantCulture) ?? string.Empty;
}
