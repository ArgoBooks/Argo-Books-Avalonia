namespace ArgoBooks.Core.Models.Payroll.Ie;

/// <summary>A Revenue Payroll Notification: the tax credits, rate bands, USC, LPT and PRSI class Revenue tells the employer to use for one employment, named as Revenue's RPN data items name them.</summary>
public class IeRpn
{
    [JsonPropertyName("rpnNumber")]
    public string RpnNumber { get; set; } = string.Empty;

    [JsonPropertyName("taxYear")]
    public int TaxYear { get; set; }

    [JsonPropertyName("ppsn")]
    public string Ppsn { get; set; } = string.Empty;

    /// <summary>Null when the employee set the job up in myAccount and Revenue has no Employment ID for it yet.</summary>
    [JsonPropertyName("employmentId")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? EmploymentId { get; set; }

    [JsonPropertyName("employerReference")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? EmployerReference { get; set; }

    [JsonPropertyName("firstName")]
    public string FirstName { get; set; } = string.Empty;

    [JsonPropertyName("familyName")]
    public string FamilyName { get; set; } = string.Empty;

    /// <summary>The PPSN Revenue knew the employee by before, which moves the employee to the new one.</summary>
    [JsonPropertyName("previousPpsn")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? PreviousPpsn { get; set; }

    /// <summary>The first day the RPN applies: 1 January for a cumulative RPN, the issue date for a week 1 RPN.</summary>
    [JsonPropertyName("effectiveDate")]
    public DateTime EffectiveDate { get; set; }

    [JsonPropertyName("endDate")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? EndDate { get; set; }

    [JsonPropertyName("issueDate")]
    public DateTime IssueDate { get; set; }

    [JsonPropertyName("basis")]
    public IeTaxBasis Basis { get; set; }

    /// <summary>Revenue has an exclusion order on file, so no income tax is deducted.</summary>
    [JsonPropertyName("exclusionOrder")]
    public bool ExclusionOrder { get; set; }

    [JsonPropertyName("yearlyTaxCredits")]
    public decimal YearlyTaxCredits { get; set; }

    /// <summary>The income tax rates in Revenue's index order, each with its yearly cut-off; the highest has none.</summary>
    [JsonPropertyName("taxRates")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<IeRateBand> TaxRates { get; set; } = [];

    /// <summary>The yearly standard rate cut-off, the first tax rate's cut-off.</summary>
    [JsonIgnore]
    public decimal YearlyStandardRateCutOff => TaxRates.Count > 0 ? TaxRates[0].YearlyCutOff ?? 0m : 0m;

    /// <summary>Pay for income tax from earlier employments this tax year, which a cumulative RPN adds to this job's.</summary>
    [JsonPropertyName("payForIncomeTaxToDate")]
    public decimal PayForIncomeTaxToDate { get; set; }

    [JsonPropertyName("incomeTaxDeductedToDate")]
    public decimal IncomeTaxDeductedToDate { get; set; }

    [JsonPropertyName("uscStatus")]
    public IeUscStatus UscStatus { get; set; }

    /// <summary>The USC rates in Revenue's index order, each with its yearly cut-off; the highest has none.</summary>
    [JsonPropertyName("uscRates")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<IeRateBand> UscRates { get; set; } = [];

    [JsonPropertyName("payForUscToDate")]
    public decimal PayForUscToDate { get; set; }

    [JsonPropertyName("uscDeductedToDate")]
    public decimal UscDeductedToDate { get; set; }

    /// <summary>The Local Property Tax to deduct through payroll for the year.</summary>
    [JsonPropertyName("lptToDeduct")]
    public decimal LptToDeduct { get; set; }

    /// <summary>The Department of Social Protection has exempted the employee from Irish PRSI.</summary>
    [JsonPropertyName("prsiExempt")]
    public bool PrsiExempt { get; set; }

    /// <summary>The PRSI class and subclass Revenue says to move the employee to, as sent, such as "A1"; null when the RPN carries none.</summary>
    [JsonPropertyName("prsiClass")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? PrsiClass { get; set; }

    /// <summary>The employee draws the State Pension (Contributory), which puts them on PRSI Class J.</summary>
    [JsonPropertyName("statePensionContributory")]
    public bool StatePensionContributory { get; set; }

    [JsonPropertyName("employmentStartDate")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? EmploymentStartDate { get; set; }

    /// <summary>The day Revenue has the employment ending, which asks whether the employee has left.</summary>
    [JsonPropertyName("employmentCessationDate")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? EmploymentCessationDate { get; set; }

    [JsonPropertyName("importedAt")]
    public DateTime ImportedAt { get; set; }

    [JsonPropertyName("sourceFileName")]
    public string SourceFileName { get; set; } = string.Empty;

    /// <summary>A copy whose lists and entries are its own.</summary>
    public IeRpn Copy()
    {
        var copy = (IeRpn)MemberwiseClone();
        copy.TaxRates = [.. TaxRates.Select(r => r.Copy())];
        copy.UscRates = [.. UscRates.Select(r => r.Copy())];
        return copy;
    }
}

/// <summary>One income tax or USC rate and the yearly cut-off it applies up to; the highest band has no cut-off.</summary>
public class IeRateBand
{
    /// <summary>The rate as a percent, such as 20.</summary>
    [JsonPropertyName("rate")]
    public decimal Rate { get; set; }

    [JsonPropertyName("yearlyCutOff")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public decimal? YearlyCutOff { get; set; }

    public IeRateBand Copy() => new() { Rate = Rate, YearlyCutOff = YearlyCutOff };
}
