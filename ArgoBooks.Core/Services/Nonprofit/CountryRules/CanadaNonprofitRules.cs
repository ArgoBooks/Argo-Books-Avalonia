using System.Text.RegularExpressions;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Nonprofit;
using ArgoBooks.Core.Models.Transactions;

namespace ArgoBooks.Core.Services.Nonprofit.CountryRules;

/// <summary>CRA official donation receipts in English, French or both, and the restricted fund method's statement under ASNPO.</summary>
public sealed partial class CanadaNonprofitRules : NonprofitRules
{
    public override string CountryCode => "CA";

    /// <summary>The CRA's de minimis threshold: an advantage worth no more than the lesser of $75 and 10% of the gift is left off the receipt.</summary>
    public static decimal DeMinimis(decimal gift) => Math.Min(75m, gift * 0.10m);

    /// <summary>What a receipt may show as the eligible amount, or null when the advantage is over 80% of the gift and no receipt may be issued.</summary>
    public static decimal? Eligible(decimal gift, decimal advantage) =>
        advantage <= DeMinimis(gift) ? gift
        : advantage > gift * 0.8m ? null
        : gift - advantage;

    public override DonorDocumentText Text(ITranslationProvider t) => base.Text(t) with
    {
        GiftIncludeLabel = t.Translate("Issue an official receipt for it"),
        RulesNote = t.Translate("Each receipt carries what the CRA requires: your registration number, the eligible amount and an authorized signature. A copy of every receipt is kept with your books.")
    };

    public override IReadOnlyList<RegistrationField> RegistrationFields(ITranslationProvider t) =>
    [
        new(RegistrationField.RegistrationNumber, t.Translate("Charitable registration number"),
            t.Translate("As on your CRA registration letter: 9 digits, RR and 4 digits. Every official receipt prints it."),
            IsValid: value => BusinessNumber().IsMatch(value.Replace(" ", string.Empty)),
            FormatError: t.Translate("Should be 9 digits, RR and 4 digits, such as 123456789 RR 0001."), Required: true)
    ];

    public override SetupSections Sections => new() { LocationIssued = true };

    public override GiftFields GiftCard => new() { Advantage = true, Appraiser = true };

    public override string FunctionsHelp(ITranslationProvider t) =>
        t.Translate("The T3010 asks how much went on charitable programs (line 5000), management and administration (5010) and fundraising (5020).");

    public override IReadOnlyList<ReceiptLanguageChoice> ReceiptLanguages(ITranslationProvider t) =>
    [
        new(ReceiptLanguage.English, t.Translate("English")),
        new(ReceiptLanguage.French, t.Translate("French")),
        new(ReceiptLanguage.FrenchAndEnglish, t.Translate("Both, French first"))
    ];

    public override string DefaultReceiptLanguage(CompanyInfo company) =>
        RegionCodes.Normalize(company.Country, company.ProvinceState) == "QC" ? ReceiptLanguage.French : ReceiptLanguage.English;

    // The email goes to the donor, so it is written in the receipt's language rather than the app's.
    public override EmailText DefaultEmail(string language, string organization, int year, ITranslationProvider t)
    {
        var english = new EmailText($"Your {year} donation receipt from {organization}",
            $"Thank you for your support of {organization} in {year}. Your official receipt for income tax purposes is attached.");
        var french = new EmailText($"{organization}\u00A0: votre reçu officiel de don pour {year}",
            $"Merci de votre appui en {year}. Vous trouverez ci-joint votre reçu officiel de don aux fins de l’impôt sur le revenu.");
        return language switch
        {
            ReceiptLanguage.French => french,
            ReceiptLanguage.FrenchAndEnglish => new EmailText($"{french.Subject} / Your {year} donation receipt", $"{french.Message}\n\n{english.Message}"),
            _ => english
        };
    }

    public override IEnumerable<ReceiptRow> Rows(Customer donor, IReadOnlyList<Revenue> gifts, NonprofitLedger ledger, ITranslationProvider t)
    {
        var problem = DonationReceipts.HasAddress(donor) ? null : NeedsAddress(t);
        var state = problem == null ? ReceiptState.Ready : ReceiptState.MissingDetail;
        foreach (var gift in gifts.Where(g => ledger.AdvantageOf(g) > 0 || g.Gift!.IsNonCash))
        {
            var amount = ledger.GiftAmount(gift);
            var given = ledger.AdvantageOf(gift);
            var eligible = Eligible(amount, given);
            var advantage = eligible is { } e ? amount - e : given;
            yield return new ReceiptRow(donor, gift.Gift!.IsNonCash ? DonationReceiptKind.NonCash : DonationReceiptKind.Single, [gift],
                amount, advantage, eligible ?? 0, null, eligible == null ? ReceiptState.NotAllowed : state, advantage > 0,
                eligible == null ? NotAGift(t) : problem);
        }

        var cash = gifts.Where(g => ledger.AdvantageOf(g) == 0 && !g.Gift!.IsNonCash).ToList();
        if (cash.Count == 0)
            yield break;
        var total = cash.Sum(ledger.GiftAmount);
        yield return new ReceiptRow(donor, cash.Count == 1 ? DonationReceiptKind.Single : DonationReceiptKind.Annual, cash, total, 0, total, null, state,
            Problem: problem);
    }

    private static ReceiptProblem NeedsAddress(ITranslationProvider t) => new(
        t.Translate("Needs an address"), t.Translate("{0}: needs a home address"), t.Translate("{0} without an address"));

    private static ReceiptProblem NotAGift(ITranslationProvider t) => new(
        t.Translate("No receipt allowed"), t.Translate("{0}: received more than 80% of the gift back, so no receipt"),
        t.Translate("{0} got over 80% back"), t.Translate("Advantage over 80% of the gift"));

    public override GiftCheck CheckGift(decimal amount, decimal advantage, Func<decimal, string> money, ITranslationProvider t)
    {
        var eligible = Eligible(amount, advantage);
        var hint = advantage == 0
            ? string.Empty
            : eligible == null
                ? t.Translate("The advantage is more than 80% of the gift, so it isn't a gift for tax purposes and no receipt can be issued.")
                : advantage <= DeMinimis(amount)
                    ? t.Translate("The advantage is no more than $75 or 10% of the gift, so the receipt can leave it out.")
                    : string.Format(t.Translate("The receipt shows the gift, the advantage and the {0} left as the eligible amount."), money(eligible.Value));
        return new GiftCheck(eligible, hint);
    }

    public override byte[] Print(ReceiptPrint print) =>
        CraReceiptPdf.Render(print.Issuer, print.Receipt, print.Donor, print.Gifts, print.Ledger.GiftAmount, print.Year, print.Language);

    public override string FileName(ReceiptPrint print) => CraReceiptPdf.FileName(print.Receipt, print.Language);

    public override StatementStyle Statement(ITranslationProvider t) => new()
    {
        Title = "Statement of Operations and Changes in Fund Balances",
        ShortTitle = "Statement of Operations",
        Columns = ["General fund", "Restricted funds", "Endowment fund", "Total"],
        Income = "Revenue",
        TotalIncome = "Total revenue",
        Expenses = "Expenses",
        TotalExpenses = "Total expenses",
        Result = "Excess (deficiency) of revenue over expenses",
        Opening = "Fund balances, beginning of year",
        Closing = "Fund balances, end of year",
        OtherIncome = "Other revenue",
        Transfers = "Interfund transfers"
    };

    [GeneratedRegex(@"^\d{9}RR\d{4}$", RegexOptions.IgnoreCase)]
    private static partial Regex BusinessNumber();
}
