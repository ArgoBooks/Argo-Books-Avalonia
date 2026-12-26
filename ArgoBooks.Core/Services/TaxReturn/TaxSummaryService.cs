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

/// <summary>Puts a tax year's Income Statement figures on the lines of the T2125 or Schedule C.</summary>
public static class TaxSummaryService
{
    private const decimal MealsShare = 0.5m;
    private const decimal SimplifiedRate = 5m;
    private const decimal SimplifiedMaxSquareFeet = 300m;

    private static readonly string[] T2125Income = ["8000", "8230", "8299"];
    private static readonly string[] T2125CostOfGoods = ["8300", "8320", "8340", "8360", "8450", "8500", "8518", "8519"];
    private static readonly string[] ScheduleCIncome = ["C1", "C2", "C3", "C4", "C5", "C6", "C7"];
    private static readonly string[] ScheduleCCostOfGoods = ["C35", "C36", "C37", "C38", "C39", "C41", "C42"];

    /// <summary>Lines shown even at zero that aren't totals: the forms' home lines, and Schedule C's other income, which the books never fill.</summary>
    private static readonly string[] AlwaysShown = ["9945", "C6", "C30"];

    /// <summary>The form for the company's country and business type, or null outside Canada and the United States or where the business files another return.</summary>
    public static TaxForm? FormFor(CompanyData data) =>
        FormFor(data.Settings.Company.Country, data.Settings.Company.BusinessType);

    /// <summary>A type that isn't set, or isn't one of the country's, gets the form, so an empty field never hides the summary.</summary>
    public static TaxForm? FormFor(string? country, string? businessType)
    {
        if (OtherReturnFor(country, businessType) != null)
            return null;
        return CraFormat.IsCanada(country) ? TaxForm.T2125
            : CraFormat.IsUnitedStates(country) ? TaxForm.ScheduleC
            : null;
    }

    public static OtherTaxReturn? OtherReturnFor(CompanyData data) =>
        OtherReturnFor(data.Settings.Company.Country, data.Settings.Company.BusinessType);

    /// <summary>The return the business files instead of the T2125 or Schedule C, or null when one of those is its form.</summary>
    public static OtherTaxReturn? OtherReturnFor(string? country, string? businessType)
    {
        bool Is(string type) => BusinessTypes.Is(businessType, type);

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

        return null;
    }

    /// <summary>Whether the country has a tax return summary, whether or not this business type files the form it covers.</summary>
    public static bool HasSummary(CompanyData data) =>
        CraFormat.IsCanada(data.Settings.Company.Country) || CraFormat.IsUnitedStates(data.Settings.Company.Country);

