using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Assets;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Mileage;
using ArgoBooks.Core.Models.Reports;
using ArgoBooks.Core.Models.TaxReturn;
using ArgoBooks.Core.Services.Mileage;
using ArgoBooks.Core.Services.Payroll;
using ArgoBooks.Core.Services.SalesTax;

namespace ArgoBooks.Core.Services.TaxReturn;

/// <summary>Puts a tax year's Income Statement figures on the lines of the company's tax form.</summary>
public static class TaxSummaryService
{
    private const decimal MealsShare = 0.5m;
    private const decimal SimplifiedRate = 5m;
    private const decimal SimplifiedMaxSquareFeet = 300m;
    private const int WearAndTearYears = 8;

    /// <summary>The turnover from which a UK sole trader fills in the full self-employment pages rather than the short ones.</summary>
    public const decimal UkShortPagesLimit = 90_000m;

    /// <summary>The form for the company's country and business type, or null where the summary has no form or the business files another return.</summary>
    public static TaxForm? FormFor(CompanyData data) =>
        FormFor(data.Settings.Company.Country, data.Settings.Company.BusinessType);

    /// <summary>A type that isn't set, or isn't one of the country's, gets the form, so an empty field never hides the summary. A UK business gets the short pages, which a year's turnover may change to the full ones.</summary>
    public static TaxForm? FormFor(string? country, string? businessType)
    {
        if (OtherReturnFor(country, businessType) != null)
            return null;
        return CountryForm(country);
    }

    private static TaxForm? CountryForm(string? country) =>
        CraFormat.IsCanada(country) ? TaxForm.T2125
        : CraFormat.IsUnitedStates(country) ? TaxForm.ScheduleC
        : Countries.Find(country)?.Code switch
        {
            "GB" => TaxForm.SA103S,
            "AU" => TaxForm.BpiSchedule,
            "NZ" => TaxForm.IR3B,
            "IE" => TaxForm.Form11,
            "IN" => TaxForm.Itr4,
            _ => null
        };

    public static OtherTaxReturn? OtherReturnFor(CompanyData data) =>
        OtherReturnFor(data.Settings.Company.Country, data.Settings.Company.BusinessType);

    /// <summary>The return the business files instead of the form the summary covers, or null when that form is its own.</summary>
    public static OtherTaxReturn? OtherReturnFor(string? country, string? businessType)
    {
        bool Is(string type) => BusinessTypes.Is(businessType, type);
        // A company saved as a corporation before its country listed limited companies apart is a limited company.
        bool IsCompany() => Is(CompanyInfo.LimitedCompany) || Is(CompanyInfo.Corporation);

        if (CraFormat.IsCanada(country))
        {
            return Is(CompanyInfo.Corporation) ? OtherTaxReturn.CanadianCorporation
                : Is(CompanyInfo.CoOperative) ? OtherTaxReturn.CanadianCoOperative
                : Is(CompanyInfo.NonProfit) ? OtherTaxReturn.CanadianNonProfit
                : null;
        }

        if (CraFormat.IsUnitedStates(country))
        {
            return Is(CompanyInfo.Partnership) ? OtherTaxReturn.UsPartnership
                : Is(CompanyInfo.SCorporation) ? OtherTaxReturn.UsSCorporation
                : Is(CompanyInfo.CCorporation) ? OtherTaxReturn.UsCCorporation
                : Is(CompanyInfo.NonProfit) ? OtherTaxReturn.UsNonProfit
                : null;
        }

        return Countries.Find(country)?.Code switch
        {
            "GB" => Is(CompanyInfo.Partnership) || Is(CompanyInfo.Llp) ? OtherTaxReturn.UkPartnership
                : IsCompany() ? OtherTaxReturn.UkLimitedCompany
                : Is(CompanyInfo.Charity) || Is(CompanyInfo.NonProfit) ? OtherTaxReturn.UkCharity
                : null,
            "AU" => Is(CompanyInfo.Partnership) ? OtherTaxReturn.AuPartnership
                : IsCompany() ? OtherTaxReturn.AuCompany
                : Is(CompanyInfo.Trust) ? OtherTaxReturn.AuTrust
                : Is(CompanyInfo.NonProfit) || Is(CompanyInfo.Charity) ? OtherTaxReturn.AuNonProfit
                : null,
            "NZ" => Is(CompanyInfo.Partnership) || Is(CompanyInfo.LookThroughCompany) ? OtherTaxReturn.NzPartnership
                : IsCompany() ? OtherTaxReturn.NzCompany
                : Is(CompanyInfo.Trust) ? OtherTaxReturn.NzTrust
                : Is(CompanyInfo.NonProfit) || Is(CompanyInfo.Charity) ? OtherTaxReturn.NzNonProfit
                : null,
            "IE" => Is(CompanyInfo.Partnership) ? OtherTaxReturn.IePartnership
                : IsCompany() ? OtherTaxReturn.IeCompany
                : Is(CompanyInfo.Charity) || Is(CompanyInfo.NonProfit) ? OtherTaxReturn.IeCharity
                : null,
            "IN" => Is(CompanyInfo.Partnership) || Is(CompanyInfo.Llp) ? OtherTaxReturn.IndiaFirm
                : IsCompany() ? OtherTaxReturn.IndiaCompany
                : Is(CompanyInfo.NonProfit) || Is(CompanyInfo.Trust) || Is(CompanyInfo.Charity) ? OtherTaxReturn.IndiaNonProfit
                : null,
            _ => null
        };
    }

    /// <summary>Whether the country has a tax return summary, whether or not this business type files the form it covers.</summary>
    public static bool HasSummary(CompanyData data) => CountryForm(data.Settings.Company.Country) != null;

    /// <summary>The day the summary's year starts: the country's tax year where returns follow it, else the company's financial year.</summary>
    private static YearStart TaxYearStart(CompanyData data) =>
        CountryForm(data.Settings.Company.Country) is { } form && TaxFormProfile.For(form).TaxYear is { } start
            ? start
            : FinancialYear.For(data);

    /// <summary>The tax years up to this one with sales or expenses, newest first, each named by the year it ends in.</summary>
    public static List<int> Years(CompanyData data)
    {
        var start = TaxYearStart(data);
        var current = CurrentYear(data);
        return data.Revenues.Select(r => r.Date).Concat(data.Expenses.Select(e => e.Date))
            .Where(d => d.Year >= 1900)
            .Select(start.EndYearOf)
            .Where(y => y <= current)
            .Distinct()
            .OrderDescending()
            .ToList();
    }

    /// <summary>The tax year today falls in.</summary>
    public static int CurrentYear(CompanyData data) => TaxYearStart(data).EndYearOf(DateTime.Today);

    /// <summary>The first and last day of a tax year: the country's tax year ending in it where returns follow one, else the calendar year or the company's financial year ending in it.</summary>
    public static (DateTime Start, DateTime End) Period(CompanyData data, int year) => TaxYearStart(data).Ending(year);

