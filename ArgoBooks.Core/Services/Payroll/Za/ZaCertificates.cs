using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Za;
using ArgoBooks.Core.Models.Payroll.Za.Rates;
using ArgoBooks.Core.Services.Payroll.Za.Rates;

namespace ArgoBooks.Core.Services.Payroll.Za;

/// <summary>Builds the IRP5 and IT3(a) certificates of an EMP501 reconciliation or a leaver from the recorded pay lines, gives each its number and lists what it still needs.</summary>
public static partial class ZaCertificates
{
    /// <summary>The period of the March to August reconciliation.</summary>
    public const string InterimPeriod = "08";

    /// <summary>The period of the March to February reconciliation and of every leaver's certificate.</summary>
    public const string AnnualPeriod = "02";

    #region What a certificate still needs, each a format whose {0} is the employee's name

    public const string MissingSurname = "Add {0}'s surname.";
    public const string MissingFirstNames = "Add {0}'s first names.";
    public const string MissingIdNumber = "Add {0}'s South African ID number.";
    public const string CheckIdNumber = "Check {0}'s ID number. It doesn't pass SARS's check.";
    public const string MissingPassport = "Add {0}'s passport number and the country that issued it.";
    public const string MissingPermit = "Add {0}'s asylum seeker permit number.";
    public const string MissingDateOfBirth = "Add {0}'s date of birth.";
    public const string MissingTaxNumber = "Add {0}'s income tax number.";
    public const string CheckTaxNumber = "Check {0}'s income tax number. It doesn't pass SARS's check.";
    public const string MissingHomeStreet = "Add {0}'s home street.";
    public const string MissingHomeSuburb = "Add {0}'s home suburb or city.";
    public const string MissingHomePostalCode = "Add {0}'s home postal code.";
    public const string MissingPostalAddress = "Add {0}'s postal address.";
    public const string MissingBankAccount = "Add {0}'s bank account number.";
    public const string MissingBranchCode = "Add {0}'s bank branch code.";
    public const string MissingAccountHolder = "Add the name on {0}'s bank account.";
    public const string MissingWorkNumber = "Add {0}'s work phone number.";
    public const string MissingWorkAddress = "Add the business's street address and postal code.";
    public const string MissingIndustryCode = "Add the business's industry code in payroll setup.";
    public const string MissingDirectiveIssueDate = "Add the issue date of {0}'s severance directive.";
    public const string MissingPayeReference = "Add your PAYE reference.";

    #endregion

    /// <summary>The 30-character certificate number: the PAYE reference, the tax year, the period and the counter padded to 14 digits (BRS 3010).</summary>
    public static string Number(string payeReference, int taxYear, string period, long counter) =>
        string.Create(CultureInfo.InvariantCulture, $"{Digits(payeReference)}{taxYear:D4}{period}{counter:D14}");

    /// <summary>One certificate for each employee paid in the reconciliation, in the company's employee order; a leaver gets their final certificate with the annual period.</summary>
    /// <param name="period"><see cref="InterimPeriod"/> for March to August, <see cref="AnnualPeriod"/> for March to February.</param>
    public static IReadOnlyList<ZaCertificate> Build(CompanyData data, int taxYear, string period, ZaPayrollRateTable edition)
    {
        DateTime start = ZaTaxYear.Start(taxYear);
        DateTime end = period == InterimPeriod ? new DateTime(taxYear - 1, 8, 31) : ZaTaxYear.End(taxYear);
        IReadOnlyList<DateTime> months = Months(start, end);
        var numbers = new Numbering(data);
        var certificates = new List<ZaCertificate>();
        foreach (Employee employee in data.Employees.Where(e => e.Za != null))
        {
            // SARS refuses a certificate without income, such as for a year of unpaid leave, and pay from before Argo Books is income too.
            List<(PayRun Run, PayRunLine Line)> found = Lines(data, employee.Id, start, end);
            ZaBeforeArgo? before = employee.Za!.BeforeArgo?.TaxYear == taxYear ? employee.Za.BeforeArgo : null;
            if (Income(found.Select(l => l.Line.Za!).ToList(), before).Count == 0)
            {
                continue;
            }

            certificates.Add(LastDay(employee) is { } lastDay && lastDay >= start && lastDay <= end
                ? Make(data, employee, taxYear, AnnualPeriod, lastDay, months, edition, numbers)
                : Make(data, employee, taxYear, period, end, months, edition, numbers));
        }

        return certificates;
    }

