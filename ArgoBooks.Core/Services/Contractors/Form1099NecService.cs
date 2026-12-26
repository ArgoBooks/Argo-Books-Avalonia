using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Contractors;
using ArgoBooks.Core.Services.Payroll;

namespace ArgoBooks.Core.Services.Contractors;

/// <summary>Builds and checks a year's 1099-NEC return for contractors.</summary>
public static class Form1099NecService
{
    // $600 through 2025; $2,000 for 2026 under IRC 6041(a) as amended by P.L. 119-21 section 70433; $2,100 for 2027 under Rev. Proc. 2026-35 section 3.52.
    private static readonly (int FromYear, decimal Amount)[] Thresholds = [(int.MinValue, 600m), (2026, 2000m), (2027, 2100m)];

    /// <summary>The payments in a calendar year that make a contractor need a 1099-NEC; a year after the last one announced keeps the last amount until the IRS publishes the next.</summary>
    public static decimal Threshold(int paymentYear) => Thresholds.Last(t => t.FromYear <= paymentYear).Amount;

    /// <summary>The IRS wants a 1099-NEC once a contractor's payments in the year reach the year's threshold.</summary>
    public static bool NeedsForm(decimal amount, int paymentYear) => amount >= Threshold(paymentYear);

    /// <summary>Assembles the return, with one slip for each non-corporate contractor that has a total or a saved amount in the year.</summary>
    public static Form1099NecReturn Build(CompanyData data, int taxYear)
    {
        ArgumentNullException.ThrowIfNull(data);

        var company = data.Settings.Company;

        var result = new Form1099NecReturn
        {
            TaxYear = taxYear,
            PayerName = company.Name,
            PayerAddress = new Models.Common.Address
            {
                Street = company.Address ?? string.Empty,
                City = company.City ?? string.Empty,
                State = company.ProvinceState ?? string.Empty,
                Country = string.IsNullOrWhiteSpace(company.Country) ? "USA" : company.Country,
                ZipCode = company.PostalCode ?? string.Empty,
            },
            PayerEin = company.Ein ?? string.Empty,
            PayerPhone = company.PayrollContactPhone ?? company.Phone ?? string.Empty,
        };

        foreach (var total in ContractorTotals.ForYear(data, taxYear))
        {
            var supplier = total.Supplier;
            var name = ContractorDetails.DisplayName(supplier);

            if (supplier.ContractorKind == ContractorKind.Corporation)
            {
                result.LeftOutCorporations.Add(name);
                continue;
            }

            var saved = ContractorTotals.SavedAmount(data, supplier.Id, taxYear);

            var slip = new Form1099NecSlip
            {
                SupplierId = supplier.Id,
                Kind = supplier.ContractorKind,
                Address = supplier.Address,
                Tin = supplier.TaxNumber,
                WorkedAmount = total.Amount,
                Compensation = saved ?? total.Amount,
                IsEdited = saved != null,
                PendingPayments = total.PendingPayments,
                DisplayName = name,
            };

            if (supplier.ContractorKind == ContractorKind.Person)
            {
                slip.GivenName = supplier.TaxGivenName;
                slip.Surname = supplier.TaxSurname;
            }
            else
            {
                slip.BusinessName = ContractorDetails.LegalName(supplier);
            }

            result.Slips.Add(slip);
        }

        return result;
    }

    /// <summary>Everything that would make the IRS reject the forms passed in, or make them wrong.</summary>
    public static List<T4Problem> Validate(Form1099NecReturn r)
    {
        ArgumentNullException.ThrowIfNull(r);

        var problems = new List<T4Problem>();

        if (r.PayerEin.Count(char.IsAsciiDigit) != 9)
        {
            problems.Add(new T4Problem("Add your company's EIN (9 digits). It goes on every 1099-NEC.", T4ProblemField.Ein));
        }

        if (r.PayerPhone.Count(char.IsAsciiDigit) < 10)
        {
            problems.Add(new T4Problem("Add a phone number your contractors can call with questions. The IRS requires it on their copy.", T4ProblemField.ContactPhone));
        }

        if (string.IsNullOrWhiteSpace(r.PayerName) || string.IsNullOrWhiteSpace(r.PayerAddress.Street)
            || string.IsNullOrWhiteSpace(r.PayerAddress.City))
        {
            problems.Add("Add your company's name and address in Settings. They go on every 1099-NEC.");
        }

        foreach (var slip in r.Slips)
        {
            var name = slip.DisplayName;

            if (string.IsNullOrWhiteSpace(slip.Address.Street) || string.IsNullOrWhiteSpace(slip.Address.City))
            {
                problems.Add($"{name}: add their address on the supplier form.");
            }

            if (slip.Kind == ContractorKind.Person && string.IsNullOrWhiteSpace(slip.Surname))
            {
                problems.Add($"{name}: add their last name in the Contractor section of the supplier form.");
            }

            if (ContractorDetails.Check(slip.Tin, slip.Kind, unitedStates: true) == TaxNumberIssue.NotNineDigits)
            {
                problems.Add($"{name}: an SSN or EIN has 9 digits. Check it on the supplier form.");
            }

            if (slip.Compensation <= 0m)
            {
                problems.Add($"{name}: the amount must be more than $0.");
            }
        }

        return problems.Distinct().ToList();
    }

    /// <summary>Things worth knowing before filing that do not stop it.</summary>
    public static List<string> Warnings(Form1099NecReturn r)
    {
        ArgumentNullException.ThrowIfNull(r);

        var warnings = new List<string>();

        foreach (var slip in r.Slips)
        {
            if (ContractorDetails.Check(slip.Tin, slip.Kind, unitedStates: true) == TaxNumberIssue.Missing)
            {
                warnings.Add($"{slip.DisplayName}: no SSN or EIN. Ask them to fill in a Form W-9.");
            }

            if (slip.PendingPayments > 0)
            {
                warnings.Add(slip.PendingPayments == 1
                    ? $"{slip.DisplayName}: 1 payment is waiting for an exchange rate and isn't counted yet."
                    : $"{slip.DisplayName}: {slip.PendingPayments} payments are waiting for an exchange rate and aren't counted yet.");
            }
        }

        foreach (var name in r.LeftOutCorporations)
        {
            warnings.Add($"{name} is a corporation, so they don't get a 1099-NEC.");
        }

        if (r.Slips.Count >= 10)
        {
            warnings.Add("With 10 or more forms, the IRS requires you to file electronically through IRIS.");
        }

        return warnings;
    }
}
