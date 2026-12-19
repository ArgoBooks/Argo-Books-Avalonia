using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;

namespace ArgoBooks.Core.Services.Payroll;

/// <summary>
/// Builds a year's T4 return from the pay runs already recorded.
///
/// Everything here is derived. A T4 is a restatement of pay runs that were frozen when they
/// were approved, so nothing is stored: the return is assembled on demand and comes out
/// identical every time. Storing it would create a second copy that could drift from the
/// first, which is exactly the reconciliation failure T4s are supposed to prevent.
/// </summary>
public class T4Service
{
    private readonly PayrollRateService _rates;

    public T4Service(PayrollRateService? rates = null) => _rates = rates ?? new PayrollRateService();

    /// <summary>
    /// Assembles the return for a tax year. Draft runs are excluded, but a draft is also a
    /// reason to refuse to file at all, so callers should check <see cref="Validate"/> first
    /// rather than relying on the omission.
    /// </summary>
    public T4Return Build(CompanyData data, int taxYear)
    {
        ArgumentNullException.ThrowIfNull(data);

        var company = data.Settings.Company;

        var t4 = new T4Return
        {
            TaxYear = taxYear,
            PayrollAccountNumber = company.PayrollAccountNumber ?? string.Empty,
            EmployerName = company.Name,
            EmployerAddress = new Models.Common.Address
            {
                Street = company.Address ?? string.Empty,
                City = company.City ?? string.Empty,
                State = company.ProvinceState ?? string.Empty,
                Country = string.IsNullOrWhiteSpace(company.Country) ? "CAN" : company.Country,
                ZipCode = company.PostalCode ?? string.Empty,
            },
            ContactName = company.PayrollContactName ?? string.Empty,
            ContactPhone = company.PayrollContactPhone ?? company.Phone ?? string.Empty,

            // Both for the T619 transmittal that wraps the submission rather than for any slip.
            ContactEmail = company.PayrollContactEmail ?? company.Email ?? string.Empty,
            LanguageCode = string.Equals(data.Settings.Localization.Language, "French",
                StringComparison.OrdinalIgnoreCase) ? "F" : "E",
        };

        EarningsCeilings ceilings = EarningsCeilings.For(_rates, taxYear);

        // Everything except drafts, so a voided run and its reversal both count and cancel to
        // zero. Matches how the year-to-date figures are built.
        var lines = data.PayRuns
            .Where(r => r.Status != PayRunStatus.Draft && r.PayDate.Year == taxYear)
            .SelectMany(r => r.Lines.Select(l => (r.PayDate, Line: l)))
            .ToList();

        PayrollRateTable? table = _rates.GetForDate(new DateTime(taxYear, 12, 31));

        var employeeIds = lines.Select(x => x.Line.EmployeeId)
            .Concat(data.Employees.Where(e => HasEarlier(e, taxYear)).Select(e => e.Id))
            .Distinct();

        foreach (string employeeId in employeeIds)
        {
            Employee? employee = data.Employees.FirstOrDefault(e => e.Id == employeeId);
            if (employee == null)
            {
                continue;
            }

            // Pay from before Argo Books belongs to the first slip, because it was paid before every run here.
            EarlierThisYear? earlier = HasEarlier(employee, taxYear) ? employee.EarlierThisYear : null;

            // CRA wants a separate T4 for each province of employment, and each line records the province it was earned in; the employee's own province is only where they work now.
            decimal pensionableBefore = 0m;
            decimal insurableBefore = 0m;

            var provinces = lines.Where(x => x.Line.EmployeeId == employeeId)
                .GroupBy(x => ProvinceOf(x.Line, employee))
                .OrderBy(p => p.Min(x => x.PayDate))
                .Select(p => (p.Key, Lines: p.Select(x => x.Line).ToList()))
                .ToList();

            if (provinces.Count == 0)
            {
                provinces.Add((employee.Province.Trim().ToUpperInvariant(), []));
            }

            bool first = true;
            foreach ((string provinceCode, List<PayRunLine> provinceLines) in provinces)
            {
                EarlierThisYear? slipEarlier = first ? earlier : null;
                first = false;

                T4Slip slip = BuildSlip(employee, provinceCode, provinceLines,
                                        ceilings, pensionableBefore, insurableBefore, slipEarlier, table);
                pensionableBefore += provinceLines.Where(l => !l.CppExempt).Sum(l => l.GrossPay)
                                     + (slipEarlier?.PensionableEarnings ?? 0m);
                insurableBefore += provinceLines.Where(l => !l.EiExempt).Sum(l => l.GrossPay)
                                   + (slipEarlier?.InsurableEarnings ?? 0m);

                // A slip whose every figure nets to zero is one whose runs were all voided. There
                // is nothing to report and CRA has no element that means "nil year".
                if (slip.EmploymentIncome > 0 || slip.IncomeTaxDeducted > 0)
                {
                    t4.Slips.Add(slip);
                }
            }
        }

        t4.Slips.Sort((a, b) =>
        {
            int bySurname = string.Compare(a.Surname, b.Surname, StringComparison.CurrentCultureIgnoreCase);
            return bySurname != 0
                ? bySurname
                : string.CompareOrdinal(a.ProvinceOfEmployment, b.ProvinceOfEmployment);
        });
        return t4;
    }

