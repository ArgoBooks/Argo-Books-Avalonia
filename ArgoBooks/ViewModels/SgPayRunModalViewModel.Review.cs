using System.Collections.ObjectModel;
using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Sg;
using ArgoBooks.Core.Models.Payroll.Sg.Rates;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Payroll;
using ArgoBooks.Core.Services.Payroll.Sg;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using ArgoBooks.Shared.Telemetry;
using CommunityToolkit.Mvvm.ComponentModel;

namespace ArgoBooks.ViewModels;

public partial class SgPayRunModalViewModel
{
    /// <summary>The order the Worth knowing card lists the engine's notes in: CPF first, then pay, then SDL.</summary>
    private static readonly SgNoteKind[] NoteOrder =
    [
        SgNoteKind.NewAgeBand, SgNoteKind.AwCeilingReached, SgNoteKind.AwTopUp, SgNoteKind.ExcessCpf, SgNoteKind.PrYear,
        SgNoteKind.NoCpfForeigner, SgNoteKind.FundPaidDirect, SgNoteKind.HeldForTaxClearance, SgNoteKind.DeductionOverLimit,
        SgNoteKind.BonusAfterMonth, SgNoteKind.PayDateLate, SgNoteKind.SdlRounded, SgNoteKind.SdlPaidDirect, SgNoteKind.OvertimeOver72,
    ];

    /// <summary>The statutory lines in the order an employee's deductions list them.</summary>
    private static readonly string[] DeductionOrder =
    [
        SgStatutoryCodes.Cpf, SgStatutoryCodes.CpfAwTopUp, SgStatutoryCodes.Cdac, SgStatutoryCodes.Ecf, SgStatutoryCodes.Mbmf,
        SgStatutoryCodes.Sinda, SgStatutoryCodes.CommunityChest,
    ];

    private static readonly string[] AgencyOrder = [SgAgencies.Cpf, SgAgencies.Muis, SgAgencies.Sinda, SgAgencies.Swda];

    #region Step 3: review

    public ObservableCollection<string> WorthKnowing { get; } = [];

    public bool HasWorthKnowing => WorthKnowing.Count > 0;

    public ObservableCollection<SgPayRunBlock> Blocks { get; } = [];

    public bool HasBlocks => Blocks.Count > 0;

    public ObservableCollection<SgPayRunReviewEmployee> ReviewEmployees { get; } = [];

    public ObservableCollection<SgPayRunOwedRow> Owed { get; } = [];

    [ObservableProperty]
    private string _totalNet = string.Empty;

    [ObservableProperty]
    private string _netNote = string.Empty;

    [ObservableProperty]
    private string _totalCost = string.Empty;

    #endregion

    #region Step 2 to 3: the review

    private void ClearReview()
    {
        WorthKnowing.Clear();
        Blocks.Clear();
        ReviewEmployees.Clear();
        Owed.Clear();
    }

    private void BuildReview()
    {
        ClearReview();
        if (_draft == null || Data is not { } data || TableFor(_draft.PeriodStart) is not { } table)
            return;

        foreach (PayRunLine line in _draft.Lines)
            ReviewEmployees.Add(ReviewFor(line, table));

        AddBlocks(data);
        AddWorthKnowing(data, table);

        List<PayrollStatutoryLine> statutory = [.. _draft.Lines.SelectMany(l => l.Sg?.Statutory ?? [])];
        TotalNet = Dollars(_draft.Lines.Sum(l => l.NetPay));
        NetNote = "Paid to your employees on {0}".TranslateFormat(DayMonthYear(_draft.PayDate));
        DateTime due = SgRemittances.DueOn(_draft.PeriodStart, _rates);
        foreach (IGrouping<string, PayrollStatutoryLine> agency in statutory.GroupBy(s => s.AgencyId)
                     .OrderBy(g => Array.IndexOf(AgencyOrder, g.Key) is var i and >= 0 ? i : AgencyOrder.Length))
        {
            decimal amount = agency.Sum(s => s.Employee + s.Employer);
            if (amount <= 0m)
                continue;
            Owed.Add(new SgPayRunOwedRow(agency.Key, "Owed to {0}".TranslateFormat(agency.First().AgencyName), Dollars(amount), OwedNote(agency.Key, [.. agency], due)));
        }

        TotalCost = Dollars(_draft.TotalGross + statutory.Sum(s => s.Employer));
    }

