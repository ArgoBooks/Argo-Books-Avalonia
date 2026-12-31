using ArgoBooks.Core.Models.Payroll.Ie;
using ArgoBooks.Core.Models.Payroll.Ie.Rates;

namespace ArgoBooks.Core.Services.Payroll.Ie;

/// <summary>What one pay's MyFutureFund contributions are worked out from.</summary>
/// <param name="Aepn">The employee's entry on the latest AEPN; null when the employee isn't on it.</param>
/// <param name="PayDate">The pay date reported to Revenue, which enrolment counts from.</param>
/// <param name="GrossPay">This pay's gross pay, notional pay included, as the payroll submission reports it.</param>
public sealed record IeMffInput(IeAepnEntry? Aepn, DateTime PayDate, decimal GrossPay, IeMyFutureFundRates Rates)
{
    /// <summary>This employment's gross pay earlier in the calendar year, the figure from before Argo Books included, which the 80,000 cap goes by.</summary>
    public decimal GrossEarlierThisYear { get; init; }

    /// <summary>The employee's last pay, which carries the exit date.</summary>
    public bool IsFinal { get; init; }

    /// <summary>The employee's last day, sent as the exit date on the final pay.</summary>
    public DateTime? LastDay { get; init; }

    /// <summary>This employment's recorded lines, oldest first and voids included, for a shortfall sent with INPA that this pay takes back.</summary>
    public IReadOnlyList<IePayLine> EarlierLines { get; init; } = [];
}

/// <summary>An earlier pay whose employee contribution was short, sent with INPA, and what of it is still to take.</summary>
public sealed record IeMffLink(int TaxYear, string PayrollRunReference, string? LineItemId, decimal Outstanding);

/// <summary>One pay's MyFutureFund contributions before net pay is known.</summary>
/// <param name="Contributes">The employee is enrolled at a rate above nil, the pay has gross pay and the year's earlier gross pay is under the cap.</param>
/// <param name="GrossThisYear">This employment's gross pay this calendar year with this pay, for the cap.</param>
/// <param name="OverCap">The year's earlier gross pay has reached the cap, so nothing more is taken this year.</param>
/// <param name="Employee">The employee's contribution on this pay's gross, before any shortfall taken back.</param>
public sealed record IeMffContribution(bool Contributes, decimal Gross, decimal GrossThisYear, bool OverCap, decimal EmployeeRate, decimal EmployerRate, decimal Employee, decimal Employer)
{
    public string AepnNumber { get; init; } = string.Empty;

    public DateTime? AepnDownloadedAt { get; init; }

    /// <summary>The exit date the final pay's line carries.</summary>
    public DateTime? ExitDate { get; init; }

    /// <summary>The earlier INPA shortfall this pay takes back with PAADJ; null when there is none.</summary>
    public IeMffLink? Recovering { get; init; }

    public decimal Recovery => Recovering?.Outstanding ?? 0m;

    /// <summary>What net pay is asked to cover: this pay's contribution and the earlier shortfall.</summary>
    public decimal EmployeeDue => Employee + Recovery;

    /// <summary>The line for the contribution file once net pay says how much of the employee's share it covered; null when nothing is contributed.</summary>
    public IeMffLine? ToLine(decimal employeeTaken)
    {
        if (!Contributes)
            return null;

        decimal taken = Math.Clamp(employeeTaken, 0m, EmployeeDue);
        var line = new IeMffLine
        {
            AepnNumber = AepnNumber,
            AepnDownloadedAt = AepnDownloadedAt,
            EmployeeRate = EmployeeRate,
            EmployerRate = EmployerRate,
            Gross = Gross,
            Employee = taken,
            Employer = Employer,
            ExitDate = ExitDate,
        };

        if (taken < Employee)
        {
            line.Shortfall = Employee - taken;
            line.ReasonCode = IeMyFutureFund.InsufficientNetPay;
        }
        else if (taken > Employee && Recovering is { } link)
        {
            line.ReasonCode = IeMyFutureFund.PayAdjustment;
            line.LinkTaxYear = link.TaxYear;
            line.LinkPayrollRunReference = link.PayrollRunReference;
            line.LinkLineItemId = link.LineItemId;
        }

        return line;
    }
}

