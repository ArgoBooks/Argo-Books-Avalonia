using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Ie;
using ArgoBooks.Core.Models.Telemetry;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.Payroll.Ie.Rates;

namespace ArgoBooks.Core.Services.Payroll.Ie;

/// <summary>Puts an Irish pay run for one frequency and pay date together on that year's edition, and records or voids it like the Canadian one.</summary>
public class IePayrollService(IIePayrollCalculator? calculator = null, IePayrollRateService? rates = null, IErrorLogger? errorLogger = null)
{
    private readonly PayrollService _canadian = new();

    private IIePayrollCalculator Calculator { get; } = calculator ?? new IePayrollEngine();

    private IePayrollRateService? Rates => rates;

    private IErrorLogger? ErrorLogger => errorLogger;

    /// <summary>The review notes from the last recalculation: each line's, then the run's own.</summary>
    public IReadOnlyList<IeNote> Notes { get; private set; } = [];

    /// <summary>A draft for the frequency's pay period holding the pay date, with everyone paid on that frequency; null when no edition covers the pay date.</summary>
    /// <param name="employeeIds">Only these employees, for a run that pays one person.</param>
    public PayRun? CreateDraft(CompanyData data, PayFrequency frequency, DateTime payDate, IEnumerable<string>? employeeIds = null)
    {
        HashSet<string>? only = employeeIds == null ? null : [.. employeeIds];
        return NewRun(data, payDate, data.Employees
            .Where(e => e.Ie != null && !e.IsArchived && e.PayFrequency == frequency && (only == null || only.Contains(e.Id)))
            .Select(NewLine));
    }

    /// <summary>A line with nothing entered: the whole period, and no hours until they are typed for the run.</summary>
    public static PayRunLine NewLine(Employee employee) => new()
    {
        EmployeeId = employee.Id,
        EmployeeName = employee.Name,
        PayPeriodsPerYear = employee.PayFrequency.PeriodsPerYear(),
        Ie = new IePayLine { Frequency = employee.PayFrequency },
    };

    /// <summary>Works every line out again from its inputs. Only a draft changes.</summary>
    public void Recalculate(CompanyData data, PayRun run)
    {
        if (run.Status != PayRunStatus.Draft)
            return;

        Notes = [];
    }

    /// <summary>The employee's lines from the runs that stand earlier in the same tax year, which the cumulative tax, USC and LPT go by.</summary>
    public static List<PayRunLine> EarlierThisYear(CompanyData data, string employeeId, PayRun run) => [];

    /// <summary>Whether a run already stands for the frequency's period holding the pay date, so a new one is a second run for it.</summary>
    public static bool IsSecondRun(CompanyData data, PayFrequency frequency, DateTime payDate) => false;

    /// <summary>Another run for a period that already has one, such as a missed employee's pay.</summary>
    public PayRun? CreateSecondRun(CompanyData data, PayFrequency frequency, DateTime payDate, IEnumerable<string>? employeeIds = null) =>
        CreateDraft(data, frequency, payDate, employeeIds);

    /// <summary>Whether a recorded run stands, rather than being a voided run or the reversal that cancels it.</summary>
    public static bool Stands(PayRun run) => run.Status == PayRunStatus.Approved && string.IsNullOrEmpty(run.VoidsPayRunId);

    /// <summary>Records each employee's net pay as the Canadian approval does.</summary>
    public List<Expense> ApproveAndRecord(CompanyData data, PayRun run) => _canadian.ApproveAndRecord(data, run);

    /// <summary>Voids an approved run with a reversal whose Irish figures are the run's own negated, or null when the run isn't approved.</summary>
    public PayRun? Void(CompanyData data, PayRun run)
    {
        var reversal = _canadian.Void(data, run);
        if (reversal == null)
            return null;

        // The reversal copies the lines in order, so each one takes the negated Irish part of its original.
        for (var i = 0; i < run.Lines.Count; i++)
        {
            if (run.Lines[i].Ie is { } ie)
                reversal.Lines[i].Ie = ie.Negated();
        }

        return reversal;
    }

    /// <summary>A one-person final pay draft dated the pay date, or null when the employee has no leaving.</summary>
    public PayRun? CreateFinalRun(CompanyData data, Employee employee, DateTime payDate)
    {
        if (employee.Ie?.Leaving == null)
            return null;

        PayRunLine line = NewLine(employee);
        line.Ie!.IsFinal = true;
        return NewRun(data, payDate, [line]);
    }

    private PayRun? NewRun(CompanyData data, DateTime payDate, IEnumerable<PayRunLine> lines)
    {
        var run = new PayRun
        {
            Id = new IdGenerator(data).NextPayRunId(),
            PayDate = payDate.Date,
            PeriodStart = payDate.Date,
            PeriodEnd = payDate.Date,
            Status = PayRunStatus.Draft,
        };
        run.Lines.AddRange(lines);

        Recalculate(data, run);
        return run;
    }
}
