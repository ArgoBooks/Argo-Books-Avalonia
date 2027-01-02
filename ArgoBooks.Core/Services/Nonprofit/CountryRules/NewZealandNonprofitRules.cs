using System.Globalization;
using System.Text.RegularExpressions;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Nonprofit;
using ArgoBooks.Core.Models.Transactions;

namespace ArgoBooks.Core.Services.Nonprofit.CountryRules;

/// <summary>The amounts the New Zealand rules use, from the tax year each set starts applying, so a change is one new line.</summary>
/// <param name="FromYearEnding">The first tax year the amounts apply to, by the calendar year it ends in on 31 March.</param>
/// <param name="MinimumGift">The smallest gift that gets a donation tax credit (Income Tax Act 2007 s LD 3).</param>
/// <param name="Tier4PaymentsUnder">A charity with operating payments under this may report under the XRB's Tier 4 (NFP) Standard.</param>
/// <param name="FeeFreeIncomeUnder">A charity whose cash received from operating activities is under this pays no annual return fee.</param>
/// <param name="ReturnFee">The annual return fee Form 4B asks for otherwise.</param>
/// <param name="ReturnDueMonths">The annual return is due this many months after the balance date.</param>
public sealed record NewZealandFigures(int FromYearEnding, decimal MinimumGift, decimal Tier4PaymentsUnder, decimal FeeFreeIncomeUnder, decimal ReturnFee, int ReturnDueMonths)
{
    private static readonly NewZealandFigures[] ByYear =
    [
        new(2025, 5m, 140_000m, 10_000m, 76.67m, 6),
    ];

    /// <summary>The amounts for the tax year a day falls in.</summary>
    public static NewZealandFigures For(DateTime day)
    {
        var ending = NewZealandNonprofitRules.TaxYearStart(day).Year + 1;
        return ByYear.LastOrDefault(f => f.FromYearEnding <= ending) ?? ByYear[0];
    }
}

/// <summary>New Zealand donation receipts with what IR255 asks a donee organisation to print, the Tier 4 cash statement and the Form 4B annual return figures.</summary>
public sealed partial class NewZealandNonprofitRules : NonprofitRules
{
    /// <summary>The setup key for the organisation's IRD number.</summary>
    public const string IrdKey = "ird";

    /// <summary>The setup key for the day the organisation's donee status starts.</summary>
    public const string DoneeFromKey = "doneeFrom";

    /// <summary>The tag on a donor who gives under an instalment arrangement, whose gifts under $5 count once the year's total reaches $5.</summary>
    public const string InstalmentTag = "Instalment arrangement";

    private static readonly CultureInfo Zealand = CultureInfo.GetCultureInfo("en-NZ");

    private static readonly string[] DateForms = ["d/M/yyyy", "dd/MM/yyyy", "d MMMM yyyy", "d MMM yyyy", "yyyy-MM-dd"];

    private static readonly int[] Primary = [3, 2, 7, 6, 5, 4, 3, 2];
    private static readonly int[] Secondary = [7, 4, 3, 2, 5, 2, 7, 6];

    public override string CountryCode => "NZ";

    /// <summary>The first day of the New Zealand tax year, 1 April, that a day falls in.</summary>
    public static DateTime TaxYearStart(DateTime day) => new(day.Month >= 4 ? day.Year : day.Year - 1, 4, 1);

    /// <summary>The tax year a day falls in, as Inland Revenue writes it: the year ended 31 March 2026.</summary>
    public static string TaxYearName(DateTime day) => "the year ended 31 March " + (TaxYearStart(day).Year + 1).ToString(CultureInfo.InvariantCulture);

    public static DateTime? ParseDate(string? value) =>
        DateTime.TryParseExact(value?.Trim(), DateForms, Zealand, DateTimeStyles.None, out var day) ? day : null;

    private static string Digits(string? value) => new((value ?? string.Empty).Where(c => c is not ('-' or ' ')).ToArray());