    /// <summary>The final certificate due to an employee within 14 days of leaving, for their tax year to the last day.</summary>
    public static ZaCertificate ForLeaver(CompanyData data, Employee employee, ZaPayrollRateTable edition)
    {
        DateTime lastDay = LastDay(employee) ?? throw new InvalidOperationException("The employee has no last day.");
        int taxYear = ZaTaxYear.For(lastDay);
        return Make(data, employee, taxYear, AnnualPeriod, lastDay, Months(ZaTaxYear.Start(taxYear), ZaTaxYear.End(taxYear)), edition, new Numbering(data));
    }

    /// <summary>Keeps the numbers of certificates not given out before and moves the counter past them, so no number is made twice.</summary>
    public static void Issue(CompanyData data, IReadOnlyList<ZaCertificate> certificates, DateTime issuedOn)
    {
        ZaPayrollFilingRecords filings = data.ZaPayrollFilings ??= new ZaPayrollFilingRecords();
        foreach (ZaCertificate certificate in certificates)
        {
            if (filings.Certificates.Any(c => c.Number == certificate.Number))
            {
                continue;
            }

            filings.Certificates.Add(new ZaIssuedCertificate
            {
                Number = certificate.Number,
                EmployeeId = certificate.EmployeeId,
                TaxYear = certificate.TaxYear,
                Period = certificate.Period,
                Kind = certificate.Kind,
                From = certificate.From,
                To = certificate.To,
                IssuedOn = issuedOn.Date,
            });
            filings.NextCertificate = long.TryParse(certificate.Number[^Math.Min(14, certificate.Number.Length)..], out long counter)
                ? Math.Max(filings.NextCertificate, counter + 1)
                : filings.NextCertificate + 1;
        }
    }

    /// <summary>What has to be added before SARS accepts the certificate, each one of this class's formats whose {0} is the employee's name.</summary>
    public static IReadOnlyList<string> Missing(ZaCertificate certificate)
    {
        var missing = new List<string>();
        if (string.IsNullOrWhiteSpace(certificate.Surname))
        {
            missing.Add(MissingSurname);
        }

        if (string.IsNullOrWhiteSpace(certificate.FirstNames))
        {
            missing.Add(MissingFirstNames);
        }

        switch (certificate.Identity)
        {
            case ZaIdentityKind.AsylumSeeker:
                if (string.IsNullOrWhiteSpace(certificate.PermitNumber))
                {
                    missing.Add(MissingPermit);
                }

                break;
            case ZaIdentityKind.Passport:
                if ((certificate.PassportNumber?.Replace(" ", string.Empty).Length ?? 0) < 6 || string.IsNullOrWhiteSpace(certificate.PassportCountry))
                {
                    missing.Add(MissingPassport);
                }

                if (IsSouthAfricanPassport(certificate.PassportCountry))
                {
                    MissingId(certificate, missing);
                }

                break;
            default:
                MissingId(certificate, missing);
                break;
        }

        if (certificate.DateOfBirth == null)
        {
            missing.Add(MissingDateOfBirth);
        }

        bool taxNumberOptional = certificate.Kind == ZaCertificateKind.It3a && certificate.ReasonNoTax == "02";
        if (string.IsNullOrWhiteSpace(certificate.IncomeTaxNumber))
        {
            if (!taxNumberOptional)
            {
                missing.Add(MissingTaxNumber);
            }
        }
        else if (!ZaIdNumbers.IsValidTaxNumber(certificate.IncomeTaxNumber))
        {
            missing.Add(CheckTaxNumber);
        }

        if (string.IsNullOrWhiteSpace(certificate.Residential.Street))
        {
            missing.Add(MissingHomeStreet);
        }

        if (string.IsNullOrWhiteSpace(certificate.Residential.Suburb) && string.IsNullOrWhiteSpace(certificate.Residential.City))
        {
            missing.Add(MissingHomeSuburb);
        }

        if (!PostalCodeFits(certificate.Residential))
        {
            missing.Add(MissingHomePostalCode);
        }

        if (!PostalAddressComplete(certificate.PostalKind, certificate.Postal))
        {
            missing.Add(MissingPostalAddress);
        }

        if (certificate.BankAccountType != ZaBankAccountType.NotElectronic)
        {
            if (Digits(certificate.BankAccountNumber).Length == 0)
            {
                missing.Add(MissingBankAccount);
            }

            if (certificate.BranchCode?.Trim() is not { Length: 6 } branch || !branch.All(char.IsAsciiDigit))
            {
                missing.Add(MissingBranchCode);
            }

            if (string.IsNullOrWhiteSpace(certificate.AccountHolder))
            {
                missing.Add(MissingAccountHolder);
            }
        }

        if (Telephone(certificate.WorkNumber) == null)
        {
            missing.Add(MissingWorkNumber);
        }

        if (string.IsNullOrWhiteSpace(certificate.WorkAddress.Street)
            || (string.IsNullOrWhiteSpace(certificate.WorkAddress.Suburb) && string.IsNullOrWhiteSpace(certificate.WorkAddress.City))
            || !PostalCodeFits(certificate.WorkAddress))
        {
            missing.Add(MissingWorkAddress);
        }

        // The certificate number starts with the PAYE reference's digits, ahead of the 20 digits of the year, period and counter.
        if (certificate.Number.Length <= 20)
        {
            missing.Add(MissingPayeReference);
        }

        if (!ZaSicCodes.IsKnown(certificate.Sic7Code))
        {
            missing.Add(MissingIndustryCode);
        }

        if (certificate.Directives.Any(d => d.SourceCode != null && d.IssuedOn == null))
        {
            missing.Add(MissingDirectiveIssueDate);
        }

        return missing;
    }

