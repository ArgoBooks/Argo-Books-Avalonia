using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;

namespace ArgoBooks.Core.Services.Payroll;

/// <summary>
/// Builds a year's RL-1 return from the pay runs already recorded.
///
/// Mirrors <see cref="T4Service"/> deliberately, including its refusal to store anything: the
/// RL-1 restates frozen pay runs, so it is assembled on demand and comes out identical every
/// time.
///
/// The one structural difference is who it covers. A T4 is filed for every employee; an RL-1 is
/// filed only for Quebec employees, so a mixed employer's two returns list different people and
/// their totals are supposed to disagree.
/// </summary>
public class Rl1Service(PayrollRateService? rates = null)
{
    private readonly PayrollRateService _rates = rates ?? new PayrollRateService();

    /// <summary>
    /// Assembles the return. Quebec employees only. Drafts are excluded here and refused
    /// outright by <see cref="Validate"/>, for the same reason as the T4.
    /// </summary>
    public Rl1Return Build(CompanyData data, int taxYear)
    {
        ArgumentNullException.ThrowIfNull(data);

        var company = data.Settings.Company;

        var rl1 = new Rl1Return
        {
            TaxYear = taxYear,
            QuebecIdentificationNumber = company.QuebecIdentificationNumber ?? string.Empty,
            EmployerName = company.Name,
            EmployerAddress = new Models.Common.Address
            {
                Street = company.Address ?? string.Empty,
                City = company.City ?? string.Empty,
                State = company.ProvinceState ?? string.Empty,
                Country = string.IsNullOrWhiteSpace(company.Country) ? "CAN" : company.Country,
                ZipCode = company.PostalCode ?? string.Empty,
            },
        };

        EarningsCeilings ceilings = EarningsCeilings.For(_rates, taxYear);

        // Everything except drafts, so a voided run and its reversal both count and cancel to
        // zero. Matches the T4 and the year-to-date figures.
        var lines = data.PayRuns
            .Where(r => r.Status != PayRunStatus.Draft && r.PayDate.Year == taxYear)
            .SelectMany(r => r.Lines)
            .ToList();

        PayrollRateTable? table = _rates.GetForDate(new DateTime(taxYear, 12, 31));

        var employeeIds = lines.Select(l => l.EmployeeId)
            .Concat(data.Employees.Where(e => EarlierFor(e, taxYear) != null).Select(e => e.Id))
            .Distinct();

        foreach (string employeeId in employeeIds)
        {
            Employee? employee = data.Employees.FirstOrDefault(e => e.Id == employeeId);
            if (employee == null)
            {
                continue;
            }

            // The Quebec part of the year only, read off each line rather than from where the employee works now, since somebody may have moved.
            List<PayRunLine> quebecLines = lines.Where(l => l.EmployeeId == employeeId && IsQuebec(l, employee)).ToList();
            EarlierThisYear? earlier = EarlierFor(employee, taxYear);
            if (quebecLines.Count == 0 && earlier == null)
            {
                continue;
            }

            Rl1Slip slip = BuildSlip(employee, quebecLines, ceilings, earlier, table);

            // A slip whose every figure nets to zero is one whose runs were all voided. There
            // is nothing to report.
            if (slip.EmploymentIncome > 0 || slip.QuebecIncomeTax > 0)
            {
                rl1.Slips.Add(slip);
            }
        }

        rl1.Slips.Sort((a, b) => string.Compare(a.Surname, b.Surname, StringComparison.CurrentCultureIgnoreCase));
        return rl1;
    }

    /// <summary>True when this employer has anyone to file an RL-1 for at all.</summary>
    public static bool HasQuebecEmployees(CompanyData data, int taxYear)
    {
        ArgumentNullException.ThrowIfNull(data);

        return data.Employees.Any(e => EarlierFor(e, taxYear) != null)
               || data.PayRuns.Any(r => r.Status != PayRunStatus.Draft
                                     && r.PayDate.Year == taxYear
                                     && r.Lines.Any(l => data.Employees.FirstOrDefault(e => e.Id == l.EmployeeId)
                                                             is { } employee
                                                         && IsQuebec(l, employee)));
    }

