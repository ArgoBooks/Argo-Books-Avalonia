using System.Globalization;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Nonprofit;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.Contractors;

namespace ArgoBooks.Core.Services.Nonprofit.CountryRules;

/// <summary>The amounts the Australian gift rules use, from the income year each set starts applying, so a change in the law is one new line.</summary>
/// <param name="FromYearEnding">The first income year the amounts apply to, by the calendar year it ends in on 30 June.</param>
/// <param name="MinimumGift">The smallest gift of money a donor may deduct, or 0 for none.</param>
/// <param name="EventContributionOver">A fund-raising event or auction contribution must be more than this (ITAA 1997 s 30-15 items 7 and 8).</param>
/// <param name="BenefitShare">What the donor receives may be worth no more than this share of the contribution.</param>
/// <param name="BenefitCap">Nor more than this amount.</param>
public sealed record AustralianGiftFigures(int FromYearEnding, decimal MinimumGift, decimal EventContributionOver, decimal BenefitShare, decimal BenefitCap)
{
    private static readonly AustralianGiftFigures[] ByYear =
    [
        new(2000, 2m, 150m, 0.20m, 150m),

        // Schedule 1 to the Treasury Laws Amendment (Delivering an Efficient and Trusted Tax System) Act 2026 (No. 58) removes the $2 minimum for gifts made from 1 July 2024.
        new(2025, 0m, 150m, 0.20m, 150m),
    ];

    /// <summary>The amounts for the income year a gift made on <paramref name="day"/> falls in.</summary>
    public static AustralianGiftFigures For(DateTime day)
    {
        var ending = AustraliaNonprofitRules.IncomeYearStart(day).Year + 1;
        return ByYear.LastOrDefault(f => f.FromYearEnding <= ending) ?? ByYear[0];
    }
}

/// <summary>Australian tax deductible receipts under ITAA 1997 s 30-228, the ACNC's Annual Information Statement figures and an income and expenditure statement.</summary>
public sealed class AustraliaNonprofitRules : NonprofitRules
{
    /// <summary>The setup key for the day the organization's deductible gift recipient status starts.</summary>
    public const string DgrFromKey = "dgrFrom";

    private static readonly CultureInfo Australian = CultureInfo.GetCultureInfo("en-AU");

    private static readonly string[] DateForms = ["d/M/yyyy", "dd/MM/yyyy", "d MMMM yyyy", "d MMM yyyy", "yyyy-MM-dd"];

    public override string CountryCode => "AU";

    /// <summary>The first day of the Australian income year, 1 July, that <paramref name="day"/> falls in.</summary>
    public static DateTime IncomeYearStart(DateTime day) => new(day.Month >= 7 ? day.Year : day.Year - 1, 7, 1);

    /// <summary>The income year a day falls in, written as the Australian Government writes it, such as 2025-26.</summary>
    public static string IncomeYearName(DateTime day)
    {
        var start = IncomeYearStart(day).Year;
        return string.Create(CultureInfo.InvariantCulture, $"{start}-{(start + 1) % 100:00}");
    }

    /// <summary>A date as typed in setup, such as 1/03/2019 or 1 March 2019, or null when it isn't one.</summary>
    public static DateTime? ParseDate(string? value) =>
        DateTime.TryParseExact(value?.Trim(), DateForms, Australian, DateTimeStyles.None, out var day) ? day : null;

    /// <summary>Whether an ABN passes the ABR's check: eleven digits, the first less one, weighted and added, divide by 89.</summary>
    public static bool IsAbn(string? value) => ContractorDetails.IsAbn(Digits(value));

    /// <summary>The ABN grouped as the ATO prints it, such as 53 736 184 925.</summary>
    public static string FormatAbn(string? value) => ContractorDetails.FormatAbn(Digits(value));

    private static string Digits(string? value) => (value ?? string.Empty).Replace(" ", string.Empty);

    /// <summary>The most what the contributor receives may be worth: the lesser of 20% of the contribution and $150.</summary>
    public static decimal BenefitLimit(decimal contribution, AustralianGiftFigures figures) => Math.Min(contribution * figures.BenefitShare, figures.BenefitCap);

    /// <summary>The deductible part of a fund-raising ticket or winning bid (s 30-15 items 7 and 8), or null when the whole payment is a purchase.</summary>
    public static decimal? Deductible(decimal contribution, decimal marketValue, AustralianGiftFigures figures) =>
        contribution <= figures.EventContributionOver || marketValue > BenefitLimit(contribution, figures) ? null : contribution - marketValue;

    /// <summary>True when a contribution is the winning bid at an auction, which item 8 covers, rather than a ticket, which item 7 covers.</summary>
    public static bool IsAuction(string? whatWasReceived) => whatWasReceived?.Contains("auction", StringComparison.OrdinalIgnoreCase) == true;

