using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Reports;
using ArgoBooks.Core.Models.TaxReturn;
using ArgoBooks.Core.Services.DueDates;
using ArgoBooks.Core.Services.SalesTax;

namespace ArgoBooks.Core.Services.TaxReturn.India;

/// <summary>A line the owner types a figure into, rather than one worked out from the books.</summary>
public enum IndiaTaxInput { None, Depreciation, CashInHand }

/// <summary>The parts of India's summary, each shown as a section.</summary>
public enum IndiaTaxSectionKind { Presumptive, Particulars, Trading, ProfitAndLoss, Tax }

/// <summary>
/// One line of India's summary, with its figure so far this year and its full-year figure: an estimate while the year runs, and the year's own figure once it has ended.
/// A null figure is a column the line leaves empty, unless <see cref="IsPending"/> says it waits for something.
/// </summary>
public sealed record IndiaTaxLine(string Code, string Number, DueText Name, decimal? SoFar, decimal? FullYear)
{
    public bool IsTotal { get; init; }

    /// <summary>True while the figure waits for something the owner enters, an exchange rate or a stock cost.</summary>
    public bool IsPending { get; init; }

    public DueText? Detail { get; init; }

    public IndiaTaxInput Input { get; init; }

    /// <summary>The categories and records the figure adds up.</summary>
    public IReadOnlyList<TaxSummarySource> Sources { get; init; } = [];
}

public sealed record IndiaTaxSection(IndiaTaxSectionKind Kind, string Title, IReadOnlyList<IndiaTaxLine> Lines)
{
    // The titles are constants because the tax summary window translates them, and the translation tool reads constants.
    public const string PresumptiveBusinessTitle = "Business income (presumptive, section 44AD)";
    public const string PresumptiveBusinessNewActTitle = "Business income (presumptive, was section 44AD)";
    public const string PresumptiveProfessionTitle = "Professional income (presumptive, section 44ADA)";
    public const string PresumptiveProfessionNewActTitle = "Professional income (presumptive, was section 44ADA)";
    public const string ParticularsTitle = "Financial details at year end";
    public const string TradingTitle = "Trading account";
    public const string ProfitAndLossTitle = "Profit and loss";
    public const string TaxTitle = "Tax";

    /// <summary>Whether the section heads its columns "so far" and "full year".</summary>
    public bool HasColumns { get; init; }
}

/// <summary>The year's income tax: on the total income after rounding, the slab tax after any rebate, the surcharge and the cess, and their total after rounding.</summary>
public sealed record IndiaTaxComputation(decimal Income, decimal Tax, decimal Surcharge, decimal Cess, decimal CessPercent, decimal Total);

/// <summary>An advance tax date, with how much of the year's tax is due by then counting earlier instalments, how much was paid by then, how much of it is still unpaid, and the day it was all paid, late or not.</summary>
public sealed record IndiaAdvanceInstalment(DateTime Due, decimal Percent, decimal PayByThen, decimal Paid, decimal StillToPay, DateTime? PaidOn);

/// <summary>Why the summary is on the form it is on.</summary>
public enum IndiaFormReason { Presumptive, PresumptiveOverIncomeLimit, OptedOut, OverTurnoverLimit, NotOpenToHuf }

/// <summary>An Indian sole proprietor's or HUF's income tax for one tax year, on ITR-4 or ITR-3, with the tax and the advance tax it leads to.</summary>
public sealed class IndiaTaxReturn
{
    /// <summary>The calendar year the tax year ends in: 2027 for 2026-27.</summary>
    public required int Year { get; init; }

    public required string YearName { get; init; }

    /// <summary>The year's rules, or null when the rules file has none for it.</summary>
    public IndiaTaxYearRules? Rules { get; init; }

    public bool NeedsRates { get; init; }

    /// <summary>True while today is in the year, so the full-year figures are estimates.</summary>
    public bool Running { get; init; }

    public TaxForm Form { get; init; } = TaxForm.Itr4;

    public bool Presumptive { get; init; }

    public bool CanUsePresumptive { get; init; }

    public bool Profession { get; init; }

    public IndiaFormReason Reason { get; init; }

    public DueText? FormNote { get; init; }

    public IReadOnlyList<IndiaTaxSection> Sections { get; init; } = [];

    public IReadOnlyList<DueText> Problems { get; init; } = [];

    public IReadOnlyList<DueText> Notes { get; init; } = [];

    /// <summary>The expense categories with spending so far, on the ITR-3 lines the books case puts them on.</summary>
    public IReadOnlyList<TaxCategoryRow> Categories { get; init; } = [];