    /// <summary>Earlier pay belongs on the RL-1 only for an employee who works in Quebec, since it records no province.</summary>
    private static EarlierThisYear? EarlierFor(Employee employee, int taxYear) =>
        T4Service.HasEarlier(employee, taxYear) && CraFormat.IsQuebec(employee.Province) ? employee.EarlierThisYear : null;

    private static bool IsQuebec(PayRunLine line, Employee employee) =>
        CraFormat.IsQuebec(T4Service.ProvinceOf(line, employee));

    private static Rl1Slip BuildSlip(Employee employee, List<PayRunLine> lines, EarningsCeilings ceilings,
                                   EarlierThisYear? earlier, PayrollRateTable? table)
    {
        (string surname, string given) = SplitName(employee.Name);

        decimal gross = lines.Sum(l => l.GrossPay) + (earlier?.GrossPay ?? 0m);
        decimal qpip = lines.Sum(l => l.QpipEmployee) + (earlier?.Qpip ?? 0m);
        (decimal earlierQpp, decimal earlierQpp2, _, decimal earlierQpip) =
            earlier == null ? default : T4Service.EarlierEmployerShare(earlier, table, quebec: true);

        return new Rl1Slip
        {
            EmployeeId = employee.Id,
            Surname = surname,
            GivenName = given,
            Sin = employee.Sin,
            EmployeeNumber = employee.EmployeeNumber,
            Address = employee.Address,
            EmploymentIncome = gross,

            // The pay run stores Quebec's pension contributions in the CPP fields, because they are the same column in the same run and only their destination differs.
            QppContribution = lines.Sum(l => l.CppEmployee) + (earlier?.Cpp ?? 0m),
            AdditionalQppContribution = lines.Sum(l => l.Cpp2Employee) + (earlier?.Cpp2 ?? 0m),

            EiPremium = lines.Sum(l => l.EiEmployee) + (earlier?.Ei ?? 0m),

            // Box E is the Quebec tax alone, because the federal half is remitted to CRA and reported on the T4.
            QuebecIncomeTax = lines.Sum(l => l.ProvincialTax) + (earlier?.ProvincialTax ?? 0m),

            // Capped at the year's ceilings, as the T4's boxes 24 and 26 are, since somebody earning above one stopped contributing part way through.
            QppPensionableSalary = lines.All(l => T4Service.WasCppExempt(l, employee))
                                   && (earlier == null || (earlier.Cpp == 0m && earlier.PensionableEarnings == 0m))
                ? 0m
                : ceilings.CapPensionable(lines.Where(l => !l.CppExempt).Sum(l => l.GrossPay) + (earlier?.PensionableEarnings ?? 0m)),
            QpipPremium = qpip,

            // Revenu Quebec is explicit that box I takes "0" when there is none rather than being left blank, so the figure is always set even when it is nil.
            QpipEligibleSalary = qpip > 0 ? ceilings.CapQpip(gross) : 0m,

            EmployerQpp = lines.Sum(l => l.CppEmployer) + earlierQpp,
            EmployerQpp2 = lines.Sum(l => l.Cpp2Employer) + earlierQpp2,
            EmployerQpip = lines.Sum(l => l.QpipEmployer) + earlierQpip,
            EmployerHsf = lines.Sum(l => l.HsfEmployer),
        };
    }

    /// <summary>
    /// Everything that would make Revenu Quebec reject the filing, or make it wrong. Returned
    /// as messages rather than thrown, so the year end screen can show them all at once.
    /// </summary>
    public static List<string> Validate(CompanyData data, Rl1Return rl1)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(rl1);

        var problems = new List<string>();

        int drafts = data.PayRuns.Count(r => r.Status == PayRunStatus.Draft && r.PayDate.Year == rl1.TaxYear);
        if (drafts > 0)
        {
            problems.Add($"{drafts} pay run(s) in {rl1.TaxYear} are still drafts. Approve or delete them before filing.");
        }