/// <summary>MyFutureFund auto-enrolment contributions: the AEPN's rates on gross pay, the 80,000 cap, the exit date and shortfalls taken back.</summary>
public static class IeMyFutureFund
{
    /// <summary>NAERSA's pay reason for an employee contribution net pay couldn't cover.</summary>
    public const string InsufficientNetPay = "INPA";

    /// <summary>NAERSA's pay reason for a later contribution that takes back an INPA shortfall.</summary>
    public const string PayAdjustment = "PAADJ";

    /// <summary>NAERSA's pay reason for taking away an exit date sent in error.</summary>
    public const string RemoveExitDate = "ROEED";

    public static IeMffContribution Calculate(IeMffInput input)
    {
        IeAepnEntry? aepn = input.Aepn;
        decimal grossThisYear = input.GrossEarlierThisYear + input.GrossPay;
        bool overCap = input.GrossEarlierThisYear >= input.Rates.EarningsCap;
        decimal employeeRate = aepn?.EmployeeRate ?? 0m;
        decimal employerRate = aepn?.EmployerRate ?? 0m;
        bool contributes = IsEnrolled(aepn, input.PayDate) && input.GrossPay > 0m && !overCap;

        if (!contributes)
            return new IeMffContribution(false, input.GrossPay, grossThisYear, overCap, employeeRate, employerRate, 0m, 0m);

        return new IeMffContribution(true, input.GrossPay, grossThisYear, false, employeeRate, employerRate,
            Share(input.GrossPay, employeeRate), Share(input.GrossPay, employerRate))
        {
            AepnNumber = aepn!.AepnNumber,
            AepnDownloadedAt = aepn.DownloadedAt,
            ExitDate = input.IsFinal ? input.LastDay?.Date : null,
            Recovering = Outstanding(input.EarlierLines).FirstOrDefault(),
        };
    }

    /// <summary>On the AEPN from the first pay date on or after the enrolment date, at a rate above nil; NAERSA says a nil rate means no contribution.</summary>
    public static bool IsEnrolled(IeAepnEntry? aepn, DateTime payDate) =>
        aepn != null
        && (aepn.EnrolmentDate is not { } enrolled || enrolled.Date <= payDate.Date)
        && (aepn.EmployeeRate > 0m || aepn.EmployerRate > 0m);

    /// <summary>A rate in percent of gross pay, rounded half up to the cent.</summary>
    public static decimal Share(decimal gross, decimal ratePercent) => Math.Round(gross * ratePercent / 100m, 2, MidpointRounding.AwayFromZero);

    /// <summary>The State's top-up on the gross pay, which NAERSA pays itself; for help text only.</summary>
    public static decimal StateTopUp(decimal gross, IeMyFutureFundRates rates) => Share(gross, rates.StatePercent);

    /// <summary>This employment's gross pay in the calendar year before this pay: the recorded lines of that year and the figure from before Argo Books.</summary>
    public static decimal GrossEarlierThisYear(IEnumerable<IePayLine> earlierThisYear, IeEarlierThisYear? beforeArgoBooks) =>
        earlierThisYear.Sum(l => l.GrossPay) + (beforeArgoBooks?.MyFutureFundGross ?? 0m);

    /// <summary>Earlier INPA shortfalls not yet taken back with PAADJ, oldest first.</summary>
    public static IReadOnlyList<IeMffLink> Outstanding(IEnumerable<IePayLine> lines)
    {
        var order = new List<(int TaxYear, string Reference, string? LineItemId)>();
        var owed = new Dictionary<(int, string, string?), decimal>();
        foreach (IePayLine line in lines)
        {
            if (line.MyFutureFund is not { } mff)
                continue;
            if (mff.ReasonCode == InsufficientNetPay)
            {
                var key = (line.TaxYear, line.PayrollRunReference, line.MffLineItemId);
                if (!owed.ContainsKey(key))
                    order.Add(key);
                owed[key] = owed.GetValueOrDefault(key) + mff.Shortfall;
            }
            else if (mff.ReasonCode == PayAdjustment && mff.LinkTaxYear is { } year)
            {
                var key = (year, mff.LinkPayrollRunReference ?? string.Empty, mff.LinkLineItemId);
                owed[key] = owed.GetValueOrDefault(key) - (mff.Employee - Share(mff.Gross, mff.EmployeeRate));
            }
        }

        return [.. order.Where(k => owed[k] > 0m).Select(k => new IeMffLink(k.TaxYear, k.Reference, k.LineItemId, owed[k]))];
    }
}
