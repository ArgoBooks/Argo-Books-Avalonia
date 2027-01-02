using System.Text.RegularExpressions;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Nonprofit;
using ArgoBooks.Core.Models.Transactions;

namespace ArgoBooks.Core.Services.Nonprofit.CountryRules;

/// <summary>IRS written acknowledgments, one letter a donor for the year, and the Statement of Activities with two classes of net assets.</summary>
public sealed partial class UnitedStatesNonprofitRules : NonprofitRules
{
    public const string SidebarLabel = "Acknowledgments";

    public override string CountryCode => "US";

    /// <summary>The IRS's 2026 insubstantial benefit limits (Rev. Proc. 2025-32 section 4.33): a benefit within them is left off the acknowledgment.</summary>
    public static bool Insubstantial(decimal payment, decimal benefit) =>
        benefit <= Math.Min(payment * 0.02m, 139m) || (payment >= 69.50m && benefit <= 13.90m);

    /// <summary>A payment over $75 that bought goods or services needs a disclosure statement, whatever else the donor gave.</summary>
    public static bool NeedsDisclosure(decimal payment, decimal benefit) => payment > 75m && benefit > 0 && !Insubstantial(payment, benefit);

    public override string SidebarName => SidebarLabel;

    // A US donor gets one letter for the year, so the table counts donors.
    public override (string Singular, string? Plural) RowNoun => ("donor", "donors");

    public override DonorDocumentText Text(ITranslationProvider t) => base.Text(t) with
    {
        PageTitle = t.Translate("Donor acknowledgments"),
        NumberHeader = t.Translate("Letter"),
        AmountHeader = t.Translate("Paid"),
        AdvantageHeader = t.Translate("Goods or services"),
        EligibleHeader = t.Translate("Deductible"),
        IssuedLabel = t.Translate("Letters sent"),
        ReadyLabel = t.Translate("Letters needed"),
        AmountFormat = t.Translate("{0} deductible"),
        ReadyStatus = t.Translate("Letter needed"),
        IssueButton = t.Translate("Send acknowledgments"),
        IssueTitleFormat = t.Translate("Send {0} acknowledgments"),
        IssueCountFormat = t.Translate("{0} donors need a letter"),
        IssueTotalLabel = t.Translate("Deductible in total"),
        IssueConfirmFormat = t.Translate("Send {0} letters"),
        IssuedNoticeFormat = t.Translate("{0} letters recorded for {1}."),
        RulesNote = t.Translate("Donors need the letter before they file, by April 15. Each letter says whether they received goods or services, and what those were worth."),
        AnnualKind = t.Translate("Year-end summary"),
        AdvantageKind = t.Translate("Received goods or services"),
        GiftIncludeLabel = t.Translate("Include it in the donor's acknowledgment"),
        GiftAdvantageLabel = t.Translate("Goods or services provided"),
        GiftAdvantageWhatLabel = t.Translate("What the donor received"),
        GiftEligibleLabel = t.Translate("Deductible amount")
    };

    public override IReadOnlyList<RegistrationField> RegistrationFields(ITranslationProvider t) =>
    [
        new(RegistrationField.Ein, t.Translate("Employer identification number (EIN)"),
            t.Translate("Printed on every acknowledgment letter, with the line that you are exempt under section 501(c)(3)."), 10,
            value => EinFormat().IsMatch(value), t.Translate("Should be 9 digits, written 12-3456789."))
    ];

    // Who needs a letter is set by the IRS's $250 and $75 rules, so a minimum of the organization's own would leave out letters the law asks for.
    public override SetupSections Sections => new() { EventCosts = true, MinimumGift = false };

    public override bool AnalysesExpensesByFunction => true;

    public override string FunctionsHelp(ITranslationProvider t) =>
        t.Translate("The statement of activities shows expenses by function, as Form 990's Part IX does. Direct costs of an event come off the event's revenue instead.");

    public override EmailText DefaultEmail(string language, string organization, int year, ITranslationProvider t) =>
        new($"Your {year} giving statement from {organization}", $"Thank you for supporting {organization} in {year}. Your written acknowledgment for tax purposes is attached.");

    public override IEnumerable<ReceiptRow> Rows(Customer donor, IReadOnlyList<Revenue> gifts, NonprofitLedger ledger, ITranslationProvider t)
    {
        decimal amount = 0, benefits = 0;
        var needed = false;
        var disclosure = false;
        foreach (var gift in gifts)
        {
            var payment = ledger.GiftAmount(gift);
            // A gift of property is described without a value, which is the donor's to work out, so it stays out of the totals.
            if (gift.Gift!.IsNonCash)
            {
                needed |= payment >= 250m;
                continue;
            }
            var given = ledger.AdvantageOf(gift);
            var benefit = Insubstantial(payment, given) ? 0 : given;
            amount += payment;
            benefits += benefit;
            needed |= payment - benefit >= 250m;
            disclosure |= NeedsDisclosure(payment, given);
        }
        var state = needed || disclosure ? ReceiptState.Ready : ReceiptState.NotRequired;
        yield return new ReceiptRow(donor, gifts.Count == 1 ? DonationReceiptKind.Single : DonationReceiptKind.Annual, gifts,
            amount, benefits, amount - benefits, null, state, disclosure);
    }

    public override string ReadyDetail(IReadOnlyList<ReceiptRow> rows, Func<decimal, string> money, ITranslationProvider t) =>
        string.Format(t.Translate("{0} donors gave under $250 and need none"), rows.Count(r => r.State == ReceiptState.NotRequired));

    public override string IssueCountDetail(string firstNumber, string lastNumber, int count, ITranslationProvider t) =>
        t.Translate("Every donor who gave $250 or more in one gift, or paid over $75 and received something back.");

    public override GiftCheck CheckGift(decimal amount, decimal advantage, Func<decimal, string> money, ITranslationProvider t)
    {
        var insubstantial = advantage > 0 && Insubstantial(amount, advantage);
        var hint = advantage == 0
            ? amount >= 250 ? t.Translate("The acknowledgment will say no goods or services were provided.") : string.Empty
            : insubstantial
                ? t.Translate("Within the IRS's token-benefit limits, so the acknowledgment can leave it out.")
                : NeedsDisclosure(amount, advantage)
                    ? t.Translate("Over $75 with goods or services back, so the acknowledgment must say what they were and what they were worth.")
                    : string.Empty;
        return new GiftCheck(insubstantial ? amount : amount - advantage, hint);
    }

    public override byte[] Print(ReceiptPrint print) =>
        UsAcknowledgmentPdf.Render(print.Issuer, print.Donor, print.Year, print.Gifts.Select(g => AcknowledgedGift.From(g, print.Ledger)).ToList(),
            print.Receipt.IssuedOn, null, print.Receipt.Number, print.Receipt.ReplacesNumber);

    public override string FileName(ReceiptPrint print) => UsAcknowledgmentPdf.FileName(print.Donor.Name, print.Year);

    public override StatementStyle Statement(ITranslationProvider t) => new()
    {
        Title = "Statement of Activities",
        ShortTitle = "Statement of Activities",
        Layout = StatementLayout.ByNetAssetClass,
        Columns = ["Without donor restrictions", "With donor restrictions", "Total"],
        OtherIncome = "Other revenue"
    };

    [GeneratedRegex(@"^\d{2}-?\d{7}$")]
    private static partial Regex EinFormat();
}
