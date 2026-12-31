using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Records;

namespace ArgoBooks.Core.EInvoicing.Italian;

/// <summary>The SdI controls Argo can run before a file leaves, so a rejection that is certain is caught while the invoice is still open.</summary>
public static class ItalyChecks
{
    private static readonly HashSet<string> GenericNatura = ["N2", "N3", "N6"];

    public static IReadOnlyList<EInvoiceProblem> Run(EInvoiceDocument document)
    {
        var problems = new List<EInvoiceProblem>(document.BuildProblems);
        var italy = document.Country.Italy ?? new EInvoiceItalyData();
        var selfBilled = italy.DocumentType is "TD17" or "TD18" or "TD19";

        void Fail(string code, int? line = null)
        {
            if (problems.Any(p => p.Code == code && p.Field?.LineIndex == line))
                return;
            var problem = SdiErrors.Problem(code, EInvoiceProblemSource.Check);
            if (line != null)
                problem.Field = new EInvoiceFieldRef { Target = problem.Field?.Target ?? EInvoiceFieldTarget.Line, Name = problem.Field?.Name ?? string.Empty, LineIndex = line };
            problems.Add(problem);
        }

        var seller = document.Seller;
        var sellerCountry = FatturaPaWriter.SplitVat(seller.VatId, seller.Address.CountryCode).Country;
        if (string.IsNullOrWhiteSpace(seller.VatId) || (sellerCountry == "IT" && !ItalyFiles.IsPartitaIva(FatturaPaWriter.SplitVat(seller.VatId, "IT").Code)))
            Fail(selfBilled ? "00473" : "00300");
        if (!Complete(seller))
            Fail(SdiErrors.SellerMissing);

        if (!italy.HealthToPatient)
            CheckBuyer(document, italy, selfBilled, Fail);

        if (!document.Number.Any(char.IsAsciiDigit))
            Fail("00425");
        if (document.Lines.Count == 0)
            Fail(SdiErrors.NoLines);

        for (var i = 0; i < document.Lines.Count; i++)
        {
            var line = document.Lines[i];
            var stamp = ItalyStampDuty.IsStampLine(line.Name);
            if ((line.VatRate ?? 0m) == 0 && !stamp && string.IsNullOrWhiteSpace(line.VatCategoryName))
                Fail("00400", i);
            if (line.VatCategoryName is { } natura && GenericNatura.Contains(natura.Trim()))
                Fail("00445", i);
        }

        if (italy.PensionFund is { } fund && fund.VatRate == 0 && string.IsNullOrWhiteSpace(fund.Natura))
            Fail("00413");

        if (selfBilled)
        {
            if (sellerCountry == "IT")
                Fail("00473");
            if (string.IsNullOrWhiteSpace(document.Buyer.VatId))
                Fail("00475");
        }

        var buyerCountry = string.IsNullOrWhiteSpace(document.Buyer.VatId) ? document.Buyer.Address.CountryCode : FatturaPaWriter.SplitVat(document.Buyer.VatId, document.Buyer.Address.CountryCode).Country;
        if (sellerCountry != "IT" && !string.IsNullOrWhiteSpace(buyerCountry) && buyerCountry != "IT")
            Fail("00476");
        if (!string.IsNullOrWhiteSpace(seller.VatId) && !string.IsNullOrWhiteSpace(document.Buyer.VatId)
            && FatturaPaWriter.SplitVat(seller.VatId, "IT") == FatturaPaWriter.SplitVat(document.Buyer.VatId, "IT"))
            Fail("00471");

        return problems;
    }

    private static void CheckBuyer(EInvoiceDocument document, EInvoiceItalyData italy, bool selfBilled, Action<string, int?> fail)
    {
        var buyer = document.Buyer;
        var country = string.IsNullOrWhiteSpace(buyer.Address.CountryCode) ? "IT" : buyer.Address.CountryCode.Trim().ToUpperInvariant();
        if (!Complete(buyer))
            fail(SdiErrors.BuyerMissing, null);
        if (country == "IT" && !string.IsNullOrWhiteSpace(buyer.Address.PostCode) && buyer.Address.PostCode.Count(char.IsAsciiDigit) != 5)
            fail(SdiErrors.PostCode, null);

        var vat = FatturaPaWriter.SplitVat(buyer.VatId, country);
        if (string.IsNullOrWhiteSpace(buyer.VatId) && string.IsNullOrWhiteSpace(italy.BuyerCodiceFiscale) && country == "IT")
            fail("00417", null);
        else if (!string.IsNullOrWhiteSpace(buyer.VatId) && vat.Country == "IT" && !ItalyFiles.IsPartitaIva(vat.Code))
            fail("00305", null);
        if (!string.IsNullOrWhiteSpace(italy.BuyerCodiceFiscale) && ItalyFiles.CodiceFiscale(italy.BuyerCodiceFiscale) == null)
            fail("00306", null);

        if (selfBilled)
            return;
        var code = italy.CodiceDestinatario.Trim();
        if (code.Length is not (6 or 7) || !code.All(char.IsAsciiLetterOrDigit))
            fail("00311", null);
        else if (code.Length == 6)
            fail("00313", null);
        if (italy.PecDestinatario?.Trim().EndsWith("@pec.fatturapa.it", StringComparison.OrdinalIgnoreCase) == true)
            fail("00330", null);
    }

    private static bool Complete(EInvoiceParty party) =>
        !string.IsNullOrWhiteSpace(party.Name) && !string.IsNullOrWhiteSpace(party.Address.Line1)
        && !string.IsNullOrWhiteSpace(party.Address.City)
        && (party.Address.CountryCode is not ("IT" or "") || !string.IsNullOrWhiteSpace(party.Address.PostCode));
}