    /// <summary>Whether an IRD number passes Inland Revenue's check digit test, from section 5.1 of its payroll specification.</summary>
    public static bool IsIrdNumber(string? value)
    {
        var digits = Digits(value);
        if (digits.Length is < 8 or > 9 || !digits.All(char.IsAsciiDigit))
            return false;
        var number = long.Parse(digits, CultureInfo.InvariantCulture);
        if (number is < 10_000_000 or > 200_000_000)
            return false;
        var body = digits[..^1].PadLeft(8, '0');
        var check = CheckDigit(body, Primary);
        if (check == 10)
            check = CheckDigit(body, Secondary);
        return check != 10 && check == digits[^1] - '0';
    }

    private static int CheckDigit(string body, int[] weights)
    {
        var remainder = body.Select((c, i) => (c - '0') * weights[i]).Sum() % 11;
        return remainder == 0 ? 0 : 11 - remainder;
    }

    /// <summary>An IRD number in groups of three from the right, as Inland Revenue prints it: 139-418-623 or 49-091-850.</summary>
    public static string FormatIrd(string? value)
    {
        var digits = Digits(value);
        if (digits.Length is < 8 or > 9)
            return digits;
        return digits.Length == 9 ? $"{digits[..3]}-{digits[3..6]}-{digits[6..]}" : $"{digits[..2]}-{digits[2..5]}-{digits[5..]}";
    }

    /// <summary>Whether a Charities Services registration number has the form the Charities Register uses, CC and digits, such as CC61847.</summary>
    public static bool IsCharitiesNumber(string? value) => CharitiesNumber().IsMatch(value?.Trim() ?? string.Empty);

    /// <summary>A donor with a name a receipt can carry, since IR255 asks for the donor's full name and a bank deposit may have none.</summary>
    public static bool HasName(Customer donor) => !string.IsNullOrWhiteSpace(donor.Name) && !NoName().IsMatch(donor.Name.Trim());

    public static bool GivesByInstalments(Customer donor) =>
        donor.Tags.Any(tag => string.Equals(tag.Trim(), InstalmentTag, StringComparison.OrdinalIgnoreCase));

    public override DonorDocumentText Text(ITranslationProvider t) => base.Text(t) with
    {
        AmountHeader = t.Translate("Paid"),
        AdvantageHeader = t.Translate("Not a donation"),
        EligibleHeader = t.Translate("Donation"),
        AmountFormat = t.Translate("{0} in donations"),
        IssueTotalLabel = t.Translate("Donations in total"),
        RulesNote = t.Translate("Each receipt carries what Inland Revenue asks for: your full name, your Charities Services registration number and IRD number, the donor's name, each donation's amount and date, and who signed it. Keep a copy of every receipt for seven years."),
        AnnualKind = t.Translate("Donations in one tax year"),
        AdvantageKind = t.Translate("Ticket paid separately"),
        GiftIncludeLabel = t.Translate("Issue a donation receipt for it"),
        GiftAdvantageLabel = t.Translate("Paid for a ticket or goods"),
        GiftAdvantageWhatLabel = t.Translate("What that part paid for, such as a dinner ticket"),
        GiftEligibleLabel = t.Translate("Donation"),
        NoneAllowed = t.Translate("No receipt")
    };

    public override IReadOnlyList<RegistrationField> RegistrationFields(ITranslationProvider t) =>
    [
        new(RegistrationField.RegistrationNumber, t.Translate("Charities Services registration number"),
            t.Translate("From the Charities Register, such as CC61847. Leave it empty if you are a donee organisation that isn't a registered charity."), 10,
            IsCharitiesNumber, t.Translate("Should be CC and five or six digits, such as CC61847.")),
        new(IrdKey, t.Translate("IRD number"),
            t.Translate("Your organisation's IRD number, from Inland Revenue's letters or myIR. Every receipt prints it."), 11,
            IsIrdNumber, t.Translate("That isn't a valid IRD number. It has 8 or 9 digits, such as 139-418-623."), Required: true),
        new(DoneeFromKey, t.Translate("Donee status from"),
            t.Translate("The day you became an approved donee organisation. Donations made before it get no receipt."), 20,
            value => ParseDate(value) != null, t.Translate("Should be a date, such as 1/07/2021."), Required: true)
    ];