    private static SgPayRunReviewEmployee ReviewFor(PayRunLine line, SgPayrollRateTable table)
    {
        SgPayLine sg = line.Sg ?? new SgPayLine();
        var lines = new List<SgPayRunReviewLine>();
        foreach (SgEarning earning in sg.Earnings.Where(e => e.Amount != 0m))
        {
            string name = earning.Role == SgItemRole.Overtime
                ? "Overtime, {0} hours".TranslateFormat(Number(earning.Quantity))
                : earning.Name.Translate();
            lines.Add(new SgPayRunReviewLine(name, Amount(earning.Amount)));
        }

        lines.Add(new SgPayRunReviewLine("Gross".Translate(), Amount(line.GrossPay), IsTotal: true));
        foreach (PayrollStatutoryLine deduction in sg.Statutory.Where(s => s.Employee != 0m).OrderBy(s => Array.IndexOf(DeductionOrder, s.Code)))
            lines.Add(new SgPayRunReviewLine(deduction.Name.Translate(), Amount(-deduction.Employee)));
        foreach (SgDeduction deduction in sg.Deductions.Where(d => d.Amount != 0m))
            lines.Add(new SgPayRunReviewLine(deduction.Name.Translate(), Amount(-deduction.Amount)));
        lines.Add(new SgPayRunReviewLine(sg.HeldForTaxClearance ? "Net pay, held for tax clearance".Translate() : "Net pay".Translate(), Amount(line.NetPay), IsNet: true));

        decimal cpf = sg.Statutory.Where(s => s.Code is SgStatutoryCodes.Cpf or SgStatutoryCodes.CpfAwTopUp).Sum(s => s.Employer);
        decimal sdl = sg.Statutory.Where(s => s.Code == SgStatutoryCodes.Sdl).Sum(s => s.Employer);
        List<string> costs = [];
        if (cpf != 0m)
            costs.Add($"{SgPayrollEngine.CpfName} {Amount(cpf)}");
        if (sdl != 0m)
            costs.Add($"{SgPayrollEngine.SdlName} {Amount(sdl)}");

        return new SgPayRunReviewEmployee
        {
            EmployeeId = line.EmployeeId,
            Name = line.EmployeeName,
            Gross = Amount(line.GrossPay),
            Net = "net {0}".TranslateFormat(Amount(line.NetPay)),
            Lines = lines,
            EmployerCost = costs.Count == 0 ? string.Empty : "Your cost on top: {0}".TranslateFormat(string.Join(" · ", costs)),
            CpfWages = sg.CpfTable == null
                ? string.Empty
                : sg.Aw != 0m
                    ? "CPF Table {0}, {1}: ordinary wages {2}, additional wages {3}".TranslateFormat(sg.CpfTable, BandText(sg.CpfBand), Amount(sg.Ow), Amount(sg.Aw))
                    : "CPF Table {0}, {1}: ordinary wages {2}".TranslateFormat(sg.CpfTable, BandText(sg.CpfBand), Amount(sg.Ow)),
        };
    }

