namespace ArgoBooks.Core.Models.Payroll.India;

/// <summary>One earning or deduction on a payslip, with this month's amount and the tax year's so far.</summary>
public sealed record IndiaPayslipLine(string Name, decimal ThisMonth, decimal YearToDate, decimal? MonthlyRate = null);

/// <summary>Something the employer pays on top of the employee's pay, such as their share of PF, printed so the employee can see it.</summary>
public sealed record IndiaEmployerCost(string Name, decimal Amount);

/// <summary>Everything an Indian payslip (Form V) prints, taken from the pay run's stored figures so a reprint matches the original.</summary>
public sealed class IndiaPayslip
{
    public required string CompanyName { get; init; }

    public IReadOnlyList<string> CompanyAddress { get; init; } = [];

    public required DateTime PeriodStart { get; init; }

    public required DateTime PeriodEnd { get; init; }

    public required DateTime PayDate { get; init; }

    public required string EmployeeName { get; init; }

    public string Designation { get; init; } = "";

    public string FatherOrSpouseName { get; init; } = "";

    public DateTime? DateJoined { get; init; }

    public string Uan { get; init; } = "";

    public string EsiNumber { get; init; } = "";

    public string Pan { get; init; } = "";

    /// <summary>The bank and the last four digits of the account, such as "HDFC Bank ···4521".</summary>
    public string BankAccount { get; init; } = "";

    public int DaysInMonth { get; init; }

    public decimal DaysPaid { get; init; }

    public decimal DaysWithoutPay { get; init; }

    public decimal OvertimeHours { get; init; }

    public IReadOnlyList<IndiaPayslipLine> Earnings { get; init; } = [];

    public IReadOnlyList<IndiaPayslipLine> Deductions { get; init; } = [];

    public IReadOnlyList<IndiaEmployerCost> EmployerCosts { get; init; } = [];

    /// <summary>The tax year, such as "2026-27".</summary>
    public string TaxYear { get; init; } = "";

    public bool NewTaxRegime { get; init; } = true;

    /// <summary>The income tax expected for the whole tax year, or null for someone with no tax to take.</summary>
    public decimal? TaxForYear { get; init; }

    public decimal TaxTakenSoFar { get; init; }

    /// <summary>The payroll rates the figures were worked out with, such as "IN-2026-27".</summary>
    public string RateEdition { get; init; } = "";

    public decimal GrossPay => Earnings.Sum(e => e.ThisMonth);

    public decimal TotalDeductions => Deductions.Sum(d => d.ThisMonth);

    public decimal NetPay => GrossPay - TotalDeductions;
}