    /// <summary>The year's tax, an estimate while the year runs, or null while it waits for a figure.</summary>
    public IndiaTaxComputation? Tax { get; init; }

    /// <summary>The TDS and TCS customers took from the sales.</summary>
    public decimal TaxCredited { get; init; }

    public decimal AdvancePaid { get; init; }

    public decimal? StillToPay => Tax is { } tax ? Math.Max(0m, tax.Total - TaxCredited - AdvancePaid) : null;

    /// <summary>Whether the tax left after what others took reaches the amount from which it is paid in advance.</summary>
    public bool AdvanceTaxDue { get; init; }

    public IReadOnlyList<IndiaAdvanceInstalment> Instalments { get; init; } = [];

    /// <summary>The day the return is due, or null when the rules file no longer gives it.</summary>
    public DateTime? ReturnDue { get; init; }

    /// <summary>Whether the accounts need a tax audit by a chartered accountant, which moves the return's due date.</summary>
    public bool NeedsAudit { get; init; }

    public bool CanDownload => !NeedsRates && Rules != null && Problems.Count == 0 && Sections.All(s => s.Lines.All(l => !l.IsPending));
}

/// <summary>
/// Works out an Indian business owner's income tax summary: the presumptive scheme's share of turnover as profit on ITR-4, or the trading account and
/// profit and loss from the books on ITR-3, the tax under the chosen regime, and the advance tax due during the year.
/// </summary>
public static class IndiaIncomeTax
{
    public const string Currency = "INR";

    public static bool IsIndia(CompanyData data) => Countries.Find(data.Settings.Company.Country)?.Code == "IN";

    /// <summary>The summary of the tax year ending in <paramref name="year"/> as it stands on <paramref name="today"/>.</summary>
    public static IndiaTaxReturn Build(CompanyData data, int year, DateTime today, SalesTaxRulesService? salesTax = null, IndiaIncomeTaxRules? rules = null)
    {
        rules ??= IndiaIncomeTaxRulesService.Rules;
        var (start, _) = TaxSummaryService.Period(data, year);
        var name = IndiaFinancialYear.NameOf(start);
        if (rules?.YearOf(start) is not { } rulesYear
            || rules.FormLines("ITR-3", rulesYear.FormYear) is not { } itr3
            || rules.FormLines("ITR-4", rulesYear.FormYear) is not { } itr4)
        {
            return new IndiaTaxReturn
            {
                Year = year, YearName = name,
                Problems = [new DueText("India's income tax rules for {0} aren't in Argo Books yet. Update Argo Books to see this year.", name)]
            };
        }
        return new Work(data, year, name, today.Date, rulesYear, itr3, itr4, salesTax).Build();
    }

    /// <summary>The tax on a year's total income: the regime's slabs, the rebate for an individual, the surcharge with its marginal relief and the cess, rounded as the Act rounds them.</summary>
    public static IndiaTaxComputation TaxOn(decimal income, IndiaTaxYearRules year, bool oldRegime, bool individual)
    {
        var regime = oldRegime ? year.OldRegime : year.NewRegime;
        income = RoundTo(Math.Max(income, 0m), year.RoundTo);
        var tax = SlabTax(income, regime);
        if (individual && income <= regime.RebateIncomeLimit)
            tax -= Math.Min(tax, regime.RebateMax);
        else if (individual && regime.RebateMarginalRelief && regime.RebateIncomeLimit > 0m)
            tax = Math.Min(tax, income - regime.RebateIncomeLimit);

        var surcharge = 0m;
        var bands = regime.Surcharge.OrderBy(s => s.Over).ToList();
        var band = bands.LastOrDefault(s => income > s.Over);
        if (band != null)
        {
            surcharge = tax * band.Percent / 100m;
            // Income just over a surcharge band pays no more tax and surcharge than the income over the band's start.
            var lower = bands.LastOrDefault(s => s.Over < band.Over)?.Percent ?? 0m;
            var atStart = SlabTax(band.Over, regime) * (1m + lower / 100m);
            var cap = atStart + income - band.Over;
            if (tax + surcharge > cap)
                surcharge = Math.Max(0m, cap - tax);
        }

        var cess = (tax + surcharge) * year.CessPercent / 100m;
        return new IndiaTaxComputation(income, Round(tax), Round(surcharge), Round(cess), year.CessPercent, RoundTo(tax + surcharge + cess, year.RoundTo));
    }

