using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Za;

namespace ArgoBooks.Core.Services.Payroll.Za;

/// <summary>Which pronoun a sentence about the employee uses.</summary>
public enum ZaPronoun
{
    Her,
    His,
    Their,
}

/// <summary>The certificate of service section 42 of the Basic Conditions of Employment Act says a leaver gets.</summary>
/// <param name="Industry">The business's industry as SARS's industry code list describes it, starting in lower case to sit inside a sentence; null when none is set.</param>
/// <param name="Pay">The pay on the last day: a month's salary with the fixed allowances, or the rate an hour for hourly staff.</param>
/// <param name="ReasonCode">The UIF employment status code the person left with, printed only when they asked for the reason; null otherwise.</param>
public sealed record ZaServiceCertificate(
    string EmployerName,
    string EmployerAddress,
    string EmployeeName,
    string? Industry,
    DateTime? StartDate,
    DateTime? LastDay,
    string? JobTitle,
    decimal Pay,
    bool PaidByTheHour,
    ZaPronoun Pronoun,
    string? ReasonCode)
{
    /// <param name="withReason">The employee asked for the reason they left to be on the certificate.</param>
    public static ZaServiceCertificate For(CompanyData data, Employee employee, bool withReason)
    {
        ZaEmployee za = employee.Za ?? new ZaEmployee();
        DateTime? lastDay = (za.Leaving?.LastDay ?? employee.EndDate)?.Date;
        DateTime payDay = lastDay ?? employee.StartDate?.Date ?? DateTime.Today;
        bool hourly = employee.PayType == PayType.Hourly;
        string? sic = data.Settings.Company.ZaPayroll?.Sic7Code?.Trim();
        string? industry = ZaSicCodes.All.FirstOrDefault(c => c.Code == sic).Description;

        return new ZaServiceCertificate(
            data.Settings.Company.Name,
            ZaPayslips.AddressLine(data.Settings.Company),
            employee.Name.Trim(),
            industry is { Length: > 1 } && char.IsLower(industry[1]) ? char.ToLowerInvariant(industry[0]) + industry[1..] : industry,
            employee.StartDate?.Date,
            lastDay,
            string.IsNullOrWhiteSpace(za.JobTitle) ? null : za.JobTitle.Trim(),
            hourly ? ZaPayslips.RateOn(employee, payDay) : ZaUi19.RegularMonthlyPay(employee, payDay),
            hourly,
            PronounFor(za),
            withReason && za.Leaving is { Status: { } status } && !string.IsNullOrWhiteSpace(status) ? status.Trim() : null);
    }

    /// <summary>The pronoun a valid SA ID number gives in its seventh to tenth digits, under 5000 for a woman; anyone else gets "their".</summary>
    public static ZaPronoun PronounFor(ZaEmployee za)
    {
        string id = za.IdNumber?.Trim() ?? string.Empty;
        if (za.Identity != ZaIdentityKind.SaId || !ZaIdNumbers.IsValidIdNumber(id))
        {
            return ZaPronoun.Their;
        }

        return id[6] < '5' ? ZaPronoun.Her : ZaPronoun.His;
    }
}