    public override DonorDocumentText Text(ITranslationProvider t) => base.Text(t) with
    {
        AdvantageHeader = t.Translate("Market value"),
        EligibleHeader = t.Translate("Deductible"),
        AmountFormat = t.Translate("{0} deductible"),
        IssueTotalLabel = t.Translate("Deductible in total"),
        RulesNote = t.Translate("Each receipt carries what section 30-228 asks for: your name, your ABN, and that it is for a gift, or for a contribution to a fund-raising event with the market value of what the contributor received. A copy of every receipt is kept with your books."),
        AnnualKind = t.Translate("Gifts in one income year"),
        AdvantageKind = t.Translate("Fund-raising event contribution"),
        GiftIncludeLabel = t.Translate("Issue a tax deductible receipt for it"),
        GiftAdvantageLabel = t.Translate("Market value incl. GST"),
        GiftAdvantageWhatLabel = t.Translate("What the donor received, such as a gala dinner ticket or an auction item"),
        GiftEligibleLabel = t.Translate("Deductible amount"),
        NoneAllowed = t.Translate("No tax receipt")
    };

    public override IReadOnlyList<RegistrationField> RegistrationFields(ITranslationProvider t) =>
    [
        new(RegistrationField.RegistrationNumber, t.Translate("ABN"),
            t.Translate("Your Australian Business Number, as ABN Lookup shows it. Every receipt prints it."), 14,
            IsAbn, t.Translate("That isn't a valid ABN. It has 11 digits, such as 53 736 184 925."), Required: true),
        new(DgrFromKey, t.Translate("DGR status from"),
            t.Translate("The day your deductible gift recipient status starts, from ABN Lookup. Gifts made before it get no tax receipt."), 20,
            value => ParseDate(value) != null, t.Translate("Should be a date, such as 1/03/2019."), Required: true)
    ];

    // Both fund-raising contributions and gifts of property are receipted, and the donor works out what property is worth.
    public override GiftFields GiftCard => new() { Advantage = true, Property = true };

    // The rules apply the setup's minimum by income year, since the receipts page checks only the calendar year it shows.
    public override SetupSections Sections => new() { MinimumGift = false, MinimumByTaxYear = true };

    public override string FunctionsHelp(ITranslationProvider t) =>
        t.Translate("The ACNC's Annual Information Statement doesn't ask for a split by function, but funders and your annual report often ask how much went on programs, management and fundraising.");

    public override EmailText DefaultEmail(string language, string organization, int year, ITranslationProvider t) =>
        new($"Your receipt from {organization}", $"Thank you for your support of {organization}. Your receipt is attached; keep it with your tax records.");

    public override IEnumerable<ReceiptRow> Rows(Customer donor, IReadOnlyList<Revenue> gifts, NonprofitLedger ledger, ITranslationProvider t) =>
        TaxYearGifts.UnderMinimum(donor, Receipts(donor, gifts, ledger, t), ledger, IncomeYearStart, t);

    private static IEnumerable<ReceiptRow> Receipts(Customer donor, IReadOnlyList<Revenue> gifts, NonprofitLedger ledger, ITranslationProvider t)
    {
        var dgrFrom = ParseDate(ledger.Data.Settings.Company.Nonprofit?.Field(DgrFromKey));
        var open = TaxYearGifts.Open(donor, gifts, ledger, IncomeYearStart);
        // A gift from the other calendar year is refused on its own page, so it isn't refused twice.
        var page = gifts.Select(g => g.Id).ToHashSet();
        foreach (var gift in open.Where(g => page.Contains(g.Id) && dgrFrom is { } from && g.Date.Date < from.Date))
            yield return Refused(donor, gift, ledger, BeforeDgr(t));

        var allowed = open.Where(g => dgrFrom == null || g.Date.Date >= dgrFrom.Value.Date).ToList();
        if (allowed.Any(g => ledger.GiftValue(g) == null))
        {
            yield return new ReceiptRow(donor, DonationReceiptKind.Annual, allowed, allowed.Sum(ledger.GiftAmount), 0, 0, null, ReceiptState.MissingDetail,
                Problem: DonationReceipts.WaitingForRate(t));
            yield break;
        }

        // A gift of property is listed without a value, since the donor works out what they can deduct for it.
        foreach (var gift in allowed.Where(g => g.Gift!.IsNonCash))
            yield return new ReceiptRow(donor, DonationReceiptKind.NonCash, [gift], ledger.GiftAmount(gift), 0, 0, null, ReceiptState.Ready);

        foreach (var gift in allowed.Where(g => !g.Gift!.IsNonCash && ledger.AdvantageOf(g) > 0))
        {
            var amount = ledger.GiftAmount(gift);
            var value = ledger.AdvantageOf(gift);
            var figures = AustralianGiftFigures.For(gift.Date);
            yield return Deductible(amount, value, figures) is { } deductible
                ? new ReceiptRow(donor, DonationReceiptKind.Single, [gift], amount, value, deductible, null, ReceiptState.Ready, HasQuidProQuo: true)
                : Refused(donor, gift, ledger, amount <= figures.EventContributionOver ? NotOverMinimum(t) : OverBenefitLimit(t));
        }

        var money = allowed.Where(g => !g.Gift!.IsNonCash && ledger.AdvantageOf(g) == 0).ToList();
        foreach (var small in money.Where(g => page.Contains(g.Id) && ledger.GiftAmount(g) < AustralianGiftFigures.For(g.Date).MinimumGift))
            yield return Refused(donor, small, ledger, UnderTwoDollars(t));
        foreach (var year in money.Where(g => ledger.GiftAmount(g) >= AustralianGiftFigures.For(g.Date).MinimumGift).GroupBy(g => IncomeYearStart(g.Date)))
        {
            var list = year.ToList();
            var total = list.Sum(ledger.GiftAmount);
            yield return new ReceiptRow(donor, list.Count == 1 ? DonationReceiptKind.Single : DonationReceiptKind.Annual, list, total, 0, total, null,
                ReceiptState.Ready);
        }
    }