    // CPF Board's line names its three parts; a body paid directly names the employees it is for.
    private string OwedNote(string agencyId, List<PayrollStatutoryLine> lines, DateTime due)
    {
        string by = ShortDate(due);
        if (agencyId == SgAgencies.Cpf)
        {
            decimal cpf = lines.Where(s => s.Code is SgStatutoryCodes.Cpf or SgStatutoryCodes.CpfAwTopUp).Sum(s => s.Employee + s.Employer);
            decimal sdl = lines.Where(s => s.Code is SgStatutoryCodes.Sdl or SgStatutoryCodes.SdlRounding).Sum(s => s.Employer);
            decimal funds = lines.Sum(s => s.Employee + s.Employer) - cpf - sdl;
            List<string> parts = [];
            if (cpf != 0m)
                parts.Add($"{SgPayrollEngine.CpfName} {Amount(cpf)}");
            if (funds != 0m)
                parts.Add("funds {0}".TranslateFormat(Amount(funds)));
            if (sdl != 0m)
                parts.Add($"{SgPayrollEngine.SdlName} {Amount(sdl)}");
            return "{0}, by {1}".TranslateFormat(string.Join(" · ", parts), by);
        }

        if (agencyId == SgAgencies.Swda)
            return "SDL by PayNow, by {0}".TranslateFormat(by);

        string names = string.Join(", ", _draft!.Lines.Where(l => l.Sg?.Statutory.Any(s => s.AgencyId == agencyId && s.Employee + s.Employer != 0m) == true).Select(l => l.EmployeeName));
        return "{0} for {1}, by {2}".TranslateFormat(lines[0].Name, names, by);
    }

    private void AddBlocks(CompanyData data)
    {
        List<SgNote> blocking = [.. _payroll.Notes.Where(n => n.Blocks)];
        if (blocking.Any(n => n.Kind == SgNoteKind.MissingSetup))
            Blocks.Add(new SgPayRunBlock("Add your UEN and CPF Submission Number in Payroll setup before approving.".Translate(), "Payroll setup".Translate(), SgPayrollWindows.OpenSetup));

        foreach (SgNote note in blocking.Where(n => n.Kind != SgNoteKind.MissingSetup))
        {
            if (data.Employees.FirstOrDefault(e => e.Id == note.EmployeeId) is not { } employee)
                continue;
            string? text = note.Kind switch
            {
                SgNoteKind.MissingDateOfBirth => "Add {0}'s date of birth: CPF needs it for the age band.".TranslateFormat(employee.Name),
                SgNoteKind.MissingPrSince => "Add the date {0} became a permanent resident: CPF needs it for the table.".TranslateFormat(employee.Name),
                SgNoteKind.BadIdCheckLetter => SgIds.Normalize(employee.Sg?.IdNumber) is ['S' or 'T', ..]
                    ? "Check {0}'s NRIC: the last letter doesn't match.".TranslateFormat(employee.Name)
                    : "Check {0}'s FIN: the last letter doesn't match.".TranslateFormat(employee.Name),
                _ => null,
            };
            if (text != null)
                Blocks.Add(new SgPayRunBlock(text, "Edit employee".Translate(), () => SgPayrollWindows.OpenEditEmployee(employee)));
        }
    }

    private void AddWorthKnowing(CompanyData data, SgPayrollRateTable table)
    {
        List<SgNote> notes = [.. _payroll.Notes.Where(n => !n.Blocks)];
        bool sdlDirect = notes.Any(n => n.Kind == SgNoteKind.SdlPaidDirect);
        foreach (SgNoteKind kind in NoteOrder)
        {
            // A bonus paid late and a late pay date are about the whole run, so each is said once.
            IEnumerable<SgNote> ofKind = notes.Where(n => n.Kind == kind);
            if (kind is SgNoteKind.BonusAfterMonth or SgNoteKind.PayDateLate)
                ofKind = ofKind.Take(1);

            foreach (SgNote note in ofKind)
            {
                if (NoteText(data, table, note, notes, sdlDirect) is { Length: > 0 } text)
                    WorthKnowing.Add(text);
            }
        }

        if (_draft!.Lines.Any(l => l.Sg is { OvertimeHours: > 0m }) && notes.All(n => n.Kind != SgNoteKind.OvertimeOver72))
            WorthKnowing.Add("Overtime is under {0} hours for everyone.".TranslateFormat(Number(table.EmploymentAct.MonthlyOvertimeLimit)));
    }