    /// <summary>The business's street address in the parts SARS asks for, read from the company's address line such as "14 Kloof Street, Gardens", where the part after the first comma is the suburb.</summary>
    public static ZaAddress BusinessAddress(CompanyData data)
    {
        CompanyInfo company = data.Settings.Company;
        string[] parts = (company.Address ?? string.Empty).Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        string street = parts.Length > 0 ? parts[0] : string.Empty;
        Match numbered = LeadingStreetNumber().Match(street);
        return new ZaAddress
        {
            StreetNumber = numbered.Success ? numbered.Groups[1].Value : null,
            Street = Blank(numbered.Success ? numbered.Groups[2].Value : street),
            Suburb = parts.Length > 1 ? string.Join(' ', parts[1..]) : null,
            City = Blank(company.City),
            PostalCode = Blank(company.PostalCode),
            Country = "ZA",
        };
    }

    /// <summary>The telephone number as SARS takes it, digits only with a leading plus written as 00, or null when it has fewer than the 10 digits SARS needs.</summary>
    internal static string? Telephone(string? number)
    {
        string trimmed = number?.Trim() ?? string.Empty;
        string digits = (trimmed.StartsWith('+') ? "00" : string.Empty) + Digits(trimmed);
        return digits.Length >= 10 ? digits : null;
    }

    internal static string Digits(string? value) => new((value ?? string.Empty).Where(char.IsAsciiDigit).ToArray());

    /// <summary>A South African postal code as four digits, zero padded, or the code as typed for another country; null when there is none.</summary>
    internal static string? PostalCode(ZaAddress address)
    {
        string? code = Blank(address.PostalCode);
        if (code == null || address.Country != "ZA")
        {
            return code;
        }

        string digits = Digits(code);
        return digits.Length is > 0 and <= 4 && digits == code ? digits.PadLeft(4, '0') : code;
    }

    /// <summary>SARS needs a South African's ID number even when they also give a passport.</summary>
    public static bool IsSouthAfricanPassport(string? country) => string.Equals(country?.Trim(), "ZAF", StringComparison.OrdinalIgnoreCase);

    private static void MissingId(ZaCertificate certificate, List<string> missing)
    {
        if (string.IsNullOrWhiteSpace(certificate.IdNumber))
        {
            missing.Add(MissingIdNumber);
        }
        else if (!ZaIdNumbers.IsValidIdNumber(certificate.IdNumber))
        {
            missing.Add(CheckIdNumber);
        }
    }