    private static decimal SlabTax(decimal income, IndiaRegimeRates regime)
    {
        var tax = 0m;
        var from = 0m;
        foreach (var slab in regime.Slabs)
        {
            var to = slab.UpTo ?? decimal.MaxValue;
            if (income > from)
                tax += (Math.Min(income, to) - from) * slab.Percent / 100m;
            from = to;
        }
        return tax;
    }

    /// <summary>To the nearest multiple of the step, with a half step rounded up, as sections 288A and 288B of the 1961 Act and 516 of the 2025 Act round income and tax.</summary>
    public static decimal RoundTo(decimal amount, decimal step) => Math.Round(amount / step, 0, MidpointRounding.AwayFromZero) * step;

    /// <summary>Up to two significant figures, so a full-year estimate doesn't claim more precision than it has.</summary>
    public static decimal RoundUpTwoFigures(decimal amount)
    {
        if (amount <= 0m)
            return amount;
        var unit = 1m;
        while (amount >= unit * 100m)
            unit *= 10m;
        return Math.Ceiling(amount / unit) * unit;
    }

    /// <summary>An amount as Indians write a limit: ₹3 crore, ₹50 lakh.</summary>
    public static string Limit(decimal amount) =>
        amount >= 1_00_00_000m ? $"₹{Number(amount / 1_00_00_000m)} crore"
        : amount >= 1_00_000m ? $"₹{Number(amount / 1_00_000m)} lakh"
        : $"₹{Number(amount)}";

    public static string Percent(decimal percent) => Number(percent) + "%";

    private static string Number(decimal value) => value.ToString("0.##", CultureInfo.InvariantCulture);

    private static decimal Round(decimal amount) => Math.Round(amount, 2, MidpointRounding.AwayFromZero);

    /// <summary>Turnover split by how it was received: by bank, UPI, card or cheque, in cash, or any other way.</summary>
    private sealed record Turnover(decimal Digital, decimal Cash, decimal Other)
    {
        public decimal Total => Digital + Cash + Other;

        public Turnover Scaled(decimal factor) => new(Digital * factor, Cash * factor, Other * factor);

        public Turnover RoundedUp() => new(RoundUpTwoFigures(Digital), RoundUpTwoFigures(Cash), RoundUpTwoFigures(Other));
    }