    /// <summary>The business-use shares stored for the year, else a copy of the latest earlier year's, else a vehicle used only for business and no home. A new year's vehicle share comes from the latest earlier mileage log unless a stored year is newer than that log.</summary>
    public static TaxSummaryYear InputsFor(CompanyData data, int year)
    {
        if (data.TaxSummaryYears.FirstOrDefault(y => y.Year == year) is { } stored)
            return stored;

        var earlier = data.TaxSummaryYears.Where(y => y.Year < year).MaxBy(y => y.Year);
        var from = earlier?.Year ?? int.MinValue;
        var logged = data.Trips.Select(t => t.Date.Year)
            .Where(y => y >= from && y < year)
            .Distinct()
            .OrderDescending()
            .Select(y => MileageLog.For(data, y).LogPercent)
            .FirstOrDefault(p => p != null);

        return new TaxSummaryYear
        {
            Year = year,
            VehiclePercent = logged ?? earlier?.VehiclePercent ?? 100m,
            HomePercent = earlier?.HomePercent ?? 0m,
            HomeSquareFeet = earlier?.HomeSquareFeet ?? 0m,
            BusinessSquareFeet = earlier?.BusinessSquareFeet ?? 0m,
            UseStandardMileageRate = earlier?.UseStandardMileageRate ?? false,
            // Leaving India's presumptive scheme bars it for the next five years, and a business owner's regime choice carries on, so both follow the year before.
            IndiaPresumptive = earlier?.IndiaPresumptive,
            IndiaOldRegime = earlier?.IndiaOldRegime ?? false
        };
    }

    /// <summary>The line the user chose for the category on this form, else the guess from its name.</summary>
    public static string? LineFor(CompanyData data, TaxForm form, string categoryId, string categoryName) =>
        StoredLine(data, form, categoryId) ?? GuessedLine(data, form, categoryId, categoryName);

    // Card tips paid out are wages paid to employees, whatever the category is renamed to.
    private static string? GuessedLine(CompanyData data, TaxForm form, string categoryId, string categoryName) =>
        !string.IsNullOrEmpty(data.Settings.TipsCategoryId) && categoryId == data.Settings.TipsCategoryId
            ? TaxFormProfile.For(form).WagesLine
            : TaxLineGuess.For(form, categoryName);

    private static string? StoredLine(CompanyData data, TaxForm form, string categoryId)
    {
        var stored = TaxFormProfile.For(form).ChoiceForm;
        return data.TaxCategoryLines.FirstOrDefault(l => l.Form == stored && l.CategoryId == categoryId && !string.IsNullOrEmpty(l.Line))?.Line;
    }

    /// <summary>The year's summary on the company's form, or null when it has none. A UK business whose turnover reaches £90,000 gets the full pages.</summary>
    public static TaxSummary? Build(CompanyData data, int year, SalesTaxRulesService? rules = null)
    {
        if (FormFor(data) is not { } form)
            return null;
        // ITR-4 has no expense lines, so the books' figures go on ITR-3's.
        if (form == TaxForm.Itr4)
            return Build(data, TaxForm.Itr3, year, rules);

        var summary = Build(data, form, year, rules);
        return form == TaxForm.SA103S && summary is { NeedsRates: false, Turnover: >= UkShortPagesLimit }
            ? Build(data, TaxForm.SA103F, year, rules)
            : summary;
    }

    /// <param name="through">The last day to count, for a year still running; null counts the whole year.</param>
    public static TaxSummary Build(CompanyData data, TaxForm form, int year, SalesTaxRulesService? rules = null, DateTime? through = null)
    {
        var profile = TaxFormProfile.For(form);
        var currency = profile.Currency;
        var inputs = InputsFor(data, year);
        var (start, end) = Period(data, year);
        if (through is { } last && last.Date < end)
            end = last.Date;
        var service = new AccountingReportDataService(data, new ReportFilters { StartDate = start, EndDate = end })
        {
            SalesTaxRules = rules
        };
        var figures = service.IncomeStatementFiguresIn(currency);
        var mileage = MileageLog.For(data, profile.MileageYear(year));
        if (figures.NeedsRates)
            return new TaxSummary(form, year, currency, true, [], [], [], [], inputs, false, false, 0m) { Mileage = mileage };

        var waiting = figures.ConversionsPending ? service.CountWaitingForRates(currency) : 0;
        var balance = profile.BalanceSheet
            ? new AccountingReportDataService(data, new ReportFilters { EndDate = ClosingDate(end) }) { SalesTaxRules = rules }.BalanceSheetFiguresIn(currency)
            : null;
        return new Builder(data, profile, year, inputs, figures, waiting, mileage, balance, end).Build();
    }

    /// <summary>The day closing figures are valued at: the year's end, or today while the year is still running.</summary>
    private static DateTime ClosingDate(DateTime end) => end < DateTime.Today ? end : DateTime.Today;

    /// <summary>Every date whose exchange rate the year's summary converts at, up to today, for the window to fetch.</summary>
    public static IReadOnlyList<DateTime> RateDates(CompanyData data, int year)
    {
        var (start, end) = Period(data, year);
        bool InYear(DateTime date) => date.Date >= start && date.Date <= end;
        var dates = DisplayCurrency.RangeDates(data, start, end).ToList();
        dates.Add(start.AddDays(-1));
        foreach (var asset in data.Assets.Where(a => AssetDepreciation.Between(a, start, end) != 0 || a.DisposedDate is { } gone && InYear(gone)))
        {
            dates.Add(asset.PurchaseDate);
            if (asset.DisposedDate is { } gone)
                dates.Add(gone);
        }
        dates.AddRange(PayrollBooks.RecordedRuns(data).Where(r => InYear(r.PayDate)).Select(r => r.PayDate));
        dates.AddRange(data.Payments.Where(p => p.IsBadDebt && InYear(p.Date)).Select(p => p.Date));
        // The Balance Sheet and the wear and tear on earlier years' assets convert at dates before the year.
        if (FormFor(data) is { } form && TaxFormProfile.For(form).BalanceSheet)
            dates.AddRange(DisplayCurrency.ReportDates(data, end).Where(d => d.Date <= end));

        var today = DateTime.Today;
        return dates.Select(d => d.Date).Where(d => d <= today).Distinct().Order().ToList();
    }

    private static decimal Round(decimal amount) => Math.Round(amount, 2, MidpointRounding.AwayFromZero);

    private static string Number(decimal value) => value.ToString("0.##", CultureInfo.InvariantCulture);

    /// <summary>A line's amount while it is being worked out, with what went into it.</summary>
    private sealed class LineWork
    {
        public decimal Amount;
        public bool Pending;
        public string? Detail;
        public readonly List<TaxSummarySource> Sources = [];

        public void Add(string name, decimal amount)
        {
            Amount += amount;
            Sources.Add(new TaxSummarySource(name, amount));
        }
    }