    // A payment that also bought a ticket keeps that part apart, and goods get an acknowledgment with no amount.
    public override GiftFields GiftCard => new() { Advantage = true, Property = true };

    // The rules apply the setup's minimum by tax year, since the receipts page checks only the calendar year it shows.
    public override SetupSections Sections => new() { MinimumGift = false, MinimumByTaxYear = true };

    public override string FunctionsHelp(ITranslationProvider t) =>
        t.Translate("The Tier 4 statement shows fundraising costs on their own line, so funders can see how much went on raising money and how much on your work.");

    public override EmailText DefaultEmail(string language, string organization, int year, ITranslationProvider t) =>
        new($"Your donation receipt from {organization}",
            $"Thank you for supporting {organization}. Your donation receipt is attached. You can claim a tax credit for your donations in myIR.");

    public override IEnumerable<ReceiptRow> Rows(Customer donor, IReadOnlyList<Revenue> gifts, NonprofitLedger ledger, ITranslationProvider t) =>
        TaxYearGifts.UnderMinimum(donor, Receipts(donor, gifts, ledger, t), ledger, TaxYearStart, t);

    private static IEnumerable<ReceiptRow> Receipts(Customer donor, IReadOnlyList<Revenue> gifts, NonprofitLedger ledger, ITranslationProvider t)
    {
        var setup = ledger.Data.Settings.Company.Nonprofit;
        var doneeFrom = ParseDate(setup?.Field(DoneeFromKey));
        var open = TaxYearGifts.Open(donor, gifts, ledger, TaxYearStart);
        // A gift from the other calendar year is refused on its own page, so it isn't refused twice.
        var page = gifts.Select(g => g.Id).ToHashSet();
        foreach (var gift in open.Where(g => page.Contains(g.Id) && doneeFrom is { } from && g.Date.Date < from.Date))
            yield return Refused(donor, gift, ledger, BeforeDonee(t));

        var allowed = open.Where(g => doneeFrom == null || g.Date.Date >= doneeFrom.Value.Date).ToList();
        if (allowed.Count == 0)
            yield break;
        if (allowed.Any(g => ledger.GiftValue(g) == null))
        {
            yield return new ReceiptRow(donor, DonationReceiptKind.Annual, allowed, allowed.Sum(ledger.GiftAmount), 0, 0, null, ReceiptState.MissingDetail,
                Problem: DonationReceipts.WaitingForRate(t));
            yield break;
        }

        var waiting = !HasName(donor) ? NeedsName(t) : HasSigner(donor, setup) ? null : NeedsSigner(t);
        var state = waiting == null ? ReceiptState.Ready : ReceiptState.MissingDetail;

        foreach (var gift in allowed.Where(g => g.Gift!.IsNonCash))
            yield return new ReceiptRow(donor, DonationReceiptKind.NonCash, [gift], ledger.GiftAmount(gift), 0, 0, null, state, Problem: waiting);

        foreach (var gift in allowed.Where(g => !g.Gift!.IsNonCash && ledger.AdvantageOf(g) > 0))
        {
            var paid = ledger.GiftAmount(gift);
            var bought = ledger.AdvantageOf(gift);
            var donation = paid - bought;
            if (donation <= 0)
                yield return Refused(donor, gift, ledger, NothingDonated(t));
            else if (donation < NewZealandFigures.For(gift.Date).MinimumGift)
                yield return Refused(donor, gift, ledger, PartUnderFive(t));
            else
                yield return new ReceiptRow(donor, DonationReceiptKind.Single, [gift], paid, bought, donation, null, state, HasQuidProQuo: true, Problem: waiting);
        }

        var instalments = GivesByInstalments(donor);
        foreach (var year in allowed.Where(g => !g.Gift!.IsNonCash && ledger.AdvantageOf(g) == 0).GroupBy(g => TaxYearStart(g.Date)))
        {
            var minimum = NewZealandFigures.For(year.Key).MinimumGift;
            var small = year.Where(g => ledger.GiftAmount(g) < minimum).ToList();
            var counted = year.Where(g => ledger.GiftAmount(g) >= minimum).ToList();
            if (instalments && small.Sum(ledger.GiftAmount) >= minimum)
                counted = [.. year];
            else
                foreach (var gift in small.Where(g => page.Contains(g.Id)))
                    yield return Refused(donor, gift, ledger, UnderFive(t));
            if (counted.Count == 0)
                continue;

            // A receipt for a year's total needs donee status for the whole year, so otherwise each donation gets its own.
            if (doneeFrom is { } started && started.Date > year.Key && counted.Count > 1)
            {
                foreach (var gift in counted)
                    yield return new ReceiptRow(donor, DonationReceiptKind.Single, [gift], ledger.GiftAmount(gift), 0, ledger.GiftAmount(gift), null, state,
                        Problem: waiting);
                continue;
            }
            var total = counted.Sum(ledger.GiftAmount);
            yield return new ReceiptRow(donor, counted.Count == 1 ? DonationReceiptKind.Single : DonationReceiptKind.Annual, counted, total, 0, total, null,
                state, Problem: waiting);
        }
    }

