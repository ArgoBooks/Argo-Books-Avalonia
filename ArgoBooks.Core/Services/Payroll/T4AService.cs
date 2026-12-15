using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Services.Contractors;

namespace ArgoBooks.Core.Services.Payroll;

/// <summary>Builds and checks a year's T4A return for contractors.</summary>
public static class T4AService
{
    /// <summary>CRA wants a slip once a contractor is paid more than $500.</summary>
    public static bool NeedsSlip(decimal amount) => amount > 500m;

    /// <summary>Assembles the return, with one slip for each contractor that has a total or a saved amount in the year.</summary>
    public static T4AReturn Build(CompanyData data, int taxYear)
    {
        ArgumentNullException.ThrowIfNull(data);

        var company = data.Settings.Company;

        var t4a = new T4AReturn
        {
            TaxYear = taxYear,
            PayrollAccountNumber = company.PayrollAccountNumber ?? string.Empty,
            PayerName = company.Name,
            PayerAddress = new Models.Common.Address
            {
                Street = company.Address ?? string.Empty,
                City = company.City ?? string.Empty,
                State = company.ProvinceState ?? string.Empty,
                Country = string.IsNullOrWhiteSpace(company.Country) ? "CAN" : company.Country,
                ZipCode = company.PostalCode ?? string.Empty,
            },
            ContactName = company.PayrollContactName ?? string.Empty,
            ContactPhone = company.PayrollContactPhone ?? company.Phone ?? string.Empty,
            ContactEmail = company.PayrollContactEmail ?? company.Email ?? string.Empty,
            LanguageCode = string.Equals(data.Settings.Localization.Language, "French",
                StringComparison.OrdinalIgnoreCase) ? "F" : "E",
        };

        foreach (var total in ContractorTotals.ForYear(data, taxYear))
        {
            var supplier = total.Supplier;
            var saved = ContractorTotals.SavedAmount(data, supplier.Id, taxYear);

            var slip = new T4ASlip
            {
                SupplierId = supplier.Id,
                Kind = supplier.ContractorKind,
                Address = supplier.Address,
                WorkedAmount = total.Amount,
                Fees = saved ?? total.Amount,
                IsEdited = saved != null,
                PendingPayments = total.PendingPayments,
                DisplayName = ContractorDetails.DisplayName(supplier),
            };

            if (supplier.ContractorKind == ContractorKind.Person)
            {
                var given = supplier.TaxGivenName.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                slip.Surname = supplier.TaxSurname;
                slip.GivenName = given.Length > 0 ? given[0] : string.Empty;
                slip.Initial = given.Length > 1 ? given[1][..1] : string.Empty;
                slip.Sin = supplier.TaxNumber;
            }
            else
            {
                slip.BusinessName = ContractorDetails.LegalName(supplier);
                slip.BusinessNumber = supplier.TaxNumber;
            }

            t4a.Slips.Add(slip);
        }

        return t4a;
    }

    /// <summary>Everything that would make CRA reject the slips passed in, or make them wrong.</summary>
    public static List<T4Problem> Validate(T4AReturn t4a)
    {
        ArgumentNullException.ThrowIfNull(t4a);

        var problems = new List<T4Problem>();

        T4Service.AddPayerProblems(problems, "T4A Summary", t4a.PayrollAccountNumber, t4a.PayerName,
            t4a.PayerAddress, t4a.ContactName, t4a.ContactPhone, t4a.ContactEmail);

        foreach (var slip in t4a.Slips)
        {
            var name = slip.DisplayName;

            if (string.IsNullOrWhiteSpace(slip.Address.Street) || string.IsNullOrWhiteSpace(slip.Address.City))
            {
                problems.Add($"{name}: add their address on the supplier form. CRA needs it on the slip.");
            }

            if (slip.Kind == ContractorKind.Person && string.IsNullOrWhiteSpace(slip.Surname))
            {
                problems.Add($"{name}: add their last name in the Contractor section of the supplier form.");
            }

            var number = slip.Kind == ContractorKind.Person ? slip.Sin : slip.BusinessNumber;
            switch (ContractorDetails.Check(number, slip.Kind, unitedStates: false))
            {
                case TaxNumberIssue.BadSin:
                    problems.Add($"{name}: {number} isn't a valid SIN. Check it on the supplier form.");
                    break;
                case TaxNumberIssue.PartialBusinessNumber:
                    problems.Add($"{name}: enter all 15 characters of the business number, such as 123456789RT0001, not just the first 9 digits.");
                    break;
                case TaxNumberIssue.BadBusinessNumber:
                    problems.Add($"{name}: a business number looks like 123456789RT0001. Check it on the supplier form.");
                    break;
            }

            if (slip.Fees <= 0m)
            {
                problems.Add($"{name}: the slip amount must be more than $0.");
            }
        }

        return problems.Distinct().ToList();
    }

    /// <summary>Things worth knowing before filing that do not stop it.</summary>
    public static List<string> Warnings(T4AReturn t4a)
    {
        ArgumentNullException.ThrowIfNull(t4a);

        var warnings = new List<string>();

        foreach (var slip in t4a.Slips)
        {
            var number = slip.Kind == ContractorKind.Person ? slip.Sin : slip.BusinessNumber;
            if (ContractorDetails.Check(number, slip.Kind, unitedStates: false) == TaxNumberIssue.Missing)
            {
                warnings.Add($"{slip.DisplayName}: no SIN or business number. You can file without it, but CRA can charge $100 if you didn't make a reasonable effort to get it.");
            }

            if (slip.PendingPayments > 0)
            {
                warnings.Add($"{slip.DisplayName}: {slip.PendingPayments} payment(s) are waiting for an exchange rate and aren't counted yet.");
            }
        }

        if (t4a.Slips.Count > 5)
        {
            warnings.Add("With more than 5 T4A slips, CRA requires you to file electronically. Use Export for filing.");
        }

        return warnings;
    }
}