    /// <summary>The Worth knowing sentence for one of the engine's notes, or empty when another note's sentence already says it.</summary>
    private string NoteText(CompanyData data, SgPayrollRateTable table, SgNote note, List<SgNote> notes, bool sdlDirect)
    {
        Employee? employee = data.Employees.FirstOrDefault(e => e.Id == note.EmployeeId);
        PayRunLine? line = _draft!.Lines.FirstOrDefault(l => l.EmployeeId == note.EmployeeId);
        string name = employee?.Name ?? line?.EmployeeName ?? string.Empty;
        bool she = employee?.Sg?.Sex == SgSex.Female;
        SgPayLine sg = line?.Sg ?? new SgPayLine();

        switch (note.Kind)
        {
            case SgNoteKind.NewAgeBand:
            {
                (string employer, string share) = BandPercents(table, sg);
                DateTime from = note.Date ?? sg.WageMonth;
                return (she ? "{0} turned {1} in {2}, so her CPF is {3} and {4} from {5}." : "{0} turned {1} in {2}, so his CPF is {3} and {4} from {5}.")
                    .TranslateFormat(name, Number(note.Amount), MonthName(from.AddMonths(-1)), employer, share, MonthName(from));
            }
            case SgNoteKind.AwCeilingReached:
            {
                bool aws = sg.Earnings.Where(e => e.Cpf == SgCpfWage.Additional).All(e => e.Role == SgItemRole.Aws);
                string sentence = (aws, she) switch
                {
                    (true, true) => "{0}: {1} of her {2} AWS gets CPF. That reaches this year's limit.",
                    (true, false) => "{0}: {1} of his {2} AWS gets CPF. That reaches this year's limit.",
                    (false, true) => "{0}: {1} of her {2} bonus gets CPF. That reaches this year's limit.",
                    _ => "{0}: {1} of his {2} bonus gets CPF. That reaches this year's limit.",
                };
                return sentence.TranslateFormat(name, Short(note.Amount), Short(sg.Aw));
            }
            case SgNoteKind.AwTopUp:
                return "CPF on earlier bonuses for {0}: {1}.".TranslateFormat(name, Short(note.Amount));
            case SgNoteKind.ExcessCpf:
                return "Too much CPF on {0}'s bonus: {1}. Claim it back from CPF Board.".TranslateFormat(name, Short(note.Amount));
            case SgNoteKind.PrYear:
            {
                (string employer, string share) = BandPercents(table, sg);
                string year = note.Amount == 1m ? "1st".Translate() : "2nd".Translate();
                string until = note.Date is { } end ? MonthYear(end) : string.Empty;
                return (she ? "{0} is in her {1} year as a permanent resident: {2} and {3} until {4}." : "{0} is in his {1} year as a permanent resident: {2} and {3} until {4}.")
                    .TranslateFormat(name, year, employer, share, until);
            }
            case SgNoteKind.NoCpfForeigner:
            {
                if (notes.FirstOrDefault(n => n.Kind == SgNoteKind.FundPaidDirect && n.EmployeeId == note.EmployeeId) is not { } fund)
                    return "{0} has no CPF: only citizens and permanent residents pay it.".TranslateFormat(name);
                (string fundName, string agency) = FundAndAgency(sg, fund);
                return (she ? "{0} has no CPF. Her {1} of {2} is paid to {3} directly." : "{0} has no CPF. His {1} of {2} is paid to {3} directly.")
                    .TranslateFormat(name, fundName, Short(fund.Amount), agency);
            }
            case SgNoteKind.FundPaidDirect:
            {
                // The no-CPF sentence already names a foreigner's fund.
                if (notes.Any(n => n.Kind == SgNoteKind.NoCpfForeigner && n.EmployeeId == note.EmployeeId))
                    return string.Empty;
                (string fundName, string agency) = FundAndAgency(sg, note);
                return "{0}'s {1} of {2} is paid to {3} directly.".TranslateFormat(name, fundName, Short(note.Amount), agency);
            }
            case SgNoteKind.HeldForTaxClearance:
                return (she ? "{0} is leaving: her pay is held for tax clearance (IR21)." : "{0} is leaving: his pay is held for tax clearance (IR21).").TranslateFormat(name);
            case SgNoteKind.DeductionOverLimit:
                return "{0}'s deductions of {1} are over the Employment Act's limits. Check them before you pay.".TranslateFormat(name, Short(note.Amount));
            case SgNoteKind.BonusAfterMonth:
                return "CPF counts a bonus in the month it's paid. Pay it by {0} or put it in next month's run.".TranslateFormat(DayMonthYear(note.Date ?? _draft.PeriodEnd));
            case SgNoteKind.PayDateLate:
                return "The pay date is more than {0} days after the month ends. The Employment Act asks for pay by {1}.".TranslateFormat(
                    Number(table.EmploymentAct.PayWithinDays), DayMonthYear(note.Date ?? _draft.PeriodEnd));
            case SgNoteKind.SdlRounded:
                return (sdlDirect
                        ? "SDL is {0}, so {1} to pay: the total is rounded down to the dollar."
                        : "SDL is {0}, so {1} to pay: CPF Board rounds the total down to the dollar.")
                    .TranslateFormat(Short(note.Amount), Short(SgSdl.Payable(note.Amount)));
            case SgNoteKind.SdlPaidDirect:
                return "Nobody has CPF this month, so pay SDL of {0} to the Skills and Workforce Development Agency by PayNow (UEN {1}, reference {2} {3}).".TranslateFormat(
                    Short(note.Amount), table.Sdl.PayNowUen, SetupOf(data).Uen, _draft.PeriodStart.ToString("MMyy", CultureInfo.InvariantCulture));
            case SgNoteKind.OvertimeOver72:
                return "{0} has {1} overtime hours this month, over the {2} the Employment Act allows.".TranslateFormat(
                    name, Number(note.Amount), Number(table.EmploymentAct.MonthlyOvertimeLimit));
            default:
                return string.Empty;
        }
    }