    private static ReceiptRow Refused(Customer donor, Revenue gift, NonprofitLedger ledger, ReceiptProblem problem) =>
        new(donor, DonationReceiptKind.Single, [gift], ledger.GiftAmount(gift), ledger.AdvantageOf(gift), 0, null, ReceiptState.NotAllowed,
            ledger.AdvantageOf(gift) > 0, problem);

    private static ReceiptProblem BeforeDgr(ITranslationProvider t) => new(
        t.Translate("No tax receipt"), t.Translate("{0}: the gift was made before your DGR status started"),
        t.Translate("{0} before DGR status"), t.Translate("Made before your DGR status started"));

    private static ReceiptProblem NotOverMinimum(ITranslationProvider t) => new(
        t.Translate("No tax receipt"), t.Translate("{0}: a fund-raising contribution must be more than $150 to be deductible"),
        t.Translate("{0} not over $150"), t.Translate("A fund-raising contribution of $150 or less"));

    private static ReceiptProblem OverBenefitLimit(ITranslationProvider t) => new(
        t.Translate("No tax receipt"), t.Translate("{0}: what they received is worth more than 20% of the contribution, or over $150"),
        t.Translate("{0} received too much back"), t.Translate("What they received is worth too much"));

    private static ReceiptProblem UnderTwoDollars(ITranslationProvider t) => new(
        t.Translate("No tax receipt"), t.Translate("{0}: gifts under $2 made before 1 July 2024 aren't deductible"),
        t.Translate("{0} under $2"), t.Translate("Under $2, made before 1 July 2024"));

    public override GiftCheck CheckGift(decimal amount, decimal advantage, Func<decimal, string> money, ITranslationProvider t)
    {
        if (advantage == 0)
            return new GiftCheck(amount, string.Empty);
        var figures = AustralianGiftFigures.For(NonprofitPack.Today);
        var deductible = Deductible(amount, advantage, figures);
        var hint = deductible != null
            ? t.Translate("A ticket or winning bid at a fund-raising event: the receipt shows the contribution, the market value of what the donor received and what they can deduct.")
            : amount <= figures.EventContributionOver
                ? t.Translate("A fund-raising contribution must be more than $150 to be deductible, so no tax receipt can be issued.")
                : string.Format(t.Translate("What the donor received is worth more than {0}, the lesser of 20% of the contribution and $150, so it is a purchase and no tax receipt can be issued."),
                    money(BenefitLimit(amount, figures)));
        return new GiftCheck(deductible, hint);
    }

    public override string ReadyDetail(IReadOnlyList<ReceiptRow> rows, Func<decimal, string> money, ITranslationProvider t) =>
        string.Format(t.Translate("{0} deductible, each receipt within one income year"),
            money(rows.Where(r => r.State == ReceiptState.Ready).Sum(r => r.Eligible)));

    public override byte[] Print(ReceiptPrint print) => AustraliaReceiptPdf.Render(print);

    public override string FileName(ReceiptPrint print) => $"Receipt-{print.Receipt.Number}.pdf";

    public override StatementStyle Statement(ITranslationProvider t) => new()
    {
        Title = "Income and Expenditure Statement",
        ShortTitle = "Income and Expenditure Statement",
        Columns = ["General funds", "Restricted funds", "Endowment funds", "Total"],
        Income = "Revenue",
        TotalIncome = "Total revenue",
        Expenses = "Expenses",
        TotalExpenses = "Total expenses",
        Result = "Net surplus/(deficit)",
        Opening = "Funds at the start of the year",
        Closing = "Funds at the end of the year",
        OtherIncome = "Other revenue",
        OtherExpenses = "Other expenses",
        Transfers = "Transfers between funds",
        DayFirst = true
    };

    public override AuthorityReport YearlyReport(ITranslationProvider t) => new(
        t.Translate("Annual Information Statement"),
        t.Translate("The ACNC's income, expenses and balance sheet questions for the year ended 30 June, in whole dollars, to copy into the Charity Portal."),
        AustralianAis.DueDate,
        (data, year) => AustralianAisPdf.Render(AustralianAis.For(data, year)),
        year => string.Create(CultureInfo.InvariantCulture, $"AIS-{year}-figures.pdf"));
}
