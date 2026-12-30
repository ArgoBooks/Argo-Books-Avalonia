using System.Collections.ObjectModel;
using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Za;
using ArgoBooks.Core.Models.Payroll.Za.Rates;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Payroll;
using ArgoBooks.Core.Services.Payroll.Za;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using ArgoBooks.Shared.Telemetry;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

public partial class ZaPayRunModalViewModel
{
    #region Step 3: review

    public ObservableCollection<string> WorthKnowing { get; } = [];

    public bool HasWorthKnowing => WorthKnowing.Count > 0;

    public ObservableCollection<ZaPayRunReviewEmployee> ReviewEmployees { get; } = [];

    [ObservableProperty]
    private string _totalNet = string.Empty;

    [ObservableProperty]
    private string _netNote = string.Empty;

    [ObservableProperty]
    private string _owedToSars = string.Empty;

    [ObservableProperty]
    private string _sarsNote = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasFunds))]
    private string _owedToFunds = string.Empty;

    [ObservableProperty]
    private string _fundsNote = string.Empty;

    public bool HasFunds => OwedToFunds.Length > 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasKept))]
    private string _keptFromPay = string.Empty;

    [ObservableProperty]
    private string _keptNote = string.Empty;

    public bool HasKept => KeptFromPay.Length > 0;

    [ObservableProperty]
    private string _totalCost = string.Empty;

    #endregion

    #region Step 2 to 3: the review

    private void ClearReview()
    {
        WorthKnowing.Clear();
        ReviewEmployees.Clear();
        OwedToFunds = string.Empty;
        KeptFromPay = string.Empty;
    }

    private void BuildReview()
    {
        ClearReview();
        if (_draft == null || Data is not { } data || EditionFor(_draft.PayDate) is not { } edition)
            return;

        foreach (PayRunLine line in _draft.Lines)
        {
            ReviewEmployees.Add(ReviewFor(line));
        }

        decimal eti;
        try
        {
            eti = ZaEtiOnRuns.AmountFor(data, _draft, EditionFor);
        }
        catch (ZaPayrollNotSupportedException)
        {
            eti = 0m;
        }

        AddWorthKnowing(data, edition, eti);

        ZaPayrollSetup setup = data.Settings.Company.ZaPayroll ?? new ZaPayrollSetup();
        DateTime month = MonthOf(_draft.PayDate);
        List<PayrollStatutoryLine> statutory = [.. _draft.Lines.SelectMany(l => l.Za?.Statutory ?? []).Where(s => s.Code != ZaStatutoryCodes.Eti)];
        decimal sars = statutory.Where(s => s.AgencyId == ZaStatutoryCodes.SarsAgency).Sum(s => s.Employee + s.Employer) + eti;
        ZaPayrollRateTable dueEdition = EditionFor(month.AddMonths(1).AddDays(edition.Due.MonthlyDay - 1)) ?? edition;

        TotalNet = Rand(_draft.Lines.Sum(l => l.NetPay));
        NetNote = "Paid to your employees on {0}".TranslateFormat(LongDate(_draft.PayDate));
        OwedToSars = Rand(sars);
        SarsNote = "With the EMP201 by {0}".TranslateFormat(DayAndMonth(ZaRemittances.DueDate(ZaStatutoryCodes.SarsAgency, month, setup, dueEdition)));

        List<PayrollStatutoryLine> funds = [.. statutory.Where(s => s.AgencyId.StartsWith(ZaStatutoryCodes.FundAgencyPrefix, StringComparison.Ordinal))];
        if (funds.Count > 0)
        {
            OwedToFunds = Rand(funds.Sum(s => s.Employee + s.Employer));
            List<(string Text, DateTime Due)> parts = [.. funds
                .GroupBy(s => s.Code)
                .OrderBy(g => Array.IndexOf(FundOrder, g.Key) is var i and >= 0 ? i : FundOrder.Length)
                .Select(g => ("{0} R{1}".TranslateFormat(FundKindName(g.Key), Amount(g.Sum(s => s.Employee + s.Employer))),
                    g.Select(s => ZaRemittances.DueDate(s.AgencyId, month, setup, dueEdition)).Min()))];
            FundsNote = parts.Select(p => p.Due).Distinct().Count() == 1
                ? "{0}, by {1}".TranslateFormat(string.Join(" · ", parts.Select(p => p.Text)), ShortDate(parts[0].Due))
                : string.Join(" · ", parts.Select(p => "{0} by {1}".TranslateFormat(p.Text, ShortDate(p.Due))));
        }

        List<ZaRecovery> recoveries = [.. _draft.Lines.SelectMany(l => l.Za?.Recoveries ?? []).Where(r => r.Amount != 0m)];
        if (recoveries.Count > 0)
        {
            KeptFromPay = Rand(recoveries.Sum(r => r.Amount));
            KeptNote = string.Join(" · ", recoveries.Select(r => r.Name.Translate()).Distinct());
        }

        TotalCost = Rand(_draft.TotalGross + statutory.Sum(s => s.Employer) + eti);
    }

    private static ZaPayRunReviewEmployee ReviewFor(PayRunLine line)
    {
        ZaPayLine za = line.Za ?? new ZaPayLine();
        var lines = new List<ZaPayRunReviewLine>();
        foreach (ZaPayItem item in za.Items.Where(i => i.InGross && i.Amount != 0m))
        {
            lines.Add(new ZaPayRunReviewLine(item.Name.Translate(), Amount(item.Amount)));
        }

        lines.Add(new ZaPayRunReviewLine("Gross".Translate(), Amount(line.GrossPay), IsTotal: true));
        foreach (PayrollStatutoryLine deduction in za.Statutory.Where(s => s.Employee != 0m))
        {
            lines.Add(new ZaPayRunReviewLine(deduction.Name.Translate(), Amount(-deduction.Employee)));
        }

        foreach (ZaRecovery recovery in za.Recoveries.Where(r => r.Amount != 0m))
        {
            lines.Add(new ZaPayRunReviewLine(recovery.Name.Translate(), Amount(-recovery.Amount)));
        }

        lines.Add(new ZaPayRunReviewLine("Net pay".Translate(), Amount(line.NetPay), IsNet: true));

        List<PayrollStatutoryLine> costs = [.. za.Statutory.Where(s => s.Employer != 0m && s.Code != ZaStatutoryCodes.Eti)];
        List<ZaPayItem> benefits = [.. za.Items.Where(i => !i.InGross && i.Amount != 0m && BenefitName(i.Kind) != null)];
        string taxedOn = za.Tax.Balance > 0m ? Amount(za.Tax.Balance) : string.Empty;
        return new ZaPayRunReviewEmployee
        {
            Name = line.EmployeeName,
            Gross = Amount(line.GrossPay),
            Net = "net {0}".TranslateFormat(Amount(line.NetPay)),
            Lines = lines,
            EmployerCost = costs.Count == 0
                ? string.Empty
                : "Your cost on top: {0}".TranslateFormat(string.Join(" · ", costs.Select(c => $"{c.Name.Translate()} {Amount(c.Employer)}"))),
            TaxNote = (benefits.Count > 0, taxedOn.Length > 0) switch
            {
                (true, true) => "Taxable benefits: {0}. Tax worked on R{1}.".TranslateFormat(
                    string.Join(" · ", benefits.Select(b => $"{BenefitName(b.Kind)} {Amount(b.Amount)}")), taxedOn),
                (true, false) => "Taxable benefits: {0}.".TranslateFormat(string.Join(" · ", benefits.Select(b => $"{BenefitName(b.Kind)} {Amount(b.Amount)}"))),
                (false, true) => "Tax worked on R{0}.".TranslateFormat(taxedOn),
                _ => string.Empty,
            },
        };
    }

    private static string? BenefitName(ZaPayItemKind kind) => kind switch
    {
        ZaPayItemKind.PensionBenefit => "pension".Translate(),
        ZaPayItemKind.ProvidentBenefit => "provident".Translate(),
        ZaPayItemKind.AnnuityBenefit => "retirement annuity".Translate(),
        ZaPayItemKind.MedicalBenefit => "medical aid".Translate(),
        ZaPayItemKind.LoanBenefit => "staff loan".Translate(),
        ZaPayItemKind.CarBenefit => "company car".Translate(),
        _ => null,
    };

    private static readonly string[] FundOrder = [ZaStatutoryCodes.Pension, ZaStatutoryCodes.Provident, ZaStatutoryCodes.Annuity, ZaStatutoryCodes.Medical, ZaStatutoryCodes.Union];

    private static string FundKindName(string code) => code switch
    {
        ZaStatutoryCodes.Pension => "Pension".Translate(),
        ZaStatutoryCodes.Provident => "Provident".Translate(),
        ZaStatutoryCodes.Annuity => "Retirement annuity".Translate(),
        ZaStatutoryCodes.Medical => "Medical aid".Translate(),
        _ => "Union or council".Translate(),
    };

    #endregion

    #region Worth knowing

    private void AddWorthKnowing(CompanyData data, ZaPayrollRateTable edition, decimal eti)
    {
        List<(PayRunLine Line, ZaPayNote Note)> notes = [.. _draft!.Lines.SelectMany(l => ZaPayrollService.NotesFor(l).Select(n => (l, n)))];

        foreach (string carried in notes.Where(n => n.Note.Format == ZaPayNotes.CarriedForward).Select(n => Text(n.Note)).Distinct())
        {
            WorthKnowing.Add(carried);
        }

        List<ZaEtiEmployeeLine> etiMonth = EtiMonth(data, _draft.Lines);
        decimal payCap = EtiPayCap(edition);
        var people = new List<(int Group, int Order, string Text)>();
        for (int i = 0; i < _draft.Lines.Count; i++)
        {
            PayRunLine line = _draft.Lines[i];
            Employee? employee = data.Employees.FirstOrDefault(e => e.Id == line.EmployeeId);
            string? tooHigh = etiMonth.Any(e => e.Employee.Id == line.EmployeeId && e.Result.Reason == ZaEtiReasons.PayTooHigh) && employee != null
                ? TooHighForEti(employee, payCap)
                : null;
            bool joined = false;
            foreach ((PayRunLine _, ZaPayNote note) in notes.Where(n => n.Line == line))
            {
                int group = NoteGroup(note.Format);
                if (group < 0)
                    continue;

                string text = Text(note);
                if (group == 1 && tooHigh != null && !joined)
                {
                    text = $"{text} {tooHigh}";
                    joined = true;
                }

                people.Add((group, i, text));
            }

            if (tooHigh != null && !joined && employee != null)
                people.Add((1, i, TooHighForEtiAlone(employee, payCap)));
        }

        foreach ((int _, int _, string text) in people.OrderBy(p => p.Group).ThenBy(p => p.Order))
        {
            WorthKnowing.Add(text);
        }

        if (ZaPayNotes.UifCeilingForRun(notes.Select(n => n.Note)) is { } uif)
            WorthKnowing.Add(Text(uif));

        AddEtiNote(data, edition, eti, etiMonth);

        if (!notes.Any(n => n.Note.Format is ZaPayNotes.BelowNationalMinimum or ZaPayNotes.BelowPublicWorksMinimum or ZaPayNotes.BelowOwnMinimum)
            && edition.MinimumWage.National.Count > 0)
        {
            WorthKnowing.Add("Everyone is paid at least the R{0} national minimum wage.".TranslateFormat(Amount(edition.MinimumWage.National.At(_draft.PeriodEnd))));
        }
    }

    // Sentences about one person are grouped by kind so news of the same kind reads together, with minimum wage breaches last.
    private static int NoteGroup(string format) => format switch
    {
        ZaPayNotes.BonusHer or ZaPayNotes.BonusHis or ZaPayNotes.BonusTheir => 0,
        ZaPayNotes.OvertimeHer or ZaPayNotes.OvertimeHis or ZaPayNotes.OvertimeTheir
            or ZaPayNotes.OneOvertimeHourHer or ZaPayNotes.OneOvertimeHourHis or ZaPayNotes.OneOvertimeHourTheir => 1,
        ZaPayNotes.InterestFreeLoanHer or ZaPayNotes.InterestFreeLoanHis or ZaPayNotes.InterestFreeLoanTheir
            or ZaPayNotes.LowInterestLoanHer or ZaPayNotes.LowInterestLoanHis or ZaPayNotes.LowInterestLoanTheir => 2,
        ZaPayNotes.FinalPeriodMore or ZaPayNotes.FinalPeriodLess => 3,
        ZaPayNotes.LateTablesRefund or ZaPayNotes.LateTablesPartRefund or ZaPayNotes.LateTablesMore => 4,
        ZaPayNotes.UnderUifHours => 5,
        ZaPayNotes.BelowNationalMinimum or ZaPayNotes.BelowPublicWorksMinimum or ZaPayNotes.BelowOwnMinimum => 9,
        ZaPayNotes.UifCeilingOne or ZaPayNotes.UifCeiling or ZaPayNotes.CarriedForward => -1,
        _ => 6,
    };

    private static string Text(ZaPayNote note) => note.Format.TranslateFormat([.. note.Args]);

    /// <summary>Each employee's ETI for the pay date's month with this run's lines counted, or none when the month has no ETI rates.</summary>
    private List<ZaEtiEmployeeLine> EtiMonth(CompanyData data, IReadOnlyList<PayRunLine>? lines)
    {
        try
        {
            return [.. ZaEti.ForCompanyMonth(data, MonthOf(_draft!.PayDate), EditionFor, lines)];
        }
        catch (ZaPayrollNotSupportedException)
        {
            return [];
        }
    }

    /// <summary>The pay from which the incentive is nothing: the start of the ETI table's open-ended band.</summary>
    private decimal EtiPayCap(ZaPayrollRateTable edition)
    {
        try
        {
            return edition.Eti.TableAt(_draft!.PayDate).Bands.FirstOrDefault(b => b.To == null)?.From ?? 7_500m;
        }
        catch (InvalidOperationException)
        {
            return 7_500m;
        }
    }

    private static string TooHighForEti(Employee employee, decimal cap) => Pronoun(employee,
        "Her pay is R{0} or more this month, so no Employment Tax Incentive for her and the month doesn't count.",
        "His pay is R{0} or more this month, so no Employment Tax Incentive for him and the month doesn't count.",
        "Their pay is R{0} or more this month, so no Employment Tax Incentive for them and the month doesn't count.").TranslateFormat(WholeRand(cap));

    private static string TooHighForEtiAlone(Employee employee, decimal cap) => Pronoun(employee,
        "{0}: her pay is R{1} or more this month, so no Employment Tax Incentive for her and the month doesn't count.",
        "{0}: his pay is R{1} or more this month, so no Employment Tax Incentive for him and the month doesn't count.",
        "{0}: their pay is R{1} or more this month, so no Employment Tax Incentive for them and the month doesn't count.").TranslateFormat(employee.Name, WholeRand(cap));

    /// <summary>What the run's ETI line does to what is paid to SARS: the incentive claimed with who earned it this month, or what it gives back and why.</summary>
    private void AddEtiNote(CompanyData data, ZaPayrollRateTable edition, decimal eti, List<ZaEtiEmployeeLine> after)
    {
        if (eti < 0m)
        {
            List<string> earned = [.. after.Where(e => e.Result.Amount > 0m).Select(e => "{0} R{1}".TranslateFormat(e.Employee.Name, Amount(e.Result.Amount)))];
            WorthKnowing.Add(earned.Count > 0
                ? "Employment Tax Incentive: R{0} off what you pay SARS ({1} so far this month).".TranslateFormat(Amount(-eti), string.Join(", ", earned))
                : "Employment Tax Incentive: R{0} off what you pay SARS.".TranslateFormat(Amount(-eti)));
            return;
        }

        if (eti <= 0m)
            return;

        List<ZaEtiEmployeeLine> before = EtiMonth(data, null);
        List<ZaEtiEmployeeLine> fell = [.. after.Where(a => a.Result.Amount < (before.FirstOrDefault(b => b.Employee.Id == a.Employee.Id)?.Result.Amount ?? 0m))];
        if (fell.Count == 1)
        {
            ZaEtiEmployeeLine person = fell[0];
            decimal from = BandStart(edition, person.Remuneration);
            if (from > 0m)
            {
                WorthKnowing.Add("{0}'s {1} pay went past R{2}, so R{3} less Employment Tax Incentive this month.".TranslateFormat(
                    person.Employee.Name, MonthName(_draft!.PayDate), WholeRand(from), Amount(eti)));
                return;
            }
        }

        WorthKnowing.Add("This pay run gives back R{0} of Employment Tax Incentive claimed earlier this month.".TranslateFormat(Amount(eti)));
    }

    private decimal BandStart(ZaPayrollRateTable edition, decimal remuneration)
    {
        try
        {
            return edition.Eti.TableAt(_draft!.PayDate).BandFor(remuneration).From;
        }
        catch (InvalidOperationException)
        {
            return 0m;
        }
    }

    /// <summary>The sentence for the employee's pronoun, which a valid SA ID number gives in its seventh to tenth digits: under 5000 is a woman.</summary>
    private static string Pronoun(Employee employee, string her, string his, string their)
    {
        string id = employee.Za?.IdNumber?.Trim() ?? string.Empty;
        if (employee.Za?.Identity != ZaIdentityKind.SaId || !ZaIdNumbers.IsValidIdNumber(id))
            return their;

        return id[6] < '5' ? her : his;
    }

    private static string WholeRand(decimal amount) => amount.ToString("#,##0", CultureInfo.InvariantCulture);

    #endregion

    #region Approving

    [RelayCommand(CanExecute = nameof(CanApprove))]
    private void Approve()
    {
        if (_draft == null || Data is not { } data)
            return;

        PayRun run = _draft;
        List<Expense> expenses;
        try
        {
            expenses = [.. _payroll.ApproveAndRecord(data, run)];
        }
        catch (ZaPayrollNotSupportedException ex)
        {
            EntriesError = Refused(ex);
            return;
        }

        _ = App.TelemetryManager?.TrackFeatureAsync(FeatureName.PayRunApproved, PayRunModalsViewModel.TelemetryRegionFor(PayrollRegion.SouthAfrica));
        App.CompanyManager?.MarkAsChanged();

        // Undo takes the wage expenses with the run, or the wages would stay in the books without it.
        App.UndoRedoManager.RecordAction(new DelegateAction(
            "Approve pay run {0}".TranslateFormat(run.Id),
            () =>
            {
                data.PayRuns.RemoveRecord(run);
                Core.Services.PayrollService.RemoveWageExpenses(data, expenses);
                App.CompanyManager?.MarkAsChanged();
                Approved?.Invoke(this, EventArgs.Empty);
            },
            () =>
            {
                data.PayRuns.RestoreRecord(run);
                Core.Services.PayrollService.RestoreWageExpenses(data, expenses);
                App.CompanyManager?.MarkAsChanged();
                Approved?.Invoke(this, EventArgs.Empty);
            }));

        _draft = null;
        IsOpen = false;
        Approved?.Invoke(this, EventArgs.Empty);
    }

    #endregion
}