    /// <summary>True when the setup names who signs and their designation, as IR255 asks, with a signature image for a receipt sent by email.</summary>
    private static bool HasSigner(Customer donor, NonprofitSetup? setup) =>
        !string.IsNullOrWhiteSpace(setup?.SignatoryName) && !string.IsNullOrWhiteSpace(setup.SignatoryTitle)
        && (string.IsNullOrWhiteSpace(donor.Email) || !string.IsNullOrWhiteSpace(setup.SignatureFileName));

    private static ReceiptRow Refused(Customer donor, Revenue gift, NonprofitLedger ledger, ReceiptProblem problem) =>
        new(donor, DonationReceiptKind.Single, [gift], ledger.GiftAmount(gift), ledger.AdvantageOf(gift), 0, null, ReceiptState.NotAllowed,
            ledger.AdvantageOf(gift) > 0, problem);

    private static ReceiptProblem BeforeDonee(ITranslationProvider t) => new(
        t.Translate("No receipt"), t.Translate("{0}: the donation was made before your donee status started"),
        t.Translate("{0} before donee status"), t.Translate("Made before your donee status started"));

    private static ReceiptProblem UnderFive(ITranslationProvider t) => new(
        t.Translate("No receipt"), string.Format(t.Translate("{0}: a donation under $5 counts only when the donor has the tag \"{1}\""), "{0}", InstalmentTag),
        t.Translate("{0} under $5"), string.Format(t.Translate("Under $5. Tag the donor \"{0}\" in Customers if they give by instalments"), InstalmentTag));

    private static ReceiptProblem PartUnderFive(ITranslationProvider t) => new(
        t.Translate("No receipt"), t.Translate("{0}: the donation part of the payment is under $5"),
        t.Translate("{0} under $5"), t.Translate("The donation part is under $5"));

    private static ReceiptProblem NothingDonated(ITranslationProvider t) => new(
        t.Translate("No receipt"), t.Translate("{0}: the whole payment bought a ticket, goods or a subscription"),
        t.Translate("{0} with nothing donated"), t.Translate("The whole payment bought something in return"));

    private static ReceiptProblem NeedsName(ITranslationProvider t) => new(
        t.Translate("Needs the donor's name"), t.Translate("{0}: a receipt needs the donor's full name"),
        t.Translate("{0} needing the donor's name"), t.Translate("Match this payment to a donor before it can be receipted"));

