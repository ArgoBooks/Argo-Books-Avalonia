namespace ArgoBooks.Core.Models.Payroll.Ie;

/// <summary>The Ireland-only details of an employee. Null for every other country.</summary>
public class IeEmployee
{
    /// <summary>The first name as Revenue holds it, kept apart from the family name because Revenue's files take them apart.</summary>
    [JsonPropertyName("firstName")]
    public string FirstName { get; set; } = string.Empty;

    [JsonPropertyName("familyName")]
    public string FamilyName { get; set; } = string.Empty;

    /// <summary>The Personal Public Service Number; blank for a new employee who has none yet.</summary>
    [JsonPropertyName("ppsn")]
    public string Ppsn { get; set; } = string.Empty;

    /// <summary>The employer's own id for this employment, which tells two jobs with one PPSN apart.</summary>
    [JsonPropertyName("employmentId")]
    public string EmploymentId { get; set; } = string.Empty;

    /// <summary>The reference Revenue's files carry instead of a PPSN for an employee who has none.</summary>
    [JsonPropertyName("employerReference")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? EmployerReference { get; set; }

    [JsonPropertyName("dateOfBirth")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? DateOfBirth { get; set; }

    [JsonPropertyName("jobTitle")]
    public string JobTitle { get; set; } = string.Empty;

    [JsonPropertyName("director")]
    public IeDirector Director { get; set; }

    /// <summary>Up to three address lines, as Revenue's files take them.</summary>
    [JsonPropertyName("addressLines")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<string> AddressLines { get; set; } = [];

    [JsonPropertyName("county")]
    public string County { get; set; } = string.Empty;

    [JsonPropertyName("eircode")]
    public string Eircode { get; set; } = string.Empty;

    /// <summary>The ISO 3166 alpha-3 code of the country the employee lives in.</summary>
    [JsonPropertyName("country")]
    public string Country { get; set; } = "IRL";

    [JsonPropertyName("email")]
    public string Email { get; set; } = string.Empty;

    [JsonPropertyName("mobile")]
    public string Mobile { get; set; } = string.Empty;

    [JsonPropertyName("paymentMethod")]
    public IePaymentMethod PaymentMethod { get; set; }

    [JsonPropertyName("iban")]
    public string Iban { get; set; } = string.Empty;

    [JsonPropertyName("bic")]
    public string Bic { get; set; } = string.Empty;

    /// <summary>The yearly salary for salaried staff or the hourly rate for hourly staff, each from its date.</summary>
    [JsonPropertyName("salaries")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<IeSalary> Salaries { get; set; } = [];

    [JsonPropertyName("contractedHoursPerWeek")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public decimal? ContractedHoursPerWeek { get; set; }

    [JsonPropertyName("workingDaysPerWeek")]
    public decimal WorkingDaysPerWeek { get; set; } = 5m;

    /// <summary>The hourly rate for overtime; null means one and a half times the hourly rate.</summary>
    [JsonPropertyName("overtimeRate")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public decimal? OvertimeRate { get; set; }

    /// <summary>Paid annual leave days a leave year; null means four working weeks.</summary>
    [JsonPropertyName("annualLeaveDays")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public decimal? AnnualLeaveDays { get; set; }

    [JsonPropertyName("leaveYear")]
    public IeLeaveYear LeaveYear { get; set; }

    /// <summary>The employer provides meals, which count towards the minimum wage at the set rate.</summary>
    [JsonPropertyName("board")]
    public bool Board { get; set; }

    /// <summary>The employer provides lodging, which counts towards the minimum wage at the set rate.</summary>
    [JsonPropertyName("lodging")]
    public bool Lodging { get; set; }

    /// <summary>The latest RPN imported for this employment.</summary>
    [JsonPropertyName("rpn")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IeRpn? Rpn { get; set; }

    /// <summary>The RPN the latest replaced, kept so the window can show what changed.</summary>
    [JsonPropertyName("previousRpn")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IeRpn? PreviousRpn { get; set; }

    [JsonPropertyName("prsiClass")]
    public IePrsiClass PrsiClass { get; set; }

    [JsonPropertyName("prsiExempt")]
    public bool PrsiExempt { get; set; }

    [JsonPropertyName("prsiExemptReason")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IePrsiExemptReason? PrsiExemptReason { get; set; }

    [JsonPropertyName("pensions")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<IePension> Pensions { get; set; } = [];

    [JsonPropertyName("companyCar")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IeCompanyCar? CompanyCar { get; set; }

    [JsonPropertyName("medicalInsurance")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IeMedicalInsurance? MedicalInsurance { get; set; }

    [JsonPropertyName("otherBenefits")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<IeOtherBenefit> OtherBenefits { get; set; } = [];

    /// <summary>Small benefits given this year, two of which a year may be tax free.</summary>
    [JsonPropertyName("smallBenefits")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<IeSmallBenefit> SmallBenefits { get; set; } = [];

    /// <summary>The employee's latest entry from NAERSA's AEPN; null when the employee isn't enrolled.</summary>
    [JsonPropertyName("aepn")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IeAepnEntry? Aepn { get; set; }

    [JsonPropertyName("earlierThisYear")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<IeEarlierThisYear> EarlierThisYear { get; set; } = [];

    [JsonPropertyName("leaving")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IeLeaving? Leaving { get; set; }

    /// <summary>The salary or hourly rate in force on the day, the latest one from on or before it; zero before the first.</summary>
    public decimal SalaryOn(DateTime day)
    {
        IeSalary? latest = null;
        foreach (var salary in Salaries)
        {
            if (salary.From.Date <= day.Date && (latest == null || salary.From >= latest.From))
                latest = salary;
        }
        return latest?.Amount ?? 0m;
    }

    /// <summary>The figures entered for the tax year, or null when none were.</summary>
    public IeEarlierThisYear? EarlierIn(int taxYear) => EarlierThisYear.FirstOrDefault(e => e.TaxYear == taxYear);

    /// <summary>A copy whose lists and entries are its own.</summary>
    public IeEmployee Copy()
    {
        var copy = (IeEmployee)MemberwiseClone();
        copy.AddressLines = [.. AddressLines];
        copy.Salaries = [.. Salaries.Select(s => s.Copy())];
        copy.Rpn = Rpn?.Copy();
        copy.PreviousRpn = PreviousRpn?.Copy();
        copy.Pensions = [.. Pensions.Select(p => p.Copy())];
        copy.CompanyCar = CompanyCar?.Copy();
        copy.MedicalInsurance = MedicalInsurance?.Copy();
        copy.OtherBenefits = [.. OtherBenefits.Select(b => b.Copy())];
        copy.SmallBenefits = [.. SmallBenefits.Select(b => b.Copy())];
        copy.Aepn = Aepn?.Copy();
        copy.EarlierThisYear = [.. EarlierThisYear.Select(e => e.Copy())];
        copy.Leaving = Leaving?.Copy();
        return copy;
    }
}