    // SARS needs a postal code only for a South African address, where it is four digits and never 0000.
    private static bool PostalCodeFits(ZaAddress address) =>
        address.Country != "ZA" || PostalCode(address) is { Length: 4 } code && code.All(char.IsAsciiDigit) && code != "0000";

    private static bool PostalAddressComplete(ZaPostalKind kind, ZaPostalAddress? postal) => kind switch
    {
        ZaPostalKind.PoBox => postal != null && !string.IsNullOrWhiteSpace(postal.BoxNumber) && !string.IsNullOrWhiteSpace(postal.PostOffice) && PostalCodeFits(postal),
        ZaPostalKind.Street => postal != null && !string.IsNullOrWhiteSpace(postal.Street)
                               && (!string.IsNullOrWhiteSpace(postal.Suburb) || !string.IsNullOrWhiteSpace(postal.City)),
        _ => true,
    };

    private static ZaCertificate Make(
        CompanyData data, Employee employee, int taxYear, string period, DateTime to, IReadOnlyList<DateTime> etiMonths, ZaPayrollRateTable edition,
        Numbering numbers)
    {
        ZaEmployee za = employee.Za ?? new ZaEmployee();
        ZaPayrollSetup setup = data.Settings.Company.ZaPayroll ?? new ZaPayrollSetup();
        DateTime start = ZaTaxYear.Start(taxYear);

        // A leaver's certificate covers every line of their tax year, a final pay dated after the last day included.
        List<(PayRun Run, PayRunLine Line)> lines = Lines(data, employee.Id, start, period == AnnualPeriod ? ZaTaxYear.End(taxYear) : to);
        List<ZaPayLine> zaLines = lines.Select(l => l.Line.Za!).ToList();
        ZaBeforeArgo? before = za.BeforeArgo?.TaxYear == taxYear ? za.BeforeArgo : null;
        DateTime from = employee.StartDate is { } joined && joined.Date > start ? joined.Date : start;
        if (from > to)
        {
            from = to;
        }

        List<ZaCertificateAmount> income = Income(zaLines, before);
        List<ZaCertificateAmount> deductions = Deductions(zaLines, before);

        // SARS rejects a 4582 below 20% or above 80% of the whole-rand allowances, and flooring each code on its own can push it past either edge.
        decimal allowanceBase = income.Where(a => a.Code is ZaIrp5Codes.TravelAllowance or ZaIrp5Codes.CarBenefit or "3816").Sum(a => a.Amount);
        int part = deductions.FindIndex(d => d.Code == ZaIrp5Codes.TaxableAllowancePart);
        if (part >= 0)
        {
            deductions[part] = deductions[part] with { Amount = Math.Min(Math.Max(deductions[part].Amount, Math.Ceiling(allowanceBase * 0.2m)), Math.Floor(allowanceBase * 0.8m)) };
        }

        decimal grossNonTaxable = income.Where(a => ZaIrp5Codes.IsNonTaxable(a.Code)).Sum(a => a.Amount);
        decimal grossTaxable = income.Sum(a => a.Amount) - grossNonTaxable;

        decimal severanceTax = zaLines.Sum(l => l.Severance?.Tax ?? 0m);
        decimal paye = Math.Max(0m, Statutory(zaLines, ZaStatutoryCodes.Paye).Sum(s => s.Employee) - severanceTax) + (before?.Paye ?? 0m);
        decimal uif = Statutory(zaLines, ZaStatutoryCodes.Uif).Sum(s => s.Employee + s.Employer) + 2m * (before?.UifEmployee ?? 0m);
        decimal sdl = Statutory(zaLines, ZaStatutoryCodes.Sdl).Sum(s => s.Employer) + (before?.Sdl ?? 0m);
        decimal medicalCredit = zaLines.Sum(l => l.Tax.MedicalCreditUsed) + (before?.MedicalCredit ?? 0m);
        decimal additionalCredit = zaLines.Sum(l => l.Tax.AdditionalMedicalCreditUsed) + (before?.AdditionalMedicalCredit ?? 0m);
        bool irp5 = paye > 0m || severanceTax > 0m;

        int periodsInYear = zaLines.Select(l => l.PeriodsInYear).LastOrDefault(p => p > 0);
        if (periodsInYear == 0)
        {
            periodsInYear = employee.PayFrequency is PayFrequency.Weekly or PayFrequency.Biweekly ? ZaTaxYear.PeriodsInYear(employee.PayFrequency) : 12;
        }

        // A final pay for the days after a period already paid in full adds no period worked of its own, and a part period counts as its share.
        DateTime lastDay = ZaPayrollService.LastDayOf(employee)?.Date ?? DateTime.MaxValue;
        decimal worked = lines.Where(l => l.Run.PeriodStart.Date <= lastDay)
            .GroupBy(l => l.Run.PeriodEnd.Date)
            .Sum(period => period.Max(l => l.Line.Za!.Tax.PeriodPortion ?? 1m)) + (before?.PeriodsPaid ?? 0);

        var certificate = new ZaCertificate
        {
            Number = numbers.For(setup.PayeReference ?? string.Empty, employee.Id, taxYear, period),
            Kind = irp5 ? ZaCertificateKind.Irp5 : ZaCertificateKind.It3a,
            Nature = za.Identity switch { ZaIdentityKind.AsylumSeeker => "M", ZaIdentityKind.Refugee => "R", _ => "A" },
            Identity = za.Identity,
            TaxYear = taxYear,
            Period = period,
            From = from,
            To = to.Date,
            PeriodsInYear = periodsInYear,
            PeriodsWorked = Math.Min(worked, periodsInYear),
            EmployeeId = employee.Id,
            EmployeeNumber = Blank(employee.EmployeeNumber),
            Surname = Blank(za.Surname) ?? LastWord(employee.Name),
            FirstNames = Blank(za.FirstNames) ?? AllButLastWord(employee.Name),
            Initials = Initials(Blank(za.Initials) ?? InitialsOf(Blank(za.FirstNames) ?? AllButLastWord(employee.Name))),
            IdNumber = za.Identity is ZaIdentityKind.SaId or ZaIdentityKind.Refugee || za.Identity == ZaIdentityKind.Passport && IsSouthAfricanPassport(za.PassportCountry)
                ? Blank(za.IdNumber)
                : null,
            PassportNumber = za.Identity == ZaIdentityKind.Passport ? Blank(za.PassportNumber) : null,
            PassportCountry = za.Identity == ZaIdentityKind.Passport ? Blank(za.PassportCountry) : null,
            PermitNumber = za.Identity == ZaIdentityKind.AsylumSeeker ? Blank(za.PermitNumber) : null,
            DateOfBirth = za.DateOfBirth ?? ZaIdNumbers.BirthDate(za.IdNumber, to),
            IncomeTaxNumber = Blank(za.IncomeTaxNumber),
            Sic7Code = Blank(setup.Sic7Code),
            Email = Blank(za.Email),
            WorkNumber = Blank(za.WorkNumber) ?? Blank(setup.ContactPhone) ?? Blank(data.Settings.Company.Phone),
            CellNumber = Blank(za.CellNumber),
            WorkAddress = BusinessAddress(data),
            Residential = za.Residential with { },
            PostalKind = za.PostalKind,
            Postal = za.Postal == null ? null : za.Postal with { },
            BankAccountType = za.BankAccountType,
            BankAccountNumber = Blank(za.BankAccountNumber),
            BranchCode = Blank(za.BranchCode),
            BankName = Blank(za.BankName),
            AccountHolder = Blank(za.AccountHolder),
            HolderRelationship = za.HolderRelationship,
            Income = income,
            GrossNonTaxable = grossNonTaxable,
            GrossTaxable = grossTaxable,
            Deductions = deductions,
            TotalDeductions = deductions.Sum(d => d.Amount),
            Paye = Cents(paye),
            Severance = Cents(severanceTax),
            MedicalCredit = Cents(medicalCredit),
            AdditionalMedicalCredit = Cents(additionalCredit),
            Uif = Cents(uif),
            Sdl = Cents(sdl),
            TotalTax = Cents(paye + severanceTax + uif + sdl),
            Directives = Directives(zaLines),
            FixedRate = zaLines.Any(l => l.Tax.Method is ZaTaxMethod.Casual or ZaTaxMethod.DirectivePercent or ZaTaxMethod.NonResidentDirector),
            Voluntary = za.Tax.ExtraPerPay > 0m,
        };

        if (!irp5)
        {
            certificate.ReasonNoTax = grossTaxable == 0m && grossNonTaxable > 0m ? "04" : medicalCredit + additionalCredit > 0m ? "08" : "02";
        }

        // SARS wants the ETI indicator only from an employer whose industry may claim, and the monthly block only when the employee earned some.
        if (!(setup.Sic7Code is { } sic && ZaSicCodes.NoEti.Contains(sic.Trim())))
        {
            Func<DateTime, ZaPayrollRateTable?> editionFor = EditionFor(edition);
            List<ZaEtiCertificateMonth> eti = etiMonths.Select(m => EtiMonth(data, employee, m, editionFor, setup.ClaimEti)).ToList();
            certificate.EtiIndicator = eti.Any(m => m.Eti > 0m);
            if (certificate.EtiIndicator == true)
            {
                DateTime employedFrom = (za.Eti.EmployedFrom ?? employee.StartDate ?? from).Date;
                certificate.EtiFrom = employedFrom > from ? from : employedFrom;
                certificate.EtiMonths = eti;
            }
        }

        return certificate;
    }