    private static (string Employer, string Employee) BandPercents(SgPayrollRateTable table, SgPayLine sg) =>
        table.Cpf.Tables.FirstOrDefault(t => t.Id == sg.CpfTable)?.Bands.FirstOrDefault(b => b.Label == sg.CpfBand) is { } band
            ? (Percent(band.Employer), Percent(band.Employee))
            : (string.Empty, string.Empty);

    private static (string Fund, string Agency) FundAndAgency(SgPayLine sg, SgNote note) =>
        sg.Statutory.FirstOrDefault(s => s.Code == note.Detail) is { } fund
            ? (fund.Name, fund.AgencyName)
            : (note.Detail?.ToUpperInvariant() ?? string.Empty, string.Empty);

    private void RefreshCanGoNext() => OnPropertyChanged(nameof(CanGoNext));

    /// <summary>Works the run out again once an employee or the setup is saved, since a date of birth or a UEN added there changes what blocks approving.</summary>
    public void EmployeeChanged()
    {
        if (!IsOpen || _draft == null || Step < 2)
            return;

        ApplyHours();
        if (Step == 3)
            BuildReview();
        RefreshCanGoNext();
    }

    #endregion

    #region Approving

    private void Approve()
    {
        if (_draft == null || Data is not { } data)
            return;

        PayRun run = _draft;
        List<(Employee Employee, DateTime? EndDate, bool Archived)> before = Snapshot(data, run);
        data.PayRuns.Add(run);
        List<Expense> expenses = _payroll.ApproveAndRecord(data, run);
        List<(Employee Employee, DateTime? EndDate, bool Archived)> after = Snapshot(data, run);
        _ = App.TelemetryManager?.TrackFeatureAsync(FeatureName.PayRunApproved, PayRunModalsViewModel.TelemetryRegionFor(PayrollRegion.Singapore));
        App.CompanyManager?.MarkAsChanged();

        // Undo takes the wage expenses with the run, and gives a leaver whose final pay this was their place on the payroll back.
        App.UndoRedoManager.RecordAction(new DelegateAction(
            "Approve pay run {0}".TranslateFormat(run.Id),
            () =>
            {
                data.PayRuns.RemoveRecord(run);
                PayrollService.RemoveWageExpenses(data, expenses);
                Apply(before);
                App.CompanyManager?.MarkAsChanged();
                App.SgPayrollHub?.RaiseChanged();
            },
            () =>
            {
                data.PayRuns.RestoreRecord(run);
                PayrollService.RestoreWageExpenses(data, expenses);
                Apply(after);
                App.CompanyManager?.MarkAsChanged();
                App.SgPayrollHub?.RaiseChanged();
            }));

        _draft = null;
        IsOpen = false;
        App.SgPayrollHub?.RaiseChanged();
    }