    /// <summary>Whether the employee has pay entered under Earlier this year for the tax year.</summary>
    internal static bool HasEarlier(Employee employee, int taxYear) =>
        employee.EarlierThisYear is { } e && e.Year == taxYear && (e.GrossPay != 0m || e.FederalTax != 0m || e.ProvincialTax != 0m);

    /// <summary>The employer's matching share of earlier pay: CPP matches the employee's, EI and QPIP follow the year's rates.</summary>
    internal static (decimal Cpp, decimal Cpp2, decimal Ei, decimal Qpip) EarlierEmployerShare(
        EarlierThisYear earlier, PayrollRateTable? table, bool quebec)
    {
        decimal eiMultiplier = quebec ? table?.Ei.QuebecEmployerMultiplier ?? 0m : table?.Ei.EmployerMultiplier ?? 0m;
        QpipRates? qpip = table?.Quebec?.Qpip;
        decimal qpipRatio = qpip is { RateEmployee: > 0m } ? qpip.RateEmployer / qpip.RateEmployee : 0m;

        return (earlier.Cpp, earlier.Cpp2,
            Math.Round(earlier.Ei * eiMultiplier, 2, MidpointRounding.AwayFromZero),
            Math.Round(earlier.Qpip * qpipRatio, 2, MidpointRounding.AwayFromZero));
    }

    /// <summary>
    /// The province a line was earned in. Falls back to the employee's for a line that never
    /// recorded one, which is the only information there is for it.
    /// </summary>
    internal static string ProvinceOf(PayRunLine line, Employee employee) =>
        (string.IsNullOrWhiteSpace(line.Province) ? employee.Province : line.Province)
        .Trim()
        .ToUpperInvariant();

    /// <summary>
    /// Whether the line was earned while CPP exempt. The employee's current setting only counts for a line that withheld
    /// nothing, because lines saved before October 2026 do not record the exemption.
    /// </summary>
    internal static bool WasCppExempt(PayRunLine line, Employee employee) =>
        line.CppExempt || (employee.IsCppExempt && line.CppEmployee == 0m && line.Cpp2Employee == 0m);

    /// <summary>Whether the line was earned while EI exempt, read the same way as <see cref="WasCppExempt"/>.</summary>
    internal static bool WasEiExempt(PayRunLine line, Employee employee) =>
        line.EiExempt || (employee.IsEiExempt && line.EiEmployee == 0m);