    private static List<ZaCertificateAmount> Income(List<ZaPayLine> lines, ZaBeforeArgo? before)
    {
        var totals = new Dictionary<string, decimal>(StringComparer.Ordinal);
        foreach (ZaPayItem item in lines.SelectMany(l => l.Items).Where(i => IsIncomeCode(i.Code)))
        {
            Add(totals, item.Code, item.Amount);
        }

        foreach ((string code, decimal amount) in before?.ByCode ?? [])
        {
            if (IsIncomeCode(code))
            {
                Add(totals, code, amount);
            }
        }

        // SARS rejects 3703 beside a travel allowance or other reimbursive travel, where the same untaxed kilometre pay belongs under 3702.
        if (totals.GetValueOrDefault(ZaIrp5Codes.ReimbursiveTravelNotTaxable) != 0m
            && new[] { ZaIrp5Codes.TravelAllowance, ZaIrp5Codes.ReimbursiveTravel, ZaIrp5Codes.ReimbursiveTravelTaxed }.Any(c => totals.GetValueOrDefault(c) > 0m))
        {
            Add(totals, ZaIrp5Codes.ReimbursiveTravel, totals[ZaIrp5Codes.ReimbursiveTravelNotTaxable]);
            totals.Remove(ZaIrp5Codes.ReimbursiveTravelNotTaxable);
        }

        return WholeRand(totals);
    }