    private sealed class Work(
        CompanyData data, int year, string name, DateTime today, IndiaTaxYearRules rules, IndiaTaxFormLines itr3, IndiaTaxFormLines itr4,
        SalesTaxRulesService? salesTax)
    {
        private readonly List<DueText> _problems = [];
        private readonly List<DueText> _notes = [];
        private DateTime _start;
        private DateTime _end;
        private DateTime _through;
        private bool _running;

        public IndiaTaxReturn Build()
        {
            (_start, _end) = TaxSummaryService.Period(data, year);
            _running = today <= _end;
            _through = _running ? today : _end;
            var inputs = TaxSummaryService.InputsFor(data, year);
            var profession = data.Settings.Company.India?.IsProfession == true;
            var p = rules.Presumptive;

            var soFarFigures = Figures(_through);
            var books = TaxSummaryService.Build(data, TaxForm.Itr3, year, salesTax, _through);
            if (soFarFigures == null || books.NeedsRates)
                return new IndiaTaxReturn { Year = year, YearName = name, Rules = rules, NeedsRates = true, Running = _running };
            NoteWaiting();

            var cutoff = rules.ReturnDue is { } due ? rules.After(due.WithoutAudit) : (DateTime?)null;
            var (soFar, unpaid, unpaidIsDigital) = Split(_through, Takings(soFarFigures), cutoff);

            // A running year's full-year figures scale up the months already over, or the days so far in the year's first month.
            var months = (_through.Year - _start.Year) * 12 + _through.Month - _start.Month;
            var factor = months > 0 ? 12m / months : ((_end - _start).Days + 1m) / ((_through - _start).Days + 1m);
            var baseEnd = months > 0 ? _start.AddMonths(months).AddDays(-1) : _through;
            Turnover full;
            // The limits are tested on the estimate before it is rounded up, so the rounding can't push a business over one.
            Turnover tested;
            TaxSummary? booksBase = null;
            if (!_running)
                full = tested = soFar;
            else
            {
                var baseFigures = months > 0 ? Figures(baseEnd) : soFarFigures;
                if (baseFigures == null)
                    return new IndiaTaxReturn { Year = year, YearName = name, Rules = rules, NeedsRates = true, Running = _running };
                tested = Split(baseEnd, Takings(baseFigures), cutoff).Turnover.Scaled(factor);
                full = tested.RoundedUp();
                booksBase = months > 0 ? TaxSummaryService.Build(data, TaxForm.Itr3, year, salesTax, baseEnd) : books;
            }

            var cashShare = tested.Total > 0m ? tested.Cash / tested.Total * 100m : 0m;
            var lowCash = cashShare <= p.CashSharePercent;
            var limit = profession ? (lowCash ? p.ProfessionLimitLowCash : p.ProfessionLimit) : (lowCash ? p.BusinessLimitLowCash : p.BusinessLimit);
            // The professions' scheme of section 58(2) is for an individual or a firm, so an HUF in a profession keeps books.
            var hufProfession = profession && BusinessTypes.Is(data.Settings.Company.BusinessType, CompanyInfo.HinduUndividedFamily);
            var canUse = tested.Total <= limit && !hufProfession;
            var presumptive = canUse && (inputs.IndiaPresumptive ?? true);

            decimal Presumed(Turnover t) => profession
                ? Round(t.Total * p.ProfessionPercent / 100m)
                : Round(t.Digital * p.DigitalPercent / 100m) + Round((t.Cash + t.Other) * p.OtherPercent / 100m);

            var sections = new List<IndiaTaxSection>();
            decimal? income;
            TaxForm form;
            IndiaFormReason reason;
            DueText formNote;
            var needsAudit = false;

            if (presumptive)
            {
                income = Presumed(full);
                form = income <= p.Itr4IncomeLimit ? TaxForm.Itr4 : TaxForm.Itr3;
                reason = form == TaxForm.Itr4 ? IndiaFormReason.Presumptive : IndiaFormReason.PresumptiveOverIncomeLimit;
                var lines = form == TaxForm.Itr4 ? itr4 : itr3;
                sections.Add(profession
                    ? ProfessionSection(lines, soFar, full, Presumed)
                    : BusinessSection(lines, soFar, full));
                if (form == TaxForm.Itr4)
                    sections.Add(Particulars(inputs));
                if (!profession && unpaid > 0m && unpaidIsDigital && cutoff is { } paidBy)
                    _notes.Add(new DueText("{0} of these sales isn't paid yet. It counts at {1} only if it comes in by bank, UPI, card or cheque by {2}.",
                        unpaid, Percent(p.DigitalPercent), paidBy));
                formNote = form == TaxForm.Itr3
                    ? new DueText("ITR-3, presumptive scheme: your income is over {0}, so the presumptive figures go on ITR-3 rather than ITR-4.", Limit(p.Itr4IncomeLimit))
                    : profession
                        ? new DueText("ITR-4 (Sugam), presumptive scheme: your receipts are under {0}, so you can declare {1} of them as profit and skip full accounts.",
                            Limit(limit), Percent(p.ProfessionPercent))
                        : lowCash && limit > p.BusinessLimit
                            ? new DueText("ITR-4 (Sugam), presumptive scheme: your turnover is under {0} and {1} of it came in by bank, UPI or card, so you can declare {2} of it as profit ({3} of cash sales) and skip full accounts.",
                                Limit(limit), Percent(Math.Floor(tested.Total > 0m ? (tested.Total - tested.Cash) / tested.Total * 100m : 100m)), Percent(p.DigitalPercent), Percent(p.OtherPercent))
                            : new DueText("ITR-4 (Sugam), presumptive scheme: your turnover is under {0}, so you can declare {1} of it as profit ({2} of cash sales) and skip full accounts.",
                                Limit(limit), Percent(p.DigitalPercent), Percent(p.OtherPercent));
            }
            else
            {
                form = TaxForm.Itr3;
                reason = canUse ? IndiaFormReason.OptedOut : hufProfession ? IndiaFormReason.NotOpenToHuf : IndiaFormReason.OverTurnoverLimit;
                formNote = canUse
                    ? new DueText("ITR-3, from your books: with the presumptive scheme off, the return needs your trading account and profit and loss.")
                    : hufProfession
                        ? new DueText("ITR-3, from your books: the presumptive scheme for professions is open to individuals and firms, not to an HUF.")
                    : profession
                        ? new DueText("ITR-3, from your books: your receipts are over {0}, so the presumptive scheme isn't open to you this year.", Limit(limit))
                        : new DueText("ITR-3, from your books: your turnover is over {0}, so the presumptive scheme isn't open to you this year.", Limit(limit));
                income = BooksSections(sections, books, booksBase, inputs, factor);
                needsAudit = NeedsAudit(profession, tested, cashShare);
                _notes.AddRange(books.Notes.Select(n => new DueText(n)));
            }

            var individual = !BusinessTypes.Is(data.Settings.Company.BusinessType, CompanyInfo.HinduUndividedFamily);
            var tax = income is { } total ? TaxOn(total, rules, inputs.IndiaOldRegime, individual) : null;
            var credited = inputs.IndiaTaxCredited;
            var payments = inputs.AdvanceTaxPayments.OrderBy(x => x.Date).ToList();
            var paid = payments.Sum(x => x.Amount);
            var owed = tax == null ? 0m : tax.Total - credited;
            var advanceDue = tax != null && owed >= rules.AdvanceTax.Threshold;
            if (tax != null)
                sections.Add(TaxSection(tax, credited, paid));
            if (inputs.IndiaOldRegime)
                _notes.Add(new DueText("Deductions under the old regime, such as for insurance premiums and savings, aren't included. Take them off the total income before you file."));
            if (rules.Unconfirmed.Count > 0)
                _notes.Add(new DueText("These figures for {0} aren't confirmed at an official source yet: {1}. Confirm them before you pay.",
                    name, string.Join(", ", rules.Unconfirmed)));

            return new IndiaTaxReturn
            {
                Year = year, YearName = name, Rules = rules, Running = _running, Form = form, Presumptive = presumptive, CanUsePresumptive = canUse,
                Profession = profession, Reason = reason, FormNote = formNote, Sections = sections, Problems = _problems, Notes = _notes,
                Categories = books.Categories, Tax = tax, TaxCredited = credited, AdvancePaid = paid, AdvanceTaxDue = advanceDue,
                Instalments = advanceDue ? Instalments(owed, presumptive, payments) : [],
                ReturnDue = rules.ReturnDue is { } returnDue ? rules.After(needsAudit ? returnDue.WithAudit : returnDue.WithoutAudit) : null,
                NeedsAudit = needsAudit
            };
        }

        private IncomeStatementFigures? Figures(DateTime end)
        {
            var figures = new AccountingReportDataService(data, new ReportFilters { StartDate = _start, EndDate = end }) { SalesTaxRules = salesTax }
                .IncomeStatementFiguresIn(Currency);
            return figures.NeedsRates ? null : figures;
        }

        private static decimal Takings(IncomeStatementFigures figures) => Round(figures.Sales) - Round(figures.Refunds);

        private void NoteWaiting()
        {
            var waiting = new AccountingReportDataService(data, new ReportFilters { StartDate = _start, EndDate = _through }) { SalesTaxRules = salesTax }
                .CountWaitingForRates(Currency);
            if (waiting == 1)
                _problems.Add(new DueText("1 sale, expense or refund is still waiting for its exchange rate, so it isn't counted yet."));
            else if (waiting > 1)
                _problems.Add(new DueText("{0} sales, expenses and refunds are still waiting for their exchange rates, so they aren't counted yet.",
                    waiting.ToString(CultureInfo.InvariantCulture)));
        }

        /// <summary>
        /// Splits the turnover by how the sales dated up to <paramref name="end"/> were paid: what was received by the return's due date goes by its payment method,
        /// and what is still unpaid counts as received by bank while that date is ahead, since it can still come in that way.
        /// </summary>
        private (Turnover Turnover, decimal Unpaid, bool UnpaidIsDigital) Split(DateTime end, decimal turnover, DateTime? cutoff)
        {
            var receivedBy = cutoff ?? today;
            var payments = data.Payments
                .Where(x => !x.IsRefund && !x.IsBadDebt && !x.IsCreditNote && x.AmountUSD > 0m && x.Date.Date <= receivedBy)
                .ToList();
            decimal digital = 0m, cash = 0m, other = 0m, unpaid = 0m;

            void Add(PaymentMethod method, decimal amount)
            {
                switch (method)
                {
                    case PaymentMethod.Cash:
                        cash += amount;
                        break;
                    case PaymentMethod.Other:
                        other += amount;
                        break;
                    default:
                        digital += amount;
                        break;
                }
            }

            foreach (var revenue in data.Revenues.Where(r => r.Date.Date >= _start && r.Date.Date <= end && r.TotalUSD > 0m))
            {
                var received = payments
                    .Where(x => x.RevenueId == revenue.Id || (!string.IsNullOrEmpty(revenue.InvoiceId) && x.InvoiceId == revenue.InvoiceId))
                    .ToList();
                if (received.Count == 0 && revenue.PaymentStatus is RevenuePaymentStatus.Paid or RevenuePaymentStatus.Complete)
                {
                    Add(revenue.PaymentMethod, revenue.TotalUSD);
                    continue;
                }

                var left = revenue.TotalUSD;
                foreach (var payment in received)
                {
                    var amount = Math.Min(payment.AmountUSD, left);
                    Add(payment.PaymentMethod, amount);
                    left -= amount;
                    if (left <= 0m)
                        break;
                }
                unpaid += Math.Max(left, 0m);
            }

            var unpaidIsDigital = cutoff is { } last && today <= last;
            if (unpaidIsDigital)
                digital += unpaid;
            else
                other += unpaid;

            var weight = digital + cash + other;
            if (weight <= 0m)
                return (new Turnover(turnover, 0m, 0m), 0m, unpaidIsDigital);
            var cashPart = Round(turnover * cash / weight);
            var otherPart = Round(turnover * other / weight);
            return (new Turnover(turnover - cashPart - otherPart, cashPart, otherPart), Round(turnover * unpaid / weight), unpaidIsDigital);
        }

        private IndiaTaxLine Line(IndiaTaxFormLines form, string code, decimal? soFar, decimal? fullYear, bool total = false)
        {
            var entry = form.Line(code);
            return new IndiaTaxLine(code, entry?.Number ?? string.Empty, new DueText(entry?.Name ?? code),
                _running ? soFar : null, fullYear) { IsTotal = total };
        }

        private IndiaTaxSection BusinessSection(IndiaTaxFormLines form, Turnover soFar, Turnover full)
        {
            var p = rules.Presumptive;
            decimal At6(Turnover t) => Round(t.Digital * p.DigitalPercent / 100m);
            decimal At8(Turnover t) => Round((t.Cash + t.Other) * p.OtherPercent / 100m);
            var hasCash = soFar.Cash + soFar.Other + full.Cash + full.Other != 0m;

            var lines = new List<IndiaTaxLine> { Line(form, "INbizDigital", soFar.Digital, full.Digital) };
            if (soFar.Cash != 0m || full.Cash != 0m)
                lines.Add(Line(form, "INbizCash", soFar.Cash, full.Cash));
            if (soFar.Other != 0m || full.Other != 0m)
                lines.Add(Line(form, "INbizOther", soFar.Other, full.Other));
            lines.Add(Line(form, "INbizAt6", At6(soFar), At6(full)));
            if (hasCash)
                lines.Add(Line(form, "INbizAt8", At8(soFar), At8(full)));
            lines.Add(Line(form, "INbizIncome", At6(soFar) + At8(soFar), At6(full) + At8(full), total: true)
                with { Detail = new DueText("You can declare more than this, not less.") });

            var title = rules.Act >= 2025 ? IndiaTaxSection.PresumptiveBusinessNewActTitle : IndiaTaxSection.PresumptiveBusinessTitle;
            return new IndiaTaxSection(IndiaTaxSectionKind.Presumptive, title, lines) { HasColumns = true };
        }

        private IndiaTaxSection ProfessionSection(IndiaTaxFormLines form, Turnover soFar, Turnover full, Func<Turnover, decimal> presumed)
        {
            var lines = new List<IndiaTaxLine>();
            if (form.Line("INproDigital") != null)
            {
                lines.Add(Line(form, "INproDigital", soFar.Digital, full.Digital));
                if (soFar.Cash != 0m || full.Cash != 0m)
                    lines.Add(Line(form, "INproCash", soFar.Cash, full.Cash));
                if (soFar.Other != 0m || full.Other != 0m)
                    lines.Add(Line(form, "INproOther", soFar.Other, full.Other));
            }
            else
                lines.Add(Line(form, "INproReceipts", soFar.Total, full.Total));
            lines.Add(Line(form, "INproIncome", presumed(soFar), presumed(full), total: true)
                with { Detail = new DueText("You can declare more than this, not less.") });

            var title = rules.Act >= 2025 ? IndiaTaxSection.PresumptiveProfessionNewActTitle : IndiaTaxSection.PresumptiveProfessionTitle;
            return new IndiaTaxSection(IndiaTaxSectionKind.Presumptive, title, lines) { HasColumns = true };
        }

        /// <summary>ITR-4's financial particulars, from the Balance Sheet today or at the year's end; the books hold cash and bank together, so the owner enters the cash.</summary>
        private IndiaTaxSection Particulars(TaxSummaryYear inputs)
        {
            var closing = _through < DateTime.Today ? _through : DateTime.Today;
            var balance = new AccountingReportDataService(data, new ReportFilters { EndDate = closing }) { SalesTaxRules = salesTax }
                .BalanceSheetFiguresIn(Currency);
            var pending = balance is null || balance.Pending;
            var cashInHand = inputs.IndiaCashInHand ?? 0m;

            IndiaTaxLine At(string code, decimal value)
            {
                var entry = itr4.Line(code);
                decimal? amount = pending ? null : Round(value);
                return new IndiaTaxLine(code, entry?.Number ?? string.Empty, new DueText(entry?.Name ?? code),
                    _running ? amount : null, _running ? null : amount) { IsPending = pending };
            }

            var lines = new List<IndiaTaxLine>
            {
                At("INcreditors", balance?.OtherOwed ?? 0m),
                At("INstock", balance?.Inventory ?? 0m),
                At("INdebtors", balance?.AccountsReceivable ?? 0m),
                At("INbank", (balance?.Cash ?? 0m) - cashInHand),
                At("INcash", cashInHand) with { Input = IndiaTaxInput.CashInHand, IsPending = false, SoFar = _running ? cashInHand : null, FullYear = _running ? null : cashInHand }
            };
            return new IndiaTaxSection(IndiaTaxSectionKind.Particulars, IndiaTaxSection.ParticularsTitle, lines);
        }

        /// <summary>Adds the trading account and profit and loss from the books and returns the full year's net profit, or null while it waits for a figure.</summary>
        private decimal? BooksSections(List<IndiaTaxSection> sections, TaxSummary books, TaxSummary? booksBase, TaxSummaryYear inputs, decimal factor)
        {
            var depreciation = books.Sections.SelectMany(s => s.Lines).FirstOrDefault(l => l.Line.Code == "INdepreciation");
            var booksDepreciation = depreciation?.Sources.Sum(s => s.Amount) ?? 0m;
            var beforeDepreciation = BeforeDepreciation(books);
            var entered = inputs.IndiaDepreciation;

            var first = true;
            foreach (var section in books.Sections)
            {
                var lines = new List<IndiaTaxLine>();
                foreach (var line in section.Lines)
                {
                    var code = line.Line.Code;
                    var entry = itr3.Line(code);
                    var row = new IndiaTaxLine(code, entry?.Number ?? line.Line.Number, new DueText(entry?.Name ?? line.Line.Name),
                        _running ? line.Amount : null, _running ? null : line.Amount)
                    {
                        IsTotal = line.Line.Kind == TaxLineKind.Total,
                        IsPending = line.Amount is null,
                        Sources = line.Sources
                    };
                    if (code == "INdepreciation")
                        row = row with
                        {
                            Input = IndiaTaxInput.Depreciation,
                            Detail = entered is null
                                ? new DueText("Enter the figure from your income tax depreciation schedule, which uses different rates from your books. Your books show {0}.", booksDepreciation)
                                : new DueText("From your income tax depreciation schedule. Your books show {0}.", booksDepreciation)
                        };
                    else if (code == "INnet" && line.Amount is null && entered is null && beforeDepreciation is { } before)
                        row = row with { Detail = new DueText("Worked out once depreciation is entered. With your books' figure it would be {0}.", before - booksDepreciation) };
                    lines.Add(row);
                }
                sections.Add(new IndiaTaxSection(first ? IndiaTaxSectionKind.Trading : IndiaTaxSectionKind.ProfitAndLoss, section.Title, lines) { HasColumns = first });
                first = false;
            }

            if (depreciation is { Amount: null } && entered is null)
                _problems.Add(new DueText("Depreciation: enter the figure from your income tax depreciation schedule."));
            var unassigned = books.Categories.Where(c => c.Line != TaxLines.LeftOut && TaxLines.Find(TaxForm.Itr3, c.Line ?? string.Empty) is not { Pickable: true }).ToList();
            if (unassigned.Count == 1)
                _problems.Add(new DueText("Choose a line for 1 category on the Categories tab before downloading: {0}.", unassigned[0].Name));
            else if (unassigned.Count > 1)
                _problems.Add(new DueText("Choose a line for {0} categories on the Categories tab before downloading: {1}.",
                    unassigned.Count.ToString(CultureInfo.InvariantCulture), string.Join(", ", unassigned.Select(c => c.Name))));

            var dep = entered ?? (depreciation is null ? 0m : depreciation.Amount);
            if (dep is not { } yearDepreciation)
                return null;
            if (!_running)
                return books.Sections.SelectMany(s => s.Lines).FirstOrDefault(l => l.Line.Code == "INnet")?.Amount;
            return BeforeDepreciation(booksBase ?? books) is { } baseProfit ? RoundUpTwoFigures(baseProfit * factor) - yearDepreciation : null;
        }

        /// <summary>The gross profit less every expense but depreciation, or null while any of them waits.</summary>
        private static decimal? BeforeDepreciation(TaxSummary books)
        {
            var lines = books.Sections.SelectMany(s => s.Lines).ToList();
            if (lines.FirstOrDefault(l => l.Line.Code == "INgross")?.Amount is not { } gross)
                return null;
            var expenses = lines.Where(l => l.Line.Kind is TaxLineKind.Expense or TaxLineKind.Meals or TaxLineKind.Vehicle or TaxLineKind.Other or TaxLineKind.Home).ToList();
            return expenses.Any(l => l.Amount is null) ? null : gross - expenses.Sum(l => l.Amount!.Value);
        }

        /// <summary>
        /// A business's accounts need an audit over ₹1 crore of turnover, or ₹10 crore when cash receipts and cash payments are each within 5%;
        /// a profession's over ₹50 lakh of receipts.
        /// </summary>
        private bool NeedsAudit(bool profession, Turnover full, decimal cashShare)
        {
            var audit = rules.Audit;
            if (profession)
                return full.Total > audit.ProfessionLimit;
            var spent = data.Expenses.Where(e => e.Date.Date >= _start && e.Date.Date <= _through).ToList();
            var spentTotal = spent.Sum(e => e.TotalUSD);
            var cashPaid = spentTotal > 0m ? spent.Where(e => e.PaymentMethod == PaymentMethod.Cash).Sum(e => e.TotalUSD) / spentTotal * 100m : 0m;
            var limit = cashShare <= audit.CashSharePercent && cashPaid <= audit.CashSharePercent ? audit.BusinessLimitLowCash : audit.BusinessLimit;
            return full.Total > limit;
        }

        private IndiaTaxSection TaxSection(IndiaTaxComputation tax, decimal credited, decimal paid)
        {
            IndiaTaxLine At(string code, DueText label, decimal amount, bool total = false) =>
                new(code, string.Empty, label, null, amount) { IsTotal = total };

            var lines = new List<IndiaTaxLine>
            {
                At("INtotalIncome", new DueText("Total income"), tax.Income),
                At("INtax", new DueText("Tax"), tax.Tax)
            };
            if (tax.Surcharge != 0m)
                lines.Add(At("INsurcharge", new DueText("Surcharge"), tax.Surcharge));
            lines.Add(At("INcess", new DueText("Health and education cess ({0})", Percent(tax.CessPercent)), tax.Cess));
            lines.Add(At("INtaxForYear", new DueText("Tax for the year"), tax.Total, total: true));
            if (credited != 0m)
                lines.Add(At("INcredited", new DueText("Tax others took from your sales"), credited));
            lines.Add(At("INadvancePaid", new DueText("Advance tax paid"), paid));
            lines.Add(At("INstillToPay", new DueText("Still to pay"), Math.Max(0m, tax.Total - credited - paid), total: true));
            return new IndiaTaxSection(IndiaTaxSectionKind.Tax, IndiaTaxSection.TaxTitle, lines);
        }

        /// <summary>The advance tax dates: one by 15 March for the presumptive schemes, else four, each with the share of the year's tax due by then.</summary>
        private List<IndiaAdvanceInstalment> Instalments(decimal owed, bool presumptive, List<AdvanceTaxPayment> payments)
        {
            List<IndiaInstalment> schedule = presumptive
                ? [new IndiaInstalment { Due = rules.AdvanceTax.PresumptiveDue, Percent = 100m }]
                : rules.AdvanceTax.Instalments;
            var result = new List<IndiaAdvanceInstalment>();
            for (var i = 0; i < schedule.Count; i++)
            {
                var due = rules.Within(schedule[i].Due);
                var last = i == schedule.Count - 1;
                var payBy = Math.Round(owed * schedule[i].Percent / 100m, 0, MidpointRounding.AwayFromZero);
                var paidByThen = payments.Where(x => last || x.Date.Date <= due).Sum(x => x.Amount);

                // A later payment still clears an instalment that was short on its date; only the interest for the delay remains.
                DateTime? paidOn = null;
                var running = 0m;
                foreach (var payment in payments)
                {
                    running += payment.Amount;
                    if (running >= payBy)
                    {
                        paidOn = payment.Date.Date;
                        break;
                    }
                }
                result.Add(new IndiaAdvanceInstalment(due, schedule[i].Percent, payBy, paidByThen, Math.Max(0m, payBy - payments.Sum(x => x.Amount)), paidOn));
            }
            return result;
        }
    }
}