    private static T4Slip BuildSlip(Employee employee, string province, List<PayRunLine> lines,
                                    EarningsCeilings ceilings, decimal pensionableBefore, decimal insurableBefore,
                                    EarlierThisYear? earlier, PayrollRateTable? table)
    {
        (string surname, string given, string initial) = SplitName(employee.Name);

        decimal gross = lines.Sum(l => l.GrossPay) + (earlier?.GrossPay ?? 0m);
        bool quebec = CraFormat.IsQuebec(province);
        decimal qpip = lines.Sum(l => l.QpipEmployee) + (earlier?.Qpip ?? 0m);
        (decimal earlierCpp, decimal earlierCpp2, decimal earlierEi, decimal earlierQpip) =
            earlier == null ? default : EarlierEmployerShare(earlier, table, quebec);

        // Exempt for the WHOLE year, which is what boxes 28 and the nil earnings in 24 and 26 mean.
        bool cppExemptAllYear = lines.All(l => WasCppExempt(l, employee))
                                && (earlier == null || (earlier.Cpp == 0m && earlier.PensionableEarnings == 0m));
        bool eiExemptAllYear = lines.All(l => WasEiExempt(l, employee))
                               && (earlier == null || (earlier.Ei == 0m && earlier.InsurableEarnings == 0m));

        // Exempt for PART of the year: only the pay earned while contributing is pensionable or insurable.
        decimal pensionableGross = lines.Where(l => !l.CppExempt).Sum(l => l.GrossPay) + (earlier?.PensionableEarnings ?? 0m);
        decimal insurableGross = lines.Where(l => !l.EiExempt).Sum(l => l.GrossPay) + (earlier?.InsurableEarnings ?? 0m);

        return new T4Slip
        {
            EmployeeId = employee.Id,
            Surname = surname,
            GivenName = given,
            Initial = initial,
            Sin = employee.Sin,
            EmployeeNumber = employee.EmployeeNumber,
            Address = employee.Address,
            ProvinceOfEmployment = province,
            IsQuebec = quebec,
            EmploymentIncome = gross,
            CppContributions = lines.Sum(l => l.CppEmployee) + (earlier?.Cpp ?? 0m),
            Cpp2Contributions = lines.Sum(l => l.Cpp2Employee) + (earlier?.Cpp2 ?? 0m),
            EiPremiums = lines.Sum(l => l.EiEmployee) + (earlier?.Ei ?? 0m),

            // Box 22 is federal, provincial and territorial tax together, with the one exception RC4120 states: not Quebec.
            IncomeTaxDeducted = lines.Sum(l => l.FederalTax) + (earlier?.FederalTax ?? 0m)
                                + (quebec ? 0m : lines.Sum(l => l.ProvincialTax) + (earlier?.ProvincialTax ?? 0m)),

            // Exempt employment reports nil earnings rather than omitting the box, so these deliberately go to zero rather than to gross. Capped at the year's ceiling.
            InsurableEarnings = eiExemptAllYear
                ? 0m
                : ceilings.CapEi(insurableBefore + insurableGross) - ceilings.CapEi(insurableBefore),
            PensionableEarnings = cppExemptAllYear
                ? 0m
                : ceilings.CapPensionable(pensionableBefore + pensionableGross) - ceilings.CapPensionable(pensionableBefore),

            QpipPremiums = qpip,

            // Tied to whether a premium was actually withheld rather than to the province alone.
            QpipInsurableEarnings = quebec && qpip > 0 ? ceilings.CapQpip(gross) : 0m,
            EmployerQpip = lines.Sum(l => l.QpipEmployer) + earlierQpip,

            CppExemptAllYear = cppExemptAllYear,
            EiExemptAllYear = eiExemptAllYear,
            DentalBenefit = employee.DentalBenefit,
            EmployerCpp = lines.Sum(l => l.CppEmployer) + earlierCpp,
            EmployerCpp2 = lines.Sum(l => l.Cpp2Employer) + earlierCpp2,
            EmployerEi = lines.Sum(l => l.EiEmployer) + earlierEi,
        };
    }

    /// <summary>
    /// Everything that would make CRA reject the filing, or make it wrong. Returned as
    /// messages rather than thrown, because the year end screen shows them all at once: an
    /// employer missing three SINs wants to see three, not to fix one and be told about the
    /// next.
    /// </summary>
    public static List<T4Problem> Validate(CompanyData data, T4Return t4)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(t4);

        var problems = new List<T4Problem>();

        // A draft run means the year is not finished being recorded. Filing now would produce
        // a T4 that disagrees with the books as soon as the draft is approved.
        int drafts = data.PayRuns.Count(r => r.Status == PayRunStatus.Draft && r.PayDate.Year == t4.TaxYear);
        if (drafts > 0)
        {
            problems.Add($"{drafts} pay run(s) in {t4.TaxYear} are still drafts. Approve or delete them before filing.");
        }

        AddPayerProblems(problems, "T4 Summary", t4.PayrollAccountNumber, t4.EmployerName, t4.EmployerAddress,
            t4.ContactName, t4.ContactPhone, t4.ContactEmail);