    /// <summary>The tax years up to this one with sales or expenses, newest first, each named by the year its financial year ends in.</summary>
    public static List<int> Years(CompanyData data)
    {
        var start = FinancialYear.For(data);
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
    public static int CurrentYear(CompanyData data) => FinancialYear.For(data).EndYearOf(DateTime.Today);

    /// <summary>The first and last day of a tax year: the calendar year, or the financial year ending in it when the company's starts on another day.</summary>
    public static (DateTime Start, DateTime End) Period(CompanyData data, int year) => FinancialYear.For(data).Ending(year);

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
            UseStandardMileageRate = earlier?.UseStandardMileageRate ?? false
        };
    }

    /// <summary>The line the user chose for the category on this form, else the guess from its name.</summary>
    public static string? LineFor(CompanyData data, TaxForm form, string categoryId, string categoryName) =>
        StoredLine(data, form, categoryId) ?? GuessedLine(data, form, categoryId, categoryName);

    // Card tips paid out are wages paid to employees, whatever the category is renamed to.
    private static string? GuessedLine(CompanyData data, TaxForm form, string categoryId, string categoryName) =>
        !string.IsNullOrEmpty(data.Settings.TipsCategoryId) && categoryId == data.Settings.TipsCategoryId
            ? form == TaxForm.T2125 ? "9060" : "C26"
            : TaxLineGuess.For(form, categoryName);

    private static string? StoredLine(CompanyData data, TaxForm form, string categoryId) =>
        data.TaxCategoryLines.FirstOrDefault(l => l.Form == form && l.CategoryId == categoryId && !string.IsNullOrEmpty(l.Line))?.Line;

    public static TaxSummary Build(CompanyData data, TaxForm form, int year, SalesTaxRulesService? rules = null)
    {
        var currency = form == TaxForm.T2125 ? "CAD" : "USD";
        var inputs = InputsFor(data, year);
        var (start, end) = Period(data, year);
        var service = new AccountingReportDataService(data, new ReportFilters { StartDate = start, EndDate = end })
        {
            SalesTaxRules = rules
        };
        var figures = service.IncomeStatementFiguresIn(currency);
        var mileage = MileageLog.For(data, year);
        if (figures.NeedsRates)
            return new TaxSummary(form, year, currency, true, [], [], [], [], inputs, false, false, 0m) { Mileage = mileage };

        var waiting = figures.ConversionsPending ? service.CountWaitingForRates(currency) : 0;
        return new Builder(data, form, year, currency, inputs, figures, waiting, mileage).Build();
    }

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

    private sealed class Builder(CompanyData data, TaxForm form, int year, string currency, TaxSummaryYear inputs, IncomeStatementFigures figures, int waiting, MileageSummary mileage)
    {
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
        private bool _chartNote;
        private readonly HashSet<string> _paidBackNames = [];

        private bool IsT2125 => form == TaxForm.T2125;

        private DateTime YearStart => Period(data, year).Start;

        private DateTime YearEnd => Period(data, year).End;

        /// <summary>The day closing inventory is valued at: the year's end, or today while the year is still running.</summary>
        private DateTime ClosingDate => YearEnd < DateTime.Today ? YearEnd : DateTime.Today;

        private decimal VehiclePercent => mileage.LogPercent ?? inputs.VehiclePercent;

        private decimal VehicleShare => VehiclePercent / 100m;

        private bool UsesStandardRate => !IsT2125 && inputs.UseStandardMileageRate;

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

            PlaceCategories();
            AddMileage();
            AddFixedSources();
            var (costShown, cost, costPending) = AddCostOfGoods();
            AddAssets();
            NoteLeftOutCategories();
            var net = IsT2125 ? T2125Totals(costShown, cost, costPending) : ScheduleCTotals(costShown, cost, costPending);

            return new TaxSummary(form, year, currency, false, Sections(costShown), _rows, _notes, _problems, inputs,
                _showsVehicle, _showsHome || !IsT2125, net) { Mileage = mileage };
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
                // The standard mileage rate stands in for the car's running costs and lease.
                if (!isMileagePaidBack && UsesStandardRate && code is "C9" or "C20aL")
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
                }
                else if (line.Kind == TaxLineKind.Vehicle)
                {
                    work.Detail = ShareDetail;
                    work.Amount = Round(work.Amount * VehicleShare);
                }
            }

            foreach (var (code, row) in mileagePaidBack)
                At(code).Add(row.Name, row.Amount);

            FoldInsideLines();

            if (unassigned.Count == 1)
                _problems.Add($"Choose a line for 1 category on the Categories tab before downloading: {unassigned[0]}.");
            else if (unassigned.Count > 1)
                _problems.Add($"Choose a line for {unassigned.Count} categories on the Categories tab before downloading: {string.Join(", ", unassigned)}.");
        }

        /// <summary>Adds each line that sits inside a parent line into the parent, so the summary shows only the parent.</summary>
        private void FoldInsideLines()
        {
            var parking = false;
            foreach (var line in TaxLines.For(form).Where(l => l.Parent != null))
            {
                if (!_lines.Remove(line.Code, out var child))
                    continue;

                if (line.Code == "9281I" || line.Code == "9281L")
                    _chartNote |= child.Amount != 0m || child.Sources.Count > 0;
                if (line.Code == "9281P" || line.Code == "C9P")
                    parking = child.Sources.Any(s => !_paidBackNames.Contains(s.Name));
                if (line.Code == "C20aL")
                    child.Detail = $"Vehicle lease at {Percent(VehiclePercent)} business use";

                var parent = At(line.Parent!);
                parent.Amount += child.Amount;
                parent.Pending |= child.Pending;
                parent.Sources.AddRange(child.Sources);
                if (line.Code == "C20aL")
                    parent.Detail = child.Detail;
                else
                    parent.Detail ??= child.Detail;
            }

            if (parking && _lines.GetValueOrDefault(IsT2125 ? "9281" : "C9") is { Detail: not null } vehicle)
                vehicle.Detail += IsT2125 ? ", plus business parking at its full amount" : ", plus parking and tolls at their full amount";

            if (_chartNote && IsT2125)
                _notes.Add("Interest and leasing on a passenger vehicle have monthly limits (Charts B and C of the T2125). Check them before you file.");
        }

        private void AddMileage()
        {
            if (mileage.TripCount > 0)
                _showsVehicle = true;
            if (mileage.MissingReadings)
                _notes.Add($"Add the odometer readings for {year} on the Mileage page to work out business use from your trips.");
            if (mileage.TripsExceedReadings)
            {
                var units = mileage.Unit == DistanceUnit.Miles ? "miles" : "km";
                _problems.Add($"Your mileage log for {year} has more business {units} than the odometer readings show. Check the readings on the Mileage page.");
            }
            if (mileage.BusinessCarCount >= 2)
                _notes.Add("Business use combines all your business cars.");
            if (UsesStandardRate)
                AddStandardRate();
        }

        /// <summary>Makes line 9 each trip's miles at the IRS rate for its date, rounded to the cent, plus parking and tolls.</summary>
        private void AddStandardRate()
        {
            var groups = MileageLog.BusinessTripsIn(data, year)
                .OrderBy(t => t.Date)
                .GroupBy(t => MileageRates.RateOn(t.Date))
                .ToList();
            var rated = groups.Where(g => g.Key != null).Select(g => (Rate: g.Key!.Value, Trips: g.ToList())).ToList();

            var work = At("C9");
            if (rated.Count > 0)
            {
                var total = rated.Sum(g => g.Trips.Sum(t => Round(t.Distance * g.Rate)));
                var parking = work.Sources.Any(s => !_paidBackNames.Contains(s.Name));
                work.Amount += total;
                work.Sources.Insert(0, new TaxSummarySource("Standard mileage rate", total));
                work.Detail = string.Join(" and ", rated.Select(g =>
                    $"{MileageLog.FormatDistance(g.Trips.Sum(t => t.Distance), mileage.Unit)} at {(g.Rate * 100m).ToString("0.#", CultureInfo.InvariantCulture)}¢"));
                if (parking)
                    work.Detail += ", plus parking and tolls";
            }

            _notes.Add("The standard mileage rate replaces your actual car costs, lease payments and the car's depreciation.");
            _notes.Add("You can use the standard mileage rate for a vehicle only if you used it in the first year you drove that vehicle for business.");
            if (mileage.TripCount == 0)
                _problems.Add($"Log your business trips for {year} on the Mileage page to use the standard mileage rate.");
            else if (groups.Any(g => g.Key == null))
                _problems.Add($"The IRS mileage rate for {year} isn't in Argo Books yet. Turn off the standard mileage rate or update Argo Books.");
        }

        private void AddFixedSources()
        {
            AddFixed(IsT2125 ? "9060" : "C26", "Pay runs", figures.Wages, figures.PayrollPending);
            AddFixed(IsT2125 ? "9060" : "C23", "Employer contributions", figures.EmployerContributions, figures.PayrollPending);
            AddFixed(IsT2125 ? "8590" : "C27b", "Written-off invoices", figures.BadDebts, figures.BadDebtsPending);
        }

        private void AddFixed(string code, string name, decimal amount, bool pending)
        {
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
            if (books == 0 && !figures.CostPending && !_anyCostOfGoodsCategory)
                return (false, 0m, false);

            var (opening, purchases, closing, total) = IsT2125 ? ("8300", "8320", "8500", "8518") : ("C35", "C36", "C41", "C42");
            var cost = books + _costOfGoodsCategories;
            Set(total, cost, figures.CostPending);

            var openValue = InventoryAt(YearEnd.AddYears(-1));
            var closeValue = InventoryAt(ClosingDate);
            decimal? bought = openValue is { } o && closeValue is { } c && !figures.CostPending ? books - o + c : null;

            if (bought < 0)
            {
                _hidden.Add(closing);
                _notes.Add("Opening inventory, purchases and closing inventory couldn't be worked out separately for this year, so only the total cost of goods sold is shown. "
                           + "Check them against your stock records before you file.");
                return (true, cost, figures.CostPending);
            }

            AddOrWait(opening, openValue);
            // Named beside the line's categories, so its breakdown adds up to the line.
            if (bought is { } stock)
            {
                if (stock != 0)
                    At(purchases).Add("Stock bought, from inventory records", stock);
            }
            else
                At(purchases).Pending = true;
            if (closeValue is { } closed)
                Set(closing, closed, false);
            else
                At(closing).Pending = true;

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
            decimal others = 0m, vehicles = 0m;
            bool counted = false, pending = false, anyVehicle = false;
            var sources = new List<TaxSummarySource>();
            var withoutCca = new List<string>();

            foreach (var asset in data.Assets)
            {
                var booked = AssetDepreciation.Between(asset, YearStart, YearEnd);
                if (booked == 0)
                    continue;
                if (IsT2125 && !asset.FollowsCca)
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

            if (counted)
            {
                var work = Set(IsT2125 ? "9936" : "C13", others + Round(vehicles * VehicleShare), pending);
                work.Sources.AddRange(sources);
                if (anyVehicle)
                {
                    work.Detail = $"Vehicles at {Percent(VehiclePercent)} business use";
                    _showsVehicle = true;
                }
                if (!IsT2125)
                    _notes.Add("Line 13 is the depreciation in your books. Form 4562 works out the amount the IRS allows.");
            }

            if (withoutCca.Count == 1)
                _notes.Add($"Line 9936 leaves out {withoutCca[0]} because it doesn't follow a CCA class. Choose its CCA class on the Assets page.");
            else if (withoutCca.Count > 1)
                _notes.Add($"Line 9936 leaves out {string.Join(", ", withoutCca)} because they don't follow a CCA class. Choose their CCA classes on the Assets page.");

            var report = IsT2125 ? "in the CCA schedule" : "on Form 4797";
            foreach (var asset in data.Assets.Where(a => a.DisposedDate is { } gone && gone.Date >= YearStart && gone.Date <= YearEnd))
            {
                _notes.Add(asset.DisposalKind == AssetDisposalKind.Sold
                    ? $"The gain or loss on selling {asset.Name} in {year} isn't included: report the sale {report}."
                    : $"The loss on scrapping {asset.Name} in {year} isn't included: report it {report}.");
            }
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
                .Where(l => l.Parent == null && l.Kind is TaxLineKind.Expense or TaxLineKind.Meals or TaxLineKind.Vehicle or TaxLineKind.Other or TaxLineKind.Fixed)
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

        private List<TaxSummarySection> Sections(bool costShown)
        {
            var catalogue = TaxLines.For(form);
            var income = IsT2125 ? T2125Income : ScheduleCIncome;
            var costOfGoods = IsT2125 ? T2125CostOfGoods : ScheduleCCostOfGoods;

            var sections = new List<TaxSummarySection> { Section("Income", catalogue.Where(l => income.Contains(l.Code))) };
            if (costShown)
                sections.Add(Section("Cost of goods sold", catalogue.Where(l => costOfGoods.Contains(l.Code))));
            // T2125's 3A and 3B are given in line 8000's detail rather than as lines of their own.
            sections.Add(Section("Expenses", catalogue.Where(l => l.Parent == null && !income.Contains(l.Code) && !costOfGoods.Contains(l.Code) && l.Kind != TaxLineKind.Income)));
            return sections;
        }

        private TaxSummarySection Section(string title, IEnumerable<TaxLine> lines) =>
            new(title, lines.Where(Shows).Select(ToSummaryLine).ToList());

        private bool Shows(TaxLine line)
        {
            if (line.Parent != null || _hidden.Contains(line.Code))
                return false;
            var work = _lines.GetValueOrDefault(line.Code);
            return line.Kind == TaxLineKind.Total || AlwaysShown.Contains(line.Code) || work is { Pending: true } || work is { Amount: not 0m };
        }

        private TaxSummaryLine ToSummaryLine(TaxLine line)
        {
            var work = _lines.GetValueOrDefault(line.Code) ?? new LineWork();
            return new TaxSummaryLine(line, work.Pending ? null : work.Amount, work.Detail, [.. work.Sources]);
        }
    }
}