        // Approved runs stay as they were approved, so one approved before Argo Books worked out the fund is pointed out rather than changed.
        int withoutFund = data.PayRuns.Count(r => r.Status == PayRunStatus.Approved && r.PayDate.Year == rl1.TaxYear
            && r.Lines.Any(l => l.GrossPay > 0 && l.HsfEmployer == 0
                                && data.Employees.FirstOrDefault(e => e.Id == l.EmployeeId) is { } employee && IsQuebec(l, employee)));
        if (withoutFund > 0)
        {
            problems.Add($"{withoutFund} pay run(s) in {rl1.TaxYear} have no health services fund contribution, because they were approved "
                         + "before Argo Books worked it out. The total leaves it out, so add it before comparing.");
        }

        if (!IsQuebecIdentificationNumber(rl1.QuebecIdentificationNumber))
        {
            problems.Add("The Revenu Quebec identification number is missing or not in the form 1234567890RS0001. "
                         + "It is on your Revenu Quebec statement and is not the same as your CRA payroll account number.");
        }

        if (string.IsNullOrWhiteSpace(rl1.EmployerName))
        {
            problems.Add("The company name is required on the RL-1 Summary.");
        }

        foreach (Rl1Slip slip in rl1.Slips)
        {
            string who = string.IsNullOrWhiteSpace(slip.Surname) ? slip.EmployeeId : slip.Surname;

            if (new string(slip.Sin.Where(char.IsAsciiDigit).ToArray()).Length != 9)
            {
                problems.Add($"{who} has no social insurance number, which is required on the RL-1.");
            }

            // Required, unlike the T4, where the whole address block is optional.
            if (string.IsNullOrWhiteSpace(slip.Address.City))
            {
                problems.Add($"{who} has no address. Revenu Quebec requires one on every RL-1 slip.");
            }
        }

        if (rl1.Slips.Count == 0)
        {
            problems.Add($"There are no approved pay runs for Quebec employees in {rl1.TaxYear}, so there is nothing to file.");
        }

        return problems;
    }

    /// <summary>
    /// What these PDFs are, which is not a filable RL-1.
    ///
    /// Revenu Quebec accepts three routes and this app is none of them: its own online service,
    /// software it has authorized, or software the employer developed that meets its
    /// requirements. A paper slip prepared by software is only accepted when it carries an
    /// authorization number, two letters and seven digits like FS9999999, which Revenu Quebec
    /// issues to a developer per taxation year after certifying the software, plus a
    /// two-dimensional barcode on copy 1. Argo Books holds neither.
    ///
    /// "The RL slip does not have an authorization number" is the first entry on Revenu Quebec's
    /// own list of the most common reasons a slip is rejected.
    ///
    /// The authorization rule applies to every paper slip a piece of software prints, whatever
    /// the count, so four slips are no more mailable than six. Stated as a permanent notice, because
    /// it is a fact about the app rather than a fault in the employer's data, and blocking the
    /// download would take away the figures they still need in order to file properly.
    /// </summary>
    public const string FilingNotice =
        "These are worksheets, not RL-1 slips that can be filed. Revenu Quebec only accepts a "
        + "paper slip printed by software if it carries an authorization number and a barcode "
        + "that Revenu Quebec issues to certified software, and Argo Books has neither. Use "
        + "these figures to complete the RL-1 in My Account for businesses, or hand them to "
        + "your accountant.";

    /// <summary>Ten digits, then two letters, then four digits. Usually RS, sometimes RR.</summary>
    public static bool IsQuebecIdentificationNumber(string? value)
    {
        string v = (value ?? string.Empty).Replace(" ", string.Empty).ToUpperInvariant();

        return v.Length == 16
               && v[..10].All(char.IsAsciiDigit)
               && v[10..12].All(char.IsAsciiLetter)
               && v[12..].All(char.IsAsciiDigit);
    }

    /// <summary>
    /// The RL-1 wants a surname and given name, with no initial field, so this differs from the
    /// T4's split: everything before the last word is the given name rather than being trimmed
    /// to a single initial.
    /// </summary>
    private static (string Surname, string Given) SplitName(string name)
    {
        string[] parts = (name)
            .Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        return parts.Length switch
        {
            0 => (string.Empty, string.Empty),
            1 => (parts[0], string.Empty),
            _ => (parts[^1], string.Join(' ', parts[..^1])),
        };
    }
}