        foreach (T4Slip slip in t4.Slips)
        {
            string who = string.IsNullOrWhiteSpace(slip.Surname) ? slip.EmployeeId : slip.Surname;

            if (string.IsNullOrWhiteSpace(slip.ProvinceOfEmployment))
            {
                problems.Add($"{who} has no province of employment, which is required on the slip.");
            }

            // The employee form refuses all of the below.
            string badName = CraFormat.DisallowedCharacters(slip.Surname + " " + slip.GivenName);
            if (badName.Length > 0)
            {
                problems.Add($"{who}'s name contains {Describe(badName)}, which CRA does not accept. "
                             + "A name may only contain letters, digits, an apostrophe, an ampersand, "
                             + "a period, a hyphen and a space.");
            }

            string badAddress = CraFormat.DisallowedCharacters(
                slip.Address.Street + " " + slip.Address.City, address: true);
            if (badAddress.Length > 0)
            {
                problems.Add($"{who}'s address contains {Describe(badAddress)}, which CRA does not accept.");
            }

            // The address is optional in full, so these only apply once something has been entered: an employee with no address at all files perfectly well.
            bool canadianAddress = string.IsNullOrWhiteSpace(slip.Address.Country)
                                   || CraFormat.IsCanada(slip.Address.Country);

            if (!string.IsNullOrWhiteSpace(slip.Address.State)
                && canadianAddress
                && !CraFormat.IsProvinceCode(slip.Address.State))
            {
                problems.Add($"{who}'s address province \"{slip.Address.State}\" is not a Canadian "
                             + "province or territory code. Use two letters, such as ON or QC.");
            }

            if (!string.IsNullOrWhiteSpace(slip.Address.ZipCode)
                && !CraFormat.IsPostalCode(slip.Address.ZipCode, slip.Address.Country))
            {
                problems.Add($"{who}'s postal code \"{slip.Address.ZipCode}\" is not in a form CRA "
                             + "accepts. A Canadian postal code is six characters, such as K1A0B1.");
            }
        }

        if (t4.Slips.Count == 0)
        {
            problems.Add($"There are no approved pay runs in {t4.TaxYear}, so there is nothing to file.");
        }