    private static List<ZaCertificateAmount> Deductions(List<ZaPayLine> lines, ZaBeforeArgo? before)
    {
        var totals = new Dictionary<string, decimal>(StringComparer.Ordinal);
        foreach (PayrollStatutoryLine s in lines.SelectMany(l => l.Statutory))
        {
            (string? paid, string? employer) = s.Code switch
            {
                ZaStatutoryCodes.Pension => (ZaIrp5Codes.PensionContributions, ZaIrp5Codes.EmployerPension),
                ZaStatutoryCodes.Provident => (ZaIrp5Codes.ProvidentContributions, ZaIrp5Codes.EmployerProvident),
                ZaStatutoryCodes.Annuity => (ZaIrp5Codes.AnnuityContributions, ZaIrp5Codes.EmployerAnnuity),
                ZaStatutoryCodes.Medical => (ZaIrp5Codes.MedicalContributions, ZaIrp5Codes.EmployerMedical),
                ZaStatutoryCodes.Union => (null, ZaIrp5Codes.EmployerCouncil),
                _ => (null, null),
            };
            if (paid != null)
            {
                Add(totals, paid, s.Employee + s.Employer);
            }

            if (employer != null)
            {
                Add(totals, employer, s.Employer);
            }
        }

        decimal taxablePart = lines.SelectMany(l => l.Items)
            .Where(i => i.Code is ZaIrp5Codes.TravelAllowance or ZaIrp5Codes.CarBenefit or "3816")
            .Sum(i => i.Taxable);
        Add(totals, ZaIrp5Codes.TaxableAllowancePart, taxablePart);

        foreach ((string code, decimal amount) in before?.ByCode ?? [])
        {
            if (IsDeductionCode(code))
            {
                Add(totals, code, amount);
            }
        }

        return WholeRand(totals);
    }