    private static List<(Employee Employee, DateTime? EndDate, bool Archived)> Snapshot(CompanyData data, PayRun run) =>
        [.. run.Lines.Select(l => data.Employees.FirstOrDefault(e => e.Id == l.EmployeeId)).OfType<Employee>().Select(e => (e, e.EndDate, e.IsArchived))];

    private static void Apply(List<(Employee Employee, DateTime? EndDate, bool Archived)> state)
    {
        foreach ((Employee employee, DateTime? endDate, bool archived) in state)
        {
            employee.EndDate = endDate;
            employee.IsArchived = archived;
        }
    }

    #endregion

    #region Wording

    private static string CantWorkOut(SgPayrollNotSupportedException ex) =>
        "Argo Books can't work out this pay run: {0}".TranslateFormat(ex.Message);

    // The edition names a band as a heading ("Above 60 to 65"); here it follows a comma, so it starts in lower case.
    private static string BandText(string? band) =>
        band == null ? string.Empty : (band.StartsWith("Above ", StringComparison.Ordinal) ? "above " + band["Above ".Length..] : band).Translate();

    private static string Amount(decimal amount) => MoneyFormat.Number(amount, Currency);

    private static string Dollars(decimal amount) => MoneyFormat.Format(amount, Currency, "S$", 2);

    /// <summary>S$ with cents only when there are any, as a sentence writes an amount: "S$6,000" and "S$63.55".</summary>
    private static string Short(decimal amount) => MoneyFormat.Format(amount, Currency, "S$", amount == decimal.Truncate(amount) ? 0 : 2);

    private static string Percent(decimal percent) => percent.ToString("0.##", CultureInfo.InvariantCulture) + "%";

    private static string Number(decimal value) => value.ToString("0.##", CultureInfo.InvariantCulture);

    private static decimal Cents(decimal amount) => Math.Round(amount, 2, MidpointRounding.AwayFromZero);

    private static string SgDate(DateTime date) => date.ToString("dd-MM-yyyy", CultureInfo.InvariantCulture);

    private static string ShortDate(DateTime date) => date.ToString("d MMM", CultureInfo.InvariantCulture);

    private static string MonthName(DateTime month) => month.ToString("MMMM", CultureInfo.InvariantCulture).Translate();

    private static string MonthYear(DateTime month) => $"{MonthName(month)} {month.Year}";

    private static string DayMonthYear(DateTime date) => $"{date.Day} {MonthName(date)} {date.Year}";

    private static string FirstName(string name) => name.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? name;

    private static DateTime MonthOf(DateTime date) => new(date.Year, date.Month, 1);

    #endregion
}