        // Someone who changed province has a slip for each, and one missing address is one problem.
        return problems.Distinct().ToList();
    }

    /// <summary>The payer checks shared by the T4 and T4A summaries, with <paramref name="summaryName"/> naming the form in the messages.</summary>
    internal static void AddPayerProblems(List<T4Problem> problems, string summaryName, string accountNumber,
        string payerName, Models.Common.Address payerAddress, string contactName, string contactPhone,
        string contactEmail)
    {
        if (!IsPayrollAccountNumber(accountNumber))
        {
            problems.Add(new("The payroll account number is missing or not in the form 000000000RP0000. "
                         + "It is on your CRA statement of account and is required on every slip.",
                T4ProblemField.PayrollAccountNumber));
        }

        if (string.IsNullOrWhiteSpace(payerName))
        {
            problems.Add($"The company name is required on the {summaryName}.");
        }

        if (string.IsNullOrWhiteSpace(contactName))
        {
            problems.Add(new($"A contact name is required on the {summaryName}, so CRA knows who to call.",
                T4ProblemField.ContactName));
        }

        if (new string(contactPhone.Where(char.IsAsciiDigit).ToArray()).Length < 10)
        {
            problems.Add(new($"A ten digit contact phone number is required on the {summaryName}.",
                T4ProblemField.ContactPhone));
        }

        // Required by the T619 transmittal record wrapping the submission. Without it CRA rejects
        // the upload, so it is refused here rather than discovered at the deadline.
        if (!IsEmailAddress(contactEmail))
        {
            problems.Add(new("A contact email address is required. CRA uses it to tell you how the "
                         + "filing was processed, and the submission is rejected without one.",
                T4ProblemField.ContactEmail));
        }

        // The employer's own address, which BuildSummary writes as prov_cd, pstl_cd and cntry_cd just as it does an employee's.
        bool employerCanadian = string.IsNullOrWhiteSpace(payerAddress.Country)
                                || CraFormat.IsCanada(payerAddress.Country);

        if (!string.IsNullOrWhiteSpace(payerAddress.State)
            && employerCanadian
            && !CraFormat.IsProvinceCode(payerAddress.State))
        {
            problems.Add($"The company province \"{payerAddress.State}\" is not a Canadian "
                         + "province or territory code. Use two letters, such as ON or QC.");
        }

        if (!string.IsNullOrWhiteSpace(payerAddress.ZipCode)
            && !CraFormat.IsPostalCode(payerAddress.ZipCode, payerAddress.Country))
        {
            problems.Add($"The company postal code \"{payerAddress.ZipCode}\" is not in a form "
                         + "CRA accepts. A Canadian postal code is six characters, such as K1A0B1.");
        }

        string badEmployer = CraFormat.DisallowedCharacters(
            payerAddress.Street + " " + payerAddress.City, address: true);

        if (badEmployer.Length > 0)
        {
            problems.Add($"The company address contains {Describe(badEmployer)}, which CRA does not accept.");
        }
    }

    /// <summary>
    /// Things worth knowing before filing that do NOT stop it.
    ///
    /// Kept apart from <see cref="Validate"/> because conflating the two is what made the export
    /// button impossible to enable: a missing social insurance number was blocking a return that
    /// CRA actually accepts. CRA defines all zeroes for exactly this case, and
    /// <see cref="T4XmlWriter"/> writes it, so refusing to file was this app inventing a rule
    /// stricter than the one it was implementing.
    ///
    /// It still has to be said, because the employee loses the credit for their contributions.
    /// </summary>
    public static List<string> Warnings(T4Return t4)
    {
        ArgumentNullException.ThrowIfNull(t4);

        var warnings = new List<string>();

        foreach (T4Slip slip in t4.Slips)
        {
            string who = string.IsNullOrWhiteSpace(slip.Surname) ? slip.EmployeeId : slip.Surname;

            if (new string(slip.Sin.Where(char.IsAsciiDigit).ToArray()).Length != 9)
            {
                warnings.Add($"{who} has no social insurance number. The slip can still be filed, "
                             + "but their CPP contributions will not be credited to them.");
            }
        }

        return warnings.Distinct().ToList();
    }

    /// <summary>
    /// Names the offending characters rather than only saying there are some, since a comma or a
    /// curly apostrophe in a name is invisible to the person being told to remove it.
    /// </summary>
    private static string Describe(string characters) =>
        string.Join(" and ", characters.Select(c => c == ' ' ? "a space" : $"\"{c}\""));

    /// <summary>
    /// Something plausible enough to be an address, capped at the 60 characters CRA allows.
    ///
    /// Deliberately loose. The point is to catch an empty box or an obvious slip, not to
    /// adjudicate the grammar of email addresses, and a filing blocked by a validator that is
    /// stricter than CRA's is worse than one CRA bounces.
    /// </summary>
    public static bool IsEmailAddress(string? value)
    {
        string v = (value ?? string.Empty).Trim();

        if (v.Length is 0 or > 60 || v.Any(char.IsWhiteSpace))
        {
            return false;
        }

        int at = v.IndexOf('@');

        return at > 0
               && at == v.LastIndexOf('@')
               && v.IndexOf('.', at) > at + 1
               && !v.EndsWith('.');
    }

    /// <summary>Nine digits, then RP, then four digits.</summary>
    public static bool IsPayrollAccountNumber(string? value)
    {
        string v = (value ?? string.Empty).Replace(" ", string.Empty).ToUpperInvariant();

        return v.Length == 15
               && v[..9].All(char.IsAsciiDigit)
               && v[9..11] == "RP"
               && v[11..].All(char.IsAsciiDigit);
    }

    /// <summary>
    /// Splits a display name into the surname, first given name and second initial the T4
    /// wants. The app stores one name field, so the last word is taken as the surname, which
    /// is right far more often than not and is visible on the slip for correcting when it is
    /// not.
    /// </summary>
    private static (string Surname, string Given, string Initial) SplitName(string name)
    {
        string[] parts = name.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        return parts.Length switch
        {
            0 => (string.Empty, string.Empty, string.Empty),
            1 => (parts[0], string.Empty, string.Empty),
            2 => (parts[1], parts[0], string.Empty),
            _ => (parts[^1], parts[0], parts[1][..1]),
        };
    }
}
