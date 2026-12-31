using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Records;

namespace ArgoBooks.Core.EInvoicing.Romanian;

/// <summary>The Romanian rules the shared CIUS-RO checks leave out: ANAF's code guide and the codes the upload itself needs.</summary>
public static class RomaniaChecks
{
    // Each text is a constant because the details window translates it when it shows it.
    public const string CreditSignMeaning = "A Romanian credit note shows what it takes off as positive amounts, so none of its lines can add to the invoice.";
    public const string CreditSignStep = "Make the corrective invoice take money off on every line, and issue a new invoice for anything added.";
    public const string SellerCuiMeaning = "ANAF needs your business's CUI: 2 to 10 digits, with RO in front when you pay VAT.";
    public const string SellerCuiStep = "Open Settings, then E-invoicing, and enter your CUI.";
    public const string BuyerCuiMeaning = "A Romanian business customer needs its CUI: 2 to 10 digits, with RO in front when it pays VAT.";
    public const string BuyerCuiStep = "Open the customer and enter its CUI as the tax number, or mark it as a private person.";

    public static IReadOnlyList<EInvoiceProblem> Run(CompanyData data, EInvoiceDocument d)
    {
        var problems = new List<EInvoiceProblem>();

        // ANAF's code guide (v2.9, 2.2): the lines of a 381 always carry positive values.
        if (d.TypeCode.Trim() == EInvoiceTypeCodes.CreditNote && d.Lines.Any(l => l.Quantity < 0 || l.NetAmount < 0))
            problems.Add(Problem("RO-381-POSITIVE", CreditSignMeaning, CreditSignStep, EInvoiceFieldTarget.Invoice, "LineItems"));

        // The shared BR-RO-065 already asks for a code when there is none, so this catches one ANAF can't take as the upload's cif.
        if (RomanianCui.Of(data) == null && (!string.IsNullOrWhiteSpace(d.Seller.VatId) || !string.IsNullOrWhiteSpace(d.Seller.TaxRegistrationId)))
            problems.Add(Problem("RO-SELLER-CUI", SellerCuiMeaning, SellerCuiStep, EInvoiceFieldTarget.Settings, "VatNumber"));

        var buyerCountry = d.Buyer.Address.CountryCode;
        if (!d.Buyer.IsConsumer && (string.IsNullOrEmpty(buyerCountry) || buyerCountry == "RO")
            && !string.IsNullOrWhiteSpace(d.Country.Romania?.BuyerTaxNumber) && RomanianCui.Parse(d.Country.Romania.BuyerTaxNumber) == null)
            problems.Add(Problem("RO-BUYER-CUI", BuyerCuiMeaning, BuyerCuiStep, EInvoiceFieldTarget.Customer, "TaxNumber"));

        return problems;
    }

    private static EInvoiceProblem Problem(string code, string meaning, string step, EInvoiceFieldTarget target, string field) => new()
    {
        Source = EInvoiceProblemSource.Check,
        Code = code,
        Meaning = meaning,
        WhatToDo = [step],
        Field = new EInvoiceFieldRef { Target = target, Name = field }
    };
}