    private static ReceiptProblem NeedsSigner(ITranslationProvider t) => new(
        t.Translate("Needs a signer"), t.Translate("{0}: no one is set up to sign receipts"),
        t.Translate("{0} needing a signer"), t.Translate("Add who signs receipts, their role and, for emailed receipts, their signature in setup"));

    public override GiftCheck CheckGift(decimal amount, decimal advantage, Func<decimal, string> money, ITranslationProvider t)
    {
        var minimum = NewZealandFigures.For(NonprofitPack.Today).MinimumGift;
        if (advantage == 0)
            return new GiftCheck(amount, amount < minimum
                ? string.Format(t.Translate("A donation under $5 gets a receipt only when the donor has the tag \"{0}\" in Customers and the year's total reaches $5."), InstalmentTag)
                : string.Empty);
        var donation = amount - advantage;
        if (donation <= 0)
            return new GiftCheck(null, t.Translate("The whole payment bought a ticket, goods or a subscription, so no receipt can be issued."));
        if (donation < minimum)
            return new GiftCheck(null, t.Translate("The donation part is under $5, so no receipt can be issued."));
        return new GiftCheck(donation, string.Format(
            t.Translate("The receipt is for {0}, with {1} shown apart as not a donation. This holds only if the ticket could be bought without the donation; if the price included it, no part is a donation."),
            money(donation), money(advantage)));
    }

    public override string ReadyDetail(IReadOnlyList<ReceiptRow> rows, Func<decimal, string> money, ITranslationProvider t) =>
        string.Format(t.Translate("{0} in donations, each receipt within one tax year"),
            money(rows.Where(r => r.State == ReceiptState.Ready).Sum(r => r.Eligible)));

    public override byte[] Print(ReceiptPrint print) => NewZealandReceiptPdf.Render(print);

    public override string FileName(ReceiptPrint print) =>
        print.Receipt.Kind == DonationReceiptKind.NonCash ? $"Acknowledgment-{print.Receipt.Number}.pdf" : $"Donation-receipt-{print.Receipt.Number}.pdf";

    // The Tier 3 (NFP) Standard's accrual statement, with restricted funds shown as restricted reserves.
    public override StatementStyle Statement(ITranslationProvider t) => new()
    {
        Title = "Statement of Financial Performance",
        ShortTitle = "Statement of Financial Performance",
        Columns = ["General funds", "Restricted reserves", "Endowment funds", "Total"],
        Income = "Revenue",
        TotalIncome = "Total revenue",
        Expenses = "Expenses",
        TotalExpenses = "Total expenses",
        Result = "Surplus/(deficit) for the year",
        Opening = "Accumulated funds at the start of the year",
        Closing = "Accumulated funds at the end of the year",
        OtherIncome = "Other revenue",
        OtherExpenses = "Other expenses",
        Transfers = "Transfers between reserves",
        DayFirst = true
    };

    public override AuthorityReport YearlyReport(ITranslationProvider t) => new(
        t.Translate("Annual return"),
        t.Translate("The Tier 4 Statement of Cash Received and Cash Paid for the year ended 31 March, and the Form 4B figures in whole dollars to copy into your Charities Services annual return."),
        NewZealandAnnualReturn.DueDate,
        (data, year) => NewZealandAnnualReturnPdf.Render(NewZealandAnnualReturn.For(data, year)),
        year => string.Create(CultureInfo.InvariantCulture, $"Annual-return-{year}-figures.pdf"));

    [GeneratedRegex(@"^CC\d{5,6}$", RegexOptions.IgnoreCase)]
    private static partial Regex CharitiesNumber();

    [GeneratedRegex(@"^(unknown|anonymous|unnamed|no name|not known)\b", RegexOptions.IgnoreCase)]
    private static partial Regex NoName();
}