    private sealed class Builder(
        CompanyData data, TaxFormProfile profile, int year, TaxSummaryYear inputs, IncomeStatementFigures figures, int waiting, MileageSummary mileage,
        BalanceSheetFigures? balance, DateTime end)
    {
        private readonly TaxForm form = profile.Form;
        private readonly string currency = profile.Currency;
        private readonly Dictionary<string, LineWork> _lines = [];
        private readonly HashSet<string> _hidden = [];
        private readonly List<string> _notes = [];
        private readonly List<string> _problems = [];
        private readonly List<TaxCategoryRow> _leftOut = [];
        private List<TaxCategoryRow> _rows = [];
        private decimal _costOfGoodsCategories;
        private bool _anyCostOfGoodsCategory;
        private bool _showsVehicle;
        private bool _showsHome;
        private readonly HashSet<string> _paidBackNames = [];

        private string YearName => profile.YearName(year);

        private DateTime YearStart => Period(data, year).Start;

        private DateTime YearEnd => end;

        private DateTime ClosingDate => TaxSummaryService.ClosingDate(YearEnd);

        private decimal VehiclePercent => mileage.LogPercent ?? inputs.VehiclePercent;

        private decimal VehicleShare => VehiclePercent / 100m;

        private bool UsesStandardRate => profile.MileageRate != MileageRateSource.None && inputs.UseStandardMileageRate;

        /// <summary>What a vehicle line at the business share says: the distances from the mileage log when it gives the share, else the typed share.</summary>
        private string ShareDetail => mileage is { LogPercent: { } percent, TotalDistance: { } total }
            ? $"{MileageLog.FormatNumber(mileage.BusinessDistance)} of {MileageLog.FormatDistance(total, mileage.Unit)} for business ({Percent(percent)})"
            : $"{Percent(inputs.VehiclePercent)} business use";

        private string Money(decimal amount) => CurrencyInfo.FormatAmount(amount, currency);

        private string Methods() => figures.SalesTaxKeptMethods is { Count: > 0 } names ? string.Join(" and ", names) : "simplified scheme";

        private static string Percent(decimal percent) => Number(percent) + "%";

        private LineWork At(string code) => _lines.TryGetValue(code, out var work) ? work : _lines[code] = new LineWork();

        private LineWork Set(string code, decimal amount, bool pending)
        {
            var work = At(code);
            work.Amount = amount;
            work.Pending = pending;
            return work;
        }

        public TaxSummary Build()
        {
            if (waiting == 1)
                _problems.Add("1 sale, expense or refund is still waiting for its exchange rate, so it isn't counted yet.");
            else if (waiting > 1)
                _problems.Add($"{waiting} sales, expenses and refunds are still waiting for their exchange rates, so they aren't counted yet.");

            AddYearNotes();
            PlaceCategories();
            AddMileage();
            AddFixedSources();
            var (costShown, cost, costPending) = AddCostOfGoods();
            AddAssets();
            NoteLeftOutCategories();
            var net = profile switch
            {
                { SelfEmployment: { } pages } => UkTotals(pages),
                { Form: TaxForm.T2125 } => T2125Totals(costShown, cost, costPending),
                { Form: TaxForm.BpiSchedule } => BpiTotals(costShown, cost, costPending),
                { Form: TaxForm.IR3B } => Ir3bTotals(costShown, cost, costPending),
                { Form: TaxForm.Form11 } => Form11Totals(costShown, cost, costPending),
                { Form: TaxForm.Itr3 or TaxForm.Itr4 } => IndiaTotals(costShown, cost, costPending),
                _ => ScheduleCTotals(costShown, cost, costPending)
            };

            return new TaxSummary(form, year, currency, false, Sections(costShown), _rows, _notes, _problems, inputs,
                _showsVehicle, _showsHome || profile.Home == HomeClaim.SquareFeet, net) { Mileage = mileage, Turnover = Turnover };
        }

        private decimal Turnover => Round(figures.Sales) - Round(figures.Refunds) + Round(figures.SalesTaxKept);

        /// <summary>Notes about the form as a whole: the accounting basis it asks about, and a tax year that isn't the company's financial year.</summary>
        private void AddYearNotes()
        {
            if (profile.BasisNote is { } basis)
                _notes.Add(basis);
            var first = YearStart.ToString("d MMMM yyyy", CultureInfo.InvariantCulture);
            var last = YearEnd.ToString("d MMMM yyyy", CultureInfo.InvariantCulture);
            if (profile is { TaxYear: { } taxYear, OtherYearNote: { } other } && FinancialYear.For(data) != taxYear)
                _notes.Add(string.Format(CultureInfo.InvariantCulture, other, first, last));
            if (profile.PeriodNote is { } period)
                _notes.Add(string.Format(CultureInfo.InvariantCulture, period, first, last));
        }

        private void PlaceCategories()
        {
            _rows = figures.ExpenseByCategoryId
                .Select(c => (Id: c.Key, Amount: Round(c.Value)))
                .Where(c => c.Amount != 0)
                .Select(c =>
                {
                    var name = c.Id == "" ? "Uncategorized" : data.GetCategory(c.Id)?.Name ?? c.Id;
                    var stored = StoredLine(data, form, c.Id);
                    var line = stored ?? GuessedLine(data, form, c.Id, name);
                    return new TaxCategoryRow(c.Id, name, c.Amount, line, stored == null && line != null);
                })
                .OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();

            var unassigned = new List<string>();
            var mileagePaidBack = new List<(string Code, TaxCategoryRow Row)>();
            foreach (var row in _rows)
            {
                if (row.Line == TaxLines.LeftOut)
                {
                    _leftOut.Add(row);
                    continue;
                }
                if (row.Line is not { } code || TaxLines.Find(form, code) is not { Pickable: true } line)
                {
                    unassigned.Add(row.Name);
                    continue;
                }
                var isMileagePaidBack = !string.IsNullOrEmpty(data.Settings.MileageCategoryId) && row.CategoryId == data.Settings.MileageCategoryId;
                if (isMileagePaidBack)
                    _paidBackNames.Add(row.Name);
                // Paid-back mileage is joined at its full amount once the business share is applied.
                if (isMileagePaidBack && line.Kind == TaxLineKind.Vehicle)
                {
                    mileagePaidBack.Add((code, row));
                    _showsVehicle = true;
                    continue;
                }
                // The rate per mile or kilometre stands in for the vehicle's running costs and lease.
                if (!isMileagePaidBack && UsesStandardRate && profile.ReplacedByMileageRate.Contains(code))
                {
                    _showsVehicle = true;
                    continue;
                }

                At(code).Add(row.Name, row.Amount);
                switch (line.Kind)
                {
                    case TaxLineKind.Purchases or TaxLineKind.CostOfGoods:
                        _costOfGoodsCategories += row.Amount;
                        _anyCostOfGoodsCategory = true;
                        break;
                    case TaxLineKind.Vehicle:
                        _showsVehicle = true;
                        break;
                    case TaxLineKind.Home:
                        _showsHome = true;
                        break;
                }
            }

            foreach (var line in TaxLines.For(form))
            {
                if (!_lines.TryGetValue(line.Code, out var work))
                    continue;
                if (line.Kind == TaxLineKind.Meals)
                {
                    work.Detail = $"50% of {Money(work.Amount)}";
                    work.Amount = Round(work.Amount * MealsShare);
                    if (profile.MealsNote is { } meals)
                        _notes.Add(meals);
                }
                else if (line.Kind == TaxLineKind.Vehicle && profile.VehicleAddBack is { } vehicleAddBack)
                    AddPrivateShare(work, vehicleAddBack, VehicleShare, $"The private share, from {ShareDetail}");
                else if (line.Kind == TaxLineKind.Vehicle)
                {
                    work.Detail = ShareDetail;
                    work.Amount = Round(work.Amount * VehicleShare);
                }
                else if (line.Kind == TaxLineKind.Home && profile is { Home: HomeClaim.AddedBack, HomeAddBack: { } homeAddBack })
                    AddPrivateShare(work, homeAddBack, inputs.HomePercent / 100m, $"The private share, from {Percent(inputs.HomePercent)} business use of your home");
                else if (line.Kind == TaxLineKind.Home && profile.Home == HomeClaim.Share)
                {
                    work.Amount = Round(work.Amount * inputs.HomePercent / 100m);
                    work.Detail = $"{Percent(inputs.HomePercent)} business use";
                    if (profile.HomeFlatRateNote is { } flatRate)
                        _notes.Add(flatRate);
                }
            }

            foreach (var (code, addBack, detail) in profile.AddedBack)
            {
                if (_lines.GetValueOrDefault(code) is not { } work)
                    continue;
                var target = At(addBack);
                foreach (var source in work.Sources)
                    target.Add(source.Name, source.Amount);
                target.Pending |= work.Pending;
                target.Detail = detail;
            }

            foreach (var (code, row) in mileagePaidBack)
                At(code).Add(row.Name, row.Amount);

            FoldInsideLines();

            if (unassigned.Count == 1)
                _problems.Add($"Choose a line for 1 category on the Categories tab before downloading: {unassigned[0]}.");
            else if (unassigned.Count > 1)
                _problems.Add($"Choose a line for {unassigned.Count} categories on the Categories tab before downloading: {string.Join(", ", unassigned)}.");
        }

        /// <summary>Keeps the costs in full and puts each category's private share on the add-back line, as accounts-based forms ask.</summary>
        private void AddPrivateShare(LineWork work, string addBack, decimal businessShare, string detail)
        {
            var target = At(addBack);
            foreach (var source in work.Sources)
            {
                var privateShare = source.Amount - Round(source.Amount * businessShare);
                if (privateShare != 0m)
                    target.Add(source.Name, privateShare);
            }
            target.Pending |= work.Pending;
            if (target.Sources.Count > 0)
                target.Detail = detail;
        }

        /// <summary>Adds each line that sits inside a parent line into the parent, so the summary shows only the parent.</summary>
        private void FoldInsideLines()
        {
            var parking = false;
            var limited = false;
            foreach (var line in TaxLines.For(form).Where(l => l.Parent != null))
            {
                if (!_lines.Remove(line.Code, out var child))
                    continue;

                if (profile.VehicleLimits is { } limits && limits.Lines.Contains(line.Code))
                    limited |= child.Amount != 0m || child.Sources.Count > 0;
                if (profile.Parking?.Line == line.Code)
                    parking = child.Sources.Any(s => !_paidBackNames.Contains(s.Name));
                var shared = profile.SharedInsideLines.Contains(line.Code);
                if (shared)
                    child.Detail = $"{line.Name} at {Percent(line.Kind == TaxLineKind.Home ? inputs.HomePercent : VehiclePercent)} business use";

                var parent = At(line.Parent!);
                parent.Amount += child.Amount;
                parent.Pending |= child.Pending;
                parent.Sources.AddRange(child.Sources);
                if (shared)
                    parent.Detail = child.Detail;
                else
                    parent.Detail ??= child.Detail;
            }

            if (parking && profile is { Parking: { } park, VehicleLine: { } code } && _lines.GetValueOrDefault(code) is { Detail: not null } vehicle)
                vehicle.Detail += park.Detail;

            if (limited && profile.VehicleLimits is { } note)
                _notes.Add(note.Note);
        }

        private void AddMileage()
        {
            if (mileage.TripCount > 0)
                _showsVehicle = true;
            if (mileage.MissingReadings)
                _notes.Add($"Add the odometer readings for {mileage.Year} on the Mileage page to work out business use from your trips.");
            if (mileage.TripsExceedReadings)
            {
                var units = mileage.Unit == DistanceUnit.Miles ? "miles" : "km";
                _problems.Add($"Your mileage log for {mileage.Year} has more business {units} than the odometer readings show. Check the readings on the Mileage page.");
            }
            if (mileage.BusinessCarCount >= 2)
                _notes.Add("Business use combines all your business cars.");
            if (UsesStandardRate && profile.MileageRate == MileageRateSource.Irs)
                AddStandardRate();
            else if (UsesStandardRate)
                AddPublishedRate();
        }

        /// <summary>Makes line 9 each trip's miles at the IRS rate for its date, rounded to the cent, plus parking and tolls.</summary>
        private void AddStandardRate()
        {
            var groups = MileageLog.BusinessTripsIn(data, year)
                .OrderBy(t => t.Date)
                .GroupBy(t => MileageRates.RateOn(t.Date))
                .ToList();
            var rated = groups.Where(g => g.Key != null).Select(g => (Rate: g.Key!.Value, Trips: g.ToList())).ToList();

            var work = At(profile.VehicleLine!);
            if (rated.Count > 0)
            {
                var total = rated.Sum(g => g.Trips.Sum(t => Round(t.Distance * g.Rate)));
                var parking = work.Sources.Any(s => !_paidBackNames.Contains(s.Name));
                work.Amount += total;
                work.Sources.Insert(0, new TaxSummarySource(profile.MileageRateLabel, total));
                work.Detail = string.Join(" and ", rated.Select(g => RateText(g.Rate, g.Trips.Sum(t => t.Distance), mileage.Unit)));
                if (parking)
                    work.Detail += profile.MileageRateExtras;
            }

            NoteMileageRate(mileage.TripCount == 0, groups.Any(g => g.Key == null));
        }

        /// <summary>Makes the vehicle line each business trip of the tax year at the tax authority's published rate, whose first tier counts each car's distance on its own.</summary>
        private void AddPublishedRate()
        {
            var rates = MileageRates.CountryRates(profile.Country);
            var logged = MileageLog.UnitFor(data);
            var unit = rates?.DistanceUnit ?? logged;
            var cars = data.Cars.Where(c => c.Kind == CarKind.Business).ToDictionary(c => c.Id);
            var trips = data.Trips
                .Where(t => cars.ContainsKey(t.CarId) && t.Date.Date >= YearStart && t.Date.Date <= YearEnd)
                .OrderBy(t => t.Date).ThenBy(t => t.CreatedAt)
                .ToList();
            if (trips.Count > 0)
                _showsVehicle = true;

            var driven = new Dictionary<string, decimal>();
            var atRate = new List<(decimal Rate, decimal Distance)>();
            var total = 0m;
            var missing = false;
            // New Zealand's first tier counts all of a vehicle's travel, so its business part is the limit at the business share.
            var tierShare = rates?.TierCountsAllTravel == true ? VehicleShare : 1m;

            void Count(decimal rate, decimal distance)
            {
                if (distance == 0m)
                    return;
                var at = atRate.FindIndex(r => r.Rate == rate);
                if (at < 0)
                    atRate.Add((rate, distance));
                else
                    atRate[at] = (rate, atRate[at].Distance + distance);
            }

            foreach (var trip in trips)
            {
                if (rates?.RateOn(trip.Date, cars[trip.CarId].Fuel) is not { } rate)
                {
                    missing = true;
                    continue;
                }

                var distance = MileageLog.Convert(trip.Distance, logged, unit);
                var before = driven.GetValueOrDefault(trip.CarId);
                driven[trip.CarId] = before + distance;
                if (rate.Rate is { } flat)
                {
                    total += Round(distance * flat);
                    Count(flat, distance);
                }
                else
                {
                    var first = Math.Clamp((rate.TierLimit ?? 0m) * tierShare - before, 0m, distance);
                    total += Round(first * (rate.FirstTier ?? 0m) + (distance - first) * (rate.AfterTier ?? 0m));
                    Count(rate.FirstTier ?? 0m, first);
                    Count(rate.AfterTier ?? 0m, distance - first);
                }
            }

            var work = At(profile.VehicleLine!);
            var claimed = atRate.Where(r => r.Rate != 0m).ToList();
            if (claimed.Count > 0)
            {
                var extras = work.Sources.Any(s => !_paidBackNames.Contains(s.Name));
                work.Amount += total;
                work.Sources.Insert(0, new TaxSummarySource(profile.MileageRateLabel, total));
                work.Detail = string.Join(" and ", claimed.Select(r => RateText(r.Rate, r.Distance, unit)));
                if (extras)
                    work.Detail += profile.MileageRateExtras;
            }

            var beyond = atRate.Where(r => r.Rate == 0m).Sum(r => r.Distance);
            if (beyond > 0m)
                _notes.Add($"{MileageLog.FormatDistance(MileageLog.RoundDistance(beyond), unit)} of business driving went past the limit for the year, so it isn't claimed.");
            if (tierShare != 1m && trips.Count > 0 && trips.Select(t => rates!.RateOn(t.Date, cars[t.CarId].Fuel)?.TierLimit).FirstOrDefault(l => l != null) is { } limit)
                _notes.Add($"The first rate covers the business part of the first {MileageLog.FormatDistance(limit, unit)} each vehicle travels in the year, "
                           + $"which at {Percent(VehiclePercent)} business use is {MileageLog.FormatDistance(MileageLog.RoundDistance(limit * tierShare), unit)}.");

            NoteMileageRate(trips.Count == 0, missing);
        }

        private string RateText(decimal rate, decimal distance, DistanceUnit unit) =>
            $"{MileageLog.FormatDistance(MileageLog.RoundDistance(distance), unit)} at {RateAmount(rate)}";

        /// <summary>A rate in hundredths, such as "45p", or as dollars from one dollar up, such as "$1.20".</summary>
        private string RateAmount(decimal rate) => rate >= 1m && profile.MileageRateUnit == "c"
            ? "$" + rate.ToString("0.00", CultureInfo.InvariantCulture)
            : (rate * 100m).ToString("0.#", CultureInfo.InvariantCulture) + profile.MileageRateUnit;

        private void NoteMileageRate(bool noTrips, bool missingRate)
        {
            _notes.AddRange(profile.MileageRateNotes);
            if (noTrips)
                _problems.Add($"Log your business trips for {YearName} on the Mileage page to use the {profile.MileageRateName}.");
            else if (missingRate)
                _problems.Add(string.Format(CultureInfo.InvariantCulture, profile.MileageRateMissing, YearName));
        }

        private void AddFixedSources()
        {
            AddFixed(profile.WagesLine, "Pay runs", figures.Wages, figures.PayrollPending);
            AddFixed(profile.EmployerContributionsLine, "Employer contributions", figures.EmployerContributions, figures.PayrollPending);
            AddFixed(profile.BadDebtsLine, "Written-off invoices", figures.BadDebts, figures.BadDebtsPending);
        }

        private void AddFixed(string code, string name, decimal amount, bool pending)
        {
            // The lines inside others are already folded into their parents by now, as with the short UK pages' irrecoverable debts.
            code = TaxLines.Find(form, code)?.Parent ?? code;
            var rounded = Round(amount);
            if (rounded != 0)
                At(code).Add(name, rounded);
            if (pending)
                At(code).Pending = true;
        }

        /// <summary>Fills the cost of goods lines, and says whether the section shows, what it adds up to and whether that is still waiting.</summary>
        private (bool Shown, decimal Total, bool Pending) AddCostOfGoods()
        {
            var books = Round(figures.CostOfGoods);
            if (profile.Stock is not { } stockLines)
            {
                if (profile.CostOfGoodsLine is { } line)
                {
                    if (books != 0)
                        At(line).Add("Cost of stock sold, from inventory records", books);
                    if (figures.CostPending)
                        At(line).Pending = true;
                }
                return (false, 0m, false);
            }

            if (books == 0 && !figures.CostPending && !_anyCostOfGoodsCategory)
                return (false, 0m, false);

            var (opening, purchases, closing, total) = stockLines;
            var cost = books + _costOfGoodsCategories;
            if (total != null)
                Set(total, cost, figures.CostPending);

            var openValue = InventoryAt(YearStart.AddDays(-1));
            var closeValue = InventoryAt(ClosingDate);
            decimal? bought = openValue is { } o && closeValue is { } c && !figures.CostPending ? books - o + c : null;

            if (bought < 0)
            {
                if (closing != null)
                    _hidden.Add(closing);
                _notes.Add(total != null
                    ? "Opening inventory, purchases and closing inventory couldn't be worked out separately for this year, so only the total cost of goods sold is shown. "
                      + "Check them against your stock records before you file."
                    : "The gross profit on line 132 takes off the cost of goods sold in your books, but the stock you bought this year couldn't be worked out from your inventory records. "
                      + "Add it to line 131 from your stock records before you file.");
                return (true, cost, figures.CostPending);
            }

            if (opening != null)
                AddOrWait(opening, openValue);
            // Named beside the line's categories, so its breakdown adds up to the line.
            if (bought is { } stock)
            {
                if (stock != 0)
                    At(purchases).Add("Stock bought, from inventory records", stock);
            }
            else
                At(purchases).Pending = true;
            if (closing != null)
            {
                if (closeValue is { } closed)
                    Set(closing, closed, false);
                else
                    At(closing).Pending = true;
            }

            if (openValue is { } start && closeValue is { } end && (start != 0 || end != 0))
                _notes.Add("Opening and closing inventory use each product's current cost.");
            return (true, cost, figures.CostPending);
        }

        private void AddOrWait(string code, decimal? amount)
        {
            if (amount is { } value)
                At(code).Amount += value;
            else
                At(code).Pending = true;
        }

        /// <summary>The stock on hand at the end of the day in the form's currency, or null while a cost or rate it needs is missing.</summary>
        private decimal? InventoryAt(DateTime date)
        {
            var items = InventoryValuationService.ItemsAsOf(data, date);
            if (items.Any(i => i.Item.IsPendingConversion && i.Quantity != 0))
                return null;

            var usd = items.Sum(i => i.Value);
            if (usd == 0 || UsdConversion.IsUsd(currency))
                return Round(usd);

            // The previous year's last day isn't among the dates the figures checked, so its rate may not be on file.
            return ExchangeRateService.Instance is { } rates && rates.TryConvertFromUSD(usd, currency, date, out var converted)
                ? converted
                : null;
        }

        private void AddAssets()
        {
            switch (profile.Assets)
            {
                case AssetClaim.CapitalAllowances:
                    AddCapitalAllowances();
                    break;
                case AssetClaim.WearAndTear:
                    AddWearAndTear();
                    break;
                case AssetClaim.EnteredSchedule:
                    AddEnteredDepreciation();
                    break;
                default:
                    AddDepreciation(profile.AssetLine, scaleVehicles: true);
                    break;
            }

            foreach (var asset in data.Assets.Where(a => a.DisposedDate is { } gone && gone.Date >= YearStart && gone.Date <= YearEnd))
            {
                _notes.Add(asset.DisposalKind == AssetDisposalKind.Sold
                    ? $"The gain or loss on selling {asset.Name} in {YearName} isn't included: report the sale {profile.DisposalReport}."
                    : $"The loss on scrapping {asset.Name} in {YearName} isn't included: report it {profile.DisposalReport}.");
            }
        }

        /// <summary>Puts the year's depreciation from the books on the line, with vehicles at their business share unless the accounts keep them in full, and returns the line.</summary>
        private LineWork? AddDepreciation(string code, bool scaleVehicles)
        {
            decimal others = 0m, vehicles = 0m;
            bool counted = false, pending = false, anyVehicle = false;
            var sources = new List<TaxSummarySource>();
            var withoutCca = new List<string>();

            foreach (var asset in data.Assets)
            {
                var booked = AssetDepreciation.Between(asset, YearStart, YearEnd);
                if (booked == 0)
                    continue;
                if (profile.Assets == AssetClaim.Cca && !asset.FollowsCca)
                {
                    withoutCca.Add(asset.Name);
                    continue;
                }

                var isVehicle = asset.Type == AssetType.Vehicle;
                // The standard mileage rate includes an allowance for the car's depreciation.
                if (isVehicle && UsesStandardRate)
                {
                    _showsVehicle = true;
                    continue;
                }

                counted = true;
                anyVehicle |= isVehicle;
                if (DisplayCurrency.FromNative(booked, asset.Currency, currency, asset.PurchaseDate.Date) is not { } converted)
                {
                    pending = true;
                    continue;
                }

                var amount = Round(converted);
                sources.Add(new TaxSummarySource(asset.Name, amount));
                if (isVehicle)
                    vehicles += amount;
                else
                    others += amount;
            }

            LineWork? work = null;
            if (counted)
            {
                work = Set(code, others + (scaleVehicles ? Round(vehicles * VehicleShare) : vehicles), pending);
                work.Sources.AddRange(sources);
                if (anyVehicle)
                {
                    if (scaleVehicles)
                        work.Detail = $"Vehicles at {Percent(VehiclePercent)} business use";
                    _showsVehicle = true;
                }
                if (profile.AssetNote is { } note)
                    _notes.Add(note);
            }

            if (withoutCca.Count == 1)
                _notes.Add($"Line 9936 leaves out {withoutCca[0]} because it doesn't follow a CCA class. Choose its CCA class on the Assets page.");
            else if (withoutCca.Count > 1)
                _notes.Add($"Line 9936 leaves out {string.Join(", ", withoutCca)} because they don't follow a CCA class. Choose their CCA classes on the Assets page.");
            return work;
        }

        /// <summary>Claims the depreciation the owner enters from the tax depreciation schedule, whose rates differ from the books', keeping the books' figures as its sources; it waits for the figure while the books have any.</summary>
        private void AddEnteredDepreciation()
        {
            var books = AddDepreciation(profile.AssetLine, scaleVehicles: false);
            if (inputs.IndiaDepreciation is { } entered)
            {
                var work = books ?? At(profile.AssetLine);
                work.Amount = entered;
                work.Pending = false;
            }
            else if (books != null)
                books.Pending = true;
        }

        /// <summary>Keeps the books' depreciation in the accounts and adds it back, then claims wear and tear: an eighth of each asset's cost a year for eight years, starting with the year it was bought.</summary>
        private void AddWearAndTear()
        {
            if (profile.BooksDepreciation is { } books && AddDepreciation(books.Line, scaleVehicles: false) is { } booked)
            {
                var addBack = At(books.AddBack);
                addBack.Amount += booked.Amount;
                addBack.Pending |= booked.Pending;
                addBack.Sources.AddRange(booked.Sources);
                addBack.Detail = $"The depreciation in your books, from line {TaxLines.Find(form, books.Line)?.Number}, which capital allowances replace";
            }

            var total = 0m;
            var pending = false;
            var sources = new List<TaxSummarySource>();
            List<string> cars = [], property = [];
            var start = TaxYearStart(data);

            foreach (var asset in data.Assets.Where(a => AssetDepreciation.IsHeldOn(a, YearEnd)))
            {
                var age = year - start.EndYearOf(asset.PurchaseDate);
                if (age is < 0 or >= WearAndTearYears)
                    continue;
                if (asset.Type == AssetType.Vehicle)
                {
                    _showsVehicle = true;
                    cars.Add(asset.Name);
                    continue;
                }
                if (asset.Type is AssetType.Land or AssetType.Building)
                {
                    property.Add(asset.Name);
                    continue;
                }

                if (DisplayCurrency.FromNative(asset.Cost, asset.Currency, currency, asset.PurchaseDate.Date) is not { } converted)
                {
                    pending = true;
                    continue;
                }

                var amount = Round(converted / WearAndTearYears);
                sources.Add(new TaxSummarySource(asset.Name, amount));
                total += amount;
            }

            if (sources.Count > 0 || pending)
            {
                var work = Set(profile.AssetLine, total, pending);
                work.Sources.AddRange(sources);
                work.Detail = "12.5% of the cost of equipment in use at the year's end, for 8 years from the year it was bought";
                _notes.Add("If you also use any of this equipment privately, reduce its wear and tear by the private share.");
            }

            if (cars.Count > 0)
                _notes.Add($"Wear and tear on {string.Join(", ", cars)} isn't included: a car's allowance depends on its CO2 emissions and your business use, so work it out before you file. A van gets 12.5% of its cost a year.");
            if (property.Count > 0)
                _notes.Add($"{string.Join(", ", property)} {(property.Count == 1 ? "isn't" : "aren't")} in the wear and tear on machinery and plant.");
        }

        /// <summary>Claims the Annual Investment Allowance at full cost on the equipment bought in the year, in place of the books' depreciation, and names the assets left for the owner to work out.</summary>
        private void AddCapitalAllowances()
        {
            var total = 0m;
            var pending = false;
            var depreciated = false;
            var sources = new List<TaxSummarySource>();
            List<string> cars = [], property = [], earlier = [];

            foreach (var asset in data.Assets)
            {
                var bought = asset.PurchaseDate.Date >= YearStart && asset.PurchaseDate.Date <= YearEnd;
                var booked = AssetDepreciation.Between(asset, YearStart, YearEnd) != 0;
                if (!bought && !booked)
                    continue;
                depreciated |= booked;

                if (asset.Type == AssetType.Vehicle)
                {
                    _showsVehicle = true;
                    // The mileage rate already covers the vehicle's capital allowances.
                    if (!UsesStandardRate)
                        cars.Add(asset.Name);
                    continue;
                }
                if (asset.Type is AssetType.Land or AssetType.Building)
                {
                    property.Add(asset.Name);
                    continue;
                }
                if (!bought)
                {
                    earlier.Add(asset.Name);
                    continue;
                }

                if (DisplayCurrency.FromNative(asset.Cost, asset.Currency, currency, asset.PurchaseDate.Date) is not { } converted)
                {
                    pending = true;
                    continue;
                }

                var amount = Round(converted);
                sources.Add(new TaxSummarySource(asset.Name, amount));
                total += amount;
            }

            if (sources.Count > 0 || pending)
            {
                var work = Set(profile.AssetLine, total, pending);
                work.Sources.AddRange(sources);
                work.Detail = "The full cost of equipment bought this tax year";
                _notes.Add("If you also use any of this equipment privately, reduce its Annual Investment Allowance by the private share.");
            }

            if (depreciated)
                _notes.Add("The depreciation in your books isn't an allowable expense, so it's left out. Capital allowances take its place.");
            if (cars.Count > 0)
                _notes.Add($"Capital allowances on {string.Join(", ", cars)} aren't included: a car gets a writing-down allowance rather than the Annual Investment Allowance, so work it out at its business share before you file. A van can take the Annual Investment Allowance instead.");
            if (property.Count > 0)
                _notes.Add($"{string.Join(", ", property)} {(property.Count == 1 ? "isn't" : "aren't")} in the capital allowances: land and buildings don't get the Annual Investment Allowance.");
            if (earlier.Count > 0)
                _notes.Add($"{string.Join(", ", earlier)}, bought before this tax year, {(earlier.Count == 1 ? "isn't" : "aren't")} in the capital allowances, since the Annual Investment Allowance is claimed in the year of purchase. If it wasn't claimed in full then, add the writing-down allowance on what's left.");
        }

        private void NoteLeftOutCategories()
        {
            if (_leftOut.Count == 1)
                _notes.Add($"{_leftOut[0].Name} ({Money(_leftOut[0].Amount)}) is left out as not deductible.");
            else if (_leftOut.Count > 1)
                _notes.Add($"These categories are left out as not deductible: {string.Join(", ", _leftOut.Select(r => $"{r.Name} ({Money(r.Amount)})"))}.");
        }

        /// <summary>What the expense lines that come before business use of home add up to, and whether any is still waiting.</summary>
        private (decimal Total, bool Pending) Expenses()
        {
            var lines = TaxLines.For(form)
                .Where(l => l.Parent == null && (l.Kind is TaxLineKind.Expense or TaxLineKind.Meals or TaxLineKind.Vehicle or TaxLineKind.Other or TaxLineKind.Fixed
                                                 || (l.Kind == TaxLineKind.Home && profile.Home == HomeClaim.Share)))
                .Select(l => _lines.GetValueOrDefault(l.Code))
                .OfType<LineWork>()
                .ToList();
            return (lines.Sum(w => w.Amount), lines.Any(w => w.Pending));
        }

        private decimal T2125Totals(bool costShown, decimal cost, bool costPending)
        {
            var sales = Round(figures.Sales);
            var refunds = Round(figures.Refunds);
            var netSales = sales - refunds;
            // CRA's T4002 puts the tax collected less the remittance in adjusted gross sales (amount 3F) and only the 1% credit on line 8230.
            var credit = Round(figures.SalesTaxKeptCredit);
            var keptOnSales = Round(figures.SalesTaxKept) - credit;
            var adjusted = Set("8000", netSales + keptOnSales, false);
            adjusted.Detail =
                $"Sales {Money(sales)} (3A), less returns and refunds {Money(refunds)} (3B). Neither amount includes GST/HST, so the GST/HST part of line 3B is {Money(0m)}.";
            if (keptOnSales != 0m)
                adjusted.Detail += $" Plus {Money(keptOnSales)} of sales tax collected but not remitted under the {Methods()} (3F).";
            if (credit != 0m)
                Set("8230", credit, false).Detail = $"The credit under the {Methods()} on your sales tax returns";
            Set("8299", netSales + keptOnSales + credit, false);

            var gross = netSales + keptOnSales + credit;
            if (costShown)
            {
                gross -= cost;
                Set("8519", gross, costPending);
            }

            var (expenses, expensesPending) = Expenses();
            Set("9368", expenses, expensesPending);
            var net = gross - expenses;
            var netPending = (costShown && costPending) || expensesPending;
            Set("9369", net, netPending);

            var home = At("9945");
            var homeCosts = Round(home.Amount * inputs.HomePercent / 100m);
            if (home.Sources.Count > 0)
                home.Detail = $"{Percent(inputs.HomePercent)} of your home";
            home.Amount = homeCosts > 0 && net > 0 ? Math.Min(homeCosts, net) : 0m;
            home.Pending = netPending && homeCosts > 0;
            if (!home.Pending && homeCosts > home.Amount)
                _notes.Add($"{Money(homeCosts - home.Amount)} of business-use-of-home expenses carries forward to next year, because the claim can't create or increase a loss.");

            Set("9946", net - home.Amount, netPending || home.Pending);
            return net - home.Amount;
        }

        private decimal ScheduleCTotals(bool costShown, decimal cost, bool costPending)
        {
            var sales = Round(figures.Sales);
            var refunds = Round(figures.Refunds);
            Set("C1", sales, false);
            Set("C2", refunds, false);
            Set("C3", sales - refunds, false);

            var costOfGoods = costShown ? cost : 0m;
            var pending = costShown && costPending;
            var gross = sales - refunds - costOfGoods;
            var kept = Round(figures.SalesTaxKept);
            Set("C4", costOfGoods, pending);
            Set("C5", gross, pending);
            var other = Set("C6", kept, false);
            if (kept != 0m)
                other.Detail = "Sales tax kept under a simplified scheme";
            gross += kept;
            Set("C7", gross, pending);

            var (expenses, expensesPending) = Expenses();
            Set("C28", expenses, expensesPending);
            var tentative = gross - expenses;
            var tentativePending = pending || expensesPending;
            Set("C29", tentative, tentativePending);

            var feet = Math.Clamp(inputs.BusinessSquareFeet, 0m, SimplifiedMaxSquareFeet);
            var allowed = feet * SimplifiedRate;
            var home = Set("C30", allowed > 0 && tentative > 0 ? Math.Min(allowed, tentative) : 0m, tentativePending && allowed > 0);
            if (allowed > 0)
            {
                home.Detail = $"Simplified method: {Number(feet)} square feet at {Money(SimplifiedRate)}";
                _notes.Add("Line 30 uses the simplified method, which stands in for your actual home costs: set any category for home rent, mortgage interest or utilities to Leave out.");
            }

            Set("C31", tentative - home.Amount, tentativePending || home.Pending);
            return tentative - home.Amount;
        }

        /// <summary>The sales less refunds, with any sales tax kept under a flat rate scheme added, and a detail that says so.</summary>
        private (decimal Amount, string? Detail) Takings(string tax)
        {
            var sales = Round(figures.Sales);
            var refunds = Round(figures.Refunds);
            var kept = Round(figures.SalesTaxKept);
            if (refunds == 0m && kept == 0m)
                return (sales, null);

            var detail = $"Sales {Money(sales)}, less refunds {Money(refunds)}.";
            if (kept != 0m)
                detail += $" Plus {Money(kept)} of {tax} collected but not paid over under the {Methods()}.";
            return (sales - refunds + kept, detail);
        }

        /// <summary>The UK pages: turnover less allowable expenses is the net profit or loss, and the capital allowances come off that for the profit for tax purposes.</summary>
        private decimal UkTotals(SelfEmploymentTotals pages)
        {
            var (turnover, detail) = Takings("VAT");
            Set(pages.Turnover, turnover, false).Detail = detail;

            var (expenses, pending) = Expenses();
            Set(pages.Expenses, expenses, pending);
            var net = turnover - expenses;
            SetSigned(pages.Profit, pages.Loss, net, pending);

            var allowances = _lines.GetValueOrDefault(profile.AssetLine);
            var claimed = allowances?.Amount ?? 0m;
            var claimedPending = allowances?.Pending ?? false;
            if (pages.Allowances is { } allowancesTotal)
            {
                if (allowances != null)
                    Set(allowancesTotal, claimed, claimedPending);
                else
                    _hidden.Add(allowancesTotal);
            }

            var taxable = net - claimed;
            SetSigned(pages.TaxProfit, pages.TaxLoss, taxable, pending || claimedPending);
            return taxable;
        }

        /// <summary>Shows a result on the profit box when it is zero or more, else as a positive amount on the loss box.</summary>
        private void SetSigned(string profit, string loss, decimal amount, bool pending)
        {
            if (amount >= 0m)
            {
                Set(profit, amount, pending);
                _hidden.Add(loss);
            }
            else
            {
                Set(loss, -amount, pending);
                _hidden.Add(profit);
            }
        }

        /// <summary>Australia's item P8: the total expenses start from the cost of sales, and the net income is the total business income less them.</summary>
        private decimal BpiTotals(bool costShown, decimal cost, bool costPending)
        {
            var (income, detail) = Takings("GST");
            Set("AIJ", income, false).Detail = detail;
            Set("AIT", income, false);

            var costOfSales = costShown ? cost : 0m;
            var (expenses, expensesPending) = Expenses();
            var pending = (costShown && costPending) || expensesPending;
            Set("AT", costOfSales + expenses, pending);
            var net = income - costOfSales - expenses;
            Set("AC", net, pending);
            return net;
        }

        /// <summary>New Zealand's IR3B: sales less the cost of sales, plus other income, less the total expenses is the net income.</summary>
        private decimal Ir3bTotals(bool costShown, decimal cost, bool costPending)
        {
            var (sales, detail) = Takings("GST");
            Set("N1", sales, false).Detail = detail;

            var costOfSales = costShown ? cost : 0m;
            var grossPending = costShown && costPending;
            var gross = sales - costOfSales;
            Set("N6", gross, grossPending);
            Set("N8", gross, grossPending);

            var (expenses, expensesPending) = Expenses();
            var pending = grossPending || expensesPending;
            Set("N26", expenses, expensesPending);
            var net = gross - expenses;
            Set("N27", net, pending);
            Set("N29", net, pending);
            return net;
        }

        /// <summary>Ireland's Form 11: the profit per accounts, the private shares, entertainment and depreciation added back to it, and the wear and tear claimed against the result.</summary>
        private decimal Form11Totals(bool costShown, decimal cost, bool costPending)
        {
            var (turnover, detail) = Takings("VAT");
            Set("I128", turnover, false).Detail = detail;

            var grossPending = costShown && costPending;
            var gross = turnover - (costShown ? cost : 0m);
            Set("I132", gross, grossPending);

            var (expenses, expensesPending) = Expenses();
            var pending = grossPending || expensesPending;
            var net = gross - expenses;
            SetSigned("I157", "I158", net, pending);

            var adjustments = TaxLines.For(form).Where(l => l.Kind == TaxLineKind.Adjustment)
                .Select(l => _lines.GetValueOrDefault(l.Code)).OfType<LineWork>().ToList();
            var adjusted = net + adjustments.Sum(w => w.Amount);
            var adjustedPending = pending || adjustments.Any(w => w.Pending);
            SetSigned("I108A", "I108B", adjusted, adjustedPending);

            AddBalanceSheet();

            var allowances = _lines.GetValueOrDefault(profile.AssetLine);
            return adjusted - (allowances?.Amount ?? 0m);
        }

        /// <summary>India's ITR-3: sales less the cost of goods is the gross profit, and the gross profit less the expenses is the net profit.</summary>
        private decimal IndiaTotals(bool costShown, decimal cost, bool costPending)
        {
            var sales = Round(figures.Sales) - Round(figures.Refunds);
            Set("INsales", sales, false);
            var grossPending = costShown && costPending;
            var gross = sales - (costShown ? cost : 0m);
            Set("INgross", gross, grossPending);

            var (expenses, expensesPending) = Expenses();
            var net = gross - expenses;
            Set("INnet", net, grossPending || expensesPending);
            return net;
        }

        /// <summary>Form 11's capital account and balance sheet lines, from the Balance Sheet on the year's last day.</summary>
        private void AddBalanceSheet()
        {
            var (ownerIn, ownerOut, ownerPending) = OwnerMoneyTotals.Between(data, YearStart, ClosingDate, currency);
            Set("I145", Round(ownerIn), ownerPending);
            Set("I146", Round(ownerOut), ownerPending);

            if (balance is null)
            {
                foreach (var code in new[] { "I147A", "I148", "I149", "I150", "I151", "I154", "I155", "I156A" })
                    At(code).Pending = true;
                _hidden.UnionWith(["I147B", "I156B"]);
                return;
            }

            var pending = balance.Pending;
            var netAssets = Round(balance.NetAssets);
            SetSigned("I147A", "I147B", netAssets, pending);
            Set("I148", Round(balance.Inventory), pending);
            // A VAT refund due is owed to the business, so it sits with the debtors rather than as a negative tax creditor.
            Set("I149", Round(balance.AccountsReceivable + Math.Max(-balance.TaxOwed, 0m)), pending);
            Set("I150", Round(Math.Max(balance.Cash, 0m)), pending);
            Set("I151", Round(balance.Loans + Math.Max(-balance.Cash, 0m)), pending);
            Set("I154", Round(balance.OtherOwed), pending);
            Set("I155", Round(Math.Max(balance.TaxOwed, 0m)), pending);
            SetSigned("I156A", "I156B", netAssets, pending);
            _notes.Add($"Lines 145 to 156 come from your Balance Sheet on {ClosingDate.ToString("d MMMM yyyy", CultureInfo.InvariantCulture)}. "
                       + "Line 155 holds the VAT and payroll taxes you owe, and lines 147 and 156 your total equity. Check them against the Balance Sheet before you file.");
        }

        private List<TaxSummarySection> Sections(bool costShown)
        {
            var catalogue = TaxLines.For(form);
            var income = profile.Income;
            var costOfGoods = profile.CostOfGoods;
            var later = profile.LaterSections.SelectMany(s => s.Lines).ToHashSet();

            var sections = new List<TaxSummarySection> { Section(profile.IncomeTitle, catalogue.Where(l => income.Contains(l.Code))) };
            if (costShown || profile.CostOfGoodsAlways)
                sections.Add(Section(profile.CostOfGoodsTitle, catalogue.Where(l => costOfGoods.Contains(l.Code))));
            // T2125's 3A and 3B are given in line 8000's detail rather than as lines of their own.
            sections.Add(Section(profile.ExpensesTitle, catalogue.Where(l => l.Parent == null && !income.Contains(l.Code) && !costOfGoods.Contains(l.Code)
                                                                && !later.Contains(l.Code) && l.Kind != TaxLineKind.Income)));
            foreach (var (title, lines) in profile.LaterSections)
                sections.Add(Section(title, catalogue.Where(l => lines.Contains(l.Code))));
            return sections.Where(s => s.Lines.Count > 0).ToList();
        }

        private TaxSummarySection Section(string title, IEnumerable<TaxLine> lines) =>
            new(title, lines.Where(Shows).Select(ToSummaryLine).ToList());

        private bool Shows(TaxLine line)
        {
            if (line.Parent != null || _hidden.Contains(line.Code))
                return false;
            var work = _lines.GetValueOrDefault(line.Code);
            return line.Kind == TaxLineKind.Total || profile.AlwaysShown.Contains(line.Code) || work is { Pending: true } || work is { Amount: not 0m };
        }

        private TaxSummaryLine ToSummaryLine(TaxLine line)
        {
            var work = _lines.GetValueOrDefault(line.Code) ?? new LineWork();
            return new TaxSummaryLine(line, work.Pending ? null : work.Amount, work.Detail, [.. work.Sources]);
        }
    }
}