    /// <summary>The fixed-rate tax directives by number, then each severance directive with its issue date and the severance it covers, at most five as SARS allows.</summary>
    private static List<ZaCertificateDirective> Directives(List<ZaPayLine> lines)
    {
        IEnumerable<ZaCertificateDirective> taxDirectives = lines
            .Select(l => Blank(l.Tax.DirectiveNumber)).OfType<string>().Distinct()
            .Select(n => new ZaCertificateDirective(n));
        IEnumerable<ZaCertificateDirective> severanceDirectives = lines
            .Select(l => l.Severance).OfType<ZaSeverance>()
            .Where(s => Blank(s.DirectiveNumber) != null)
            .GroupBy(s => s.DirectiveNumber.Trim(), StringComparer.Ordinal)
            .Select(g => new ZaCertificateDirective(
                g.Key, g.Select(s => s.DirectiveIssuedOn).LastOrDefault(d => d != null)?.Date, ZaIrp5Codes.Severance, Math.Floor(g.Sum(s => s.Amount))));
        return taxDirectives.Concat(severanceDirectives).DistinctBy(d => d.Number, StringComparer.Ordinal).Take(5).ToList();
    }

    private static ZaEtiCertificateMonth EtiMonth(
        CompanyData data, Employee employee, DateTime month, Func<DateTime, ZaPayrollRateTable?> editionFor, bool claimEti)
    {
        DateTime monthEnd = month.AddMonths(1).AddDays(-1);
        ZaPayrollRateTable table = editionFor(monthEnd)
                                   ?? throw new ZaPayrollNotSupportedException($"Argo Books doesn't have the South African payroll rates for {monthEnd:yyyy-MM-dd}.");
        ZaEtiEmployeeMonth worked = ZaEti.MonthFor(data, employee, month, editionFor);
        ZaEtiResult result = ZaEti.ForMonth(worked, table.Eti, claimEti);

        // A month with pay but no hours is a full month, as the incentive itself counts it.
        decimal hours = worked.OrdinaryHours > 0m ? worked.OrdinaryHours : worked.Paid ? table.Eti.FullHours : 0m;
        List<ZaPayItem> ordinary = Lines(data, employee.Id, month, monthEnd)
            .SelectMany(l => l.Line.Za!.Items)
            .Where(i => i.Kind is ZaPayItemKind.Salary or ZaPayItemKind.Wages or ZaPayItemKind.LeavePay or ZaPayItemKind.DaysWithoutPay)
            .ToList();
        decimal ordinaryPay = ordinary.Count > 0 ? ordinary.Sum(i => i.Amount) : worked.Remuneration;
        ZaWageMeasure measure = employee.Za?.Minimum ?? new ZaWageMeasure();

        // An employee set to their own minimum of nothing has no wage measure, which SARS's 7003 reports as zero.
        decimal minimum = measure is { Kind: ZaWageMeasureKind.Own, OwnHourly: <= 0m } ? 0m : ZaMinimumWage.MinimumFor(measure, monthEnd, table.MinimumWage);

        int cycle = result.Counts ? (result.MonthNumber <= table.Eti.MaximumMonths / 2 ? 1 : 2) : 0;
        return new ZaEtiCertificateMonth(
            month.Month.ToString("D2", CultureInfo.InvariantCulture),
            cycle,
            hours,
            Cents(worked.Remuneration),
            Cents(minimum),
            hours > 0m ? Cents(ordinaryPay / hours) : 0m,
            result.Amount);
    }

    // Months before the reconciliation's tax year count toward an employee's 24 ETI months, so they are read with their own year's rates.
    private static Func<DateTime, ZaPayrollRateTable?> EditionFor(ZaPayrollRateTable edition) =>
        date => edition.Covers(date) ? edition : ZaPayrollRateService.Shared.GetForDate(date) ?? edition;

    private static List<(PayRun Run, PayRunLine Line)> Lines(CompanyData data, string employeeId, DateTime from, DateTime to) =>
        data.PayRuns
            .Where(r => r.Status == PayRunStatus.Approved && string.IsNullOrEmpty(r.VoidsPayRunId) && r.PayDate.Date >= from.Date && r.PayDate.Date <= to.Date)
            .OrderBy(r => r.PayDate)
            .SelectMany(r => r.Lines.Where(l => l.EmployeeId == employeeId && l.Za != null).Select(l => (r, l)))
            .ToList();

    private static IEnumerable<PayrollStatutoryLine> Statutory(List<ZaPayLine> lines, string code) =>
        lines.SelectMany(l => l.Statutory).Where(s => s.Code == code);

    private static IReadOnlyList<DateTime> Months(DateTime start, DateTime end)
    {
        var months = new List<DateTime>();
        for (var month = new DateTime(start.Year, start.Month, 1); month <= end; month = month.AddMonths(1))
        {
            months.Add(month);
        }

        return months;
    }

    private static DateTime? LastDay(Employee employee) => (employee.Za?.Leaving?.LastDay ?? employee.EndDate)?.Date;

    private static bool IsIncomeCode(string code) =>
        code.Length == 4 && code[0] == '3' && code.All(char.IsAsciiDigit) && code is not ("3696" or "3697" or "3698" or "3699");

    private static bool IsDeductionCode(string code) =>
        code.Length == 4 && code.All(char.IsAsciiDigit) && (code[..2] is "40" or "44" or "45") && code != ZaIrp5Codes.TotalDeductions;

    private static void Add(Dictionary<string, decimal> totals, string code, decimal amount) =>
        totals[code] = totals.GetValueOrDefault(code) + amount;

    private static List<ZaCertificateAmount> WholeRand(Dictionary<string, decimal> totals) =>
        totals
            .Select(t => new ZaCertificateAmount(t.Key, Math.Floor(t.Value)))
            .Where(a => a.Amount > 0m)
            .OrderBy(a => a.Code, StringComparer.Ordinal)
            .ToList();

    private static decimal Cents(decimal amount) => Math.Round(amount, 2, MidpointRounding.AwayFromZero);

    private static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string LastWord(string name) => name.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries).LastOrDefault() ?? string.Empty;

    private static string AllButLastWord(string name)
    {
        string[] words = name.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return words.Length > 1 ? string.Join(' ', words[..^1]) : string.Empty;
    }

    private static string InitialsOf(string? firstNames) =>
        new((firstNames ?? string.Empty).Split([' ', '-'], StringSplitOptions.RemoveEmptyEntries).Select(w => w[0]).ToArray());

    // SARS takes only the letters A to Z in initials, so accented letters lose their accent and anything else is dropped.
    private static string Initials(string initials)
    {
        string letters = new(initials.Normalize(NormalizationForm.FormD).Where(char.IsAsciiLetter).ToArray());
        return letters.Length > 5 ? letters[..5] : letters;
    }

    [GeneratedRegex(@"^(\d+[A-Za-z]?)\s+(.+)$")]
    private static partial Regex LeadingStreetNumber();

    /// <summary>Hands out certificate numbers: the one already given to the same employee, tax year and period unless it was cancelled, otherwise the next counter whose number was never used.</summary>
    private sealed class Numbering(CompanyData data)
    {
        private readonly List<ZaIssuedCertificate> _issued = data.ZaPayrollFilings?.Certificates ?? [];
        private long _next = Math.Max(1, data.ZaPayrollFilings?.NextCertificate ?? 1);

        public string For(string payeReference, string employeeId, int taxYear, string period)
        {
            if (_issued.FirstOrDefault(c => !c.Cancelled && c.EmployeeId == employeeId && c.TaxYear == taxYear && c.Period == period) is { } issued)
            {
                return issued.Number;
            }

            string number;
            do
            {
                number = Number(payeReference, taxYear, period, _next++);
            }
            while (_issued.Any(c => c.Number == number));

            return number;
        }
    }
}
