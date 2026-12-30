namespace ArgoBooks.Core.Models.Payroll.India.Rates;

/// <summary>The income tax slabs, rebate, cess and other figures salary TDS is worked out with, for both regimes.</summary>
public class IndiaIncomeTaxRates
{
    /// <summary>The default regime under section 202.</summary>
    [JsonPropertyName("newRegime")]
    public IndiaTaxRegimeRates NewRegime { get; set; } = new();

    /// <summary>The regime an employee may choose instead, with its exemptions and deductions.</summary>
    [JsonPropertyName("oldRegime")]
    public IndiaTaxRegimeRates OldRegime { get; set; } = new();

    /// <summary>The health and education cess, as a fraction of tax plus surcharge.</summary>
    [JsonPropertyName("cessRate")]
    public decimal CessRate { get; set; }

    /// <summary>The least share of each month's salary taken from someone who hasn't given a valid PAN, when they have tax to pay.</summary>
    [JsonPropertyName("noPanRate")]
    public decimal NoPanRate { get; set; }

    /// <summary>The month from which a declared deduction without proof stops counting, such as 1 for the January pay run.</summary>
    [JsonPropertyName("proofsNeededFromMonth")]
    public int ProofsNeededFromMonth { get; set; }

    [JsonPropertyName("oldRegimeClaims")]
    public IndiaOldRegimeClaims OldRegimeClaims { get; set; } = new();

    /// <summary>Where each figure comes from, and whether it was confirmed on an official page.</summary>
    [JsonPropertyName("sources")]
    public List<IndiaRateSource> Sources { get; set; } = [];

    public IndiaTaxRegimeRates For(IndiaTaxRegime regime) => regime == IndiaTaxRegime.Old ? OldRegime : NewRegime;
}

/// <summary>One regime's slabs, standard deduction, rebate and surcharge.</summary>
public class IndiaTaxRegimeRates
{
    /// <summary>The slabs for someone under the first age band, lowest first; each rate applies from its amount up to the next slab's.</summary>
    [JsonPropertyName("slabs")]
    public List<IndiaTaxSlab> Slabs { get; set; } = [];

    /// <summary>Different slabs for older residents, lowest age first. Only the old regime has them.</summary>
    [JsonPropertyName("ageSlabs")]
    public List<IndiaAgeSlabs> AgeSlabs { get; set; } = [];

    /// <summary>Taken off salary, or the whole salary when it is smaller.</summary>
    [JsonPropertyName("standardDeduction")]
    public decimal StandardDeduction { get; set; }

    [JsonPropertyName("rebate")]
    public IndiaTaxRebate Rebate { get; set; } = new();

    /// <summary>The surcharge rates on tax, each from a total income upward, lowest first.</summary>
    [JsonPropertyName("surcharge")]
    public List<IndiaTaxSlab> Surcharge { get; set; } = [];

    /// <summary>The slabs for someone of this age at the end of the tax year.</summary>
    public List<IndiaTaxSlab> SlabsFor(int age) =>
        AgeSlabs.Where(a => age >= a.FromAge).OrderBy(a => a.FromAge).LastOrDefault()?.Slabs ?? Slabs;
}

/// <summary>A rate from an amount upward.</summary>
public class IndiaTaxSlab
{
    [JsonPropertyName("from")]
    public decimal From { get; set; }

    [JsonPropertyName("rate")]
    public decimal Rate { get; set; }
}

/// <summary>Slabs for residents of at least this age, such as 60 for senior citizens.</summary>
public class IndiaAgeSlabs
{
    [JsonPropertyName("fromAge")]
    public int FromAge { get; set; }

    [JsonPropertyName("slabs")]
    public List<IndiaTaxSlab> Slabs { get; set; } = [];
}

/// <summary>The section 156 rebate for residents with a small total income.</summary>
public class IndiaTaxRebate
{
    [JsonPropertyName("incomeUpTo")]
    public decimal IncomeUpTo { get; set; }

    [JsonPropertyName("maximum")]
    public decimal Maximum { get; set; }

    /// <summary>Whether income just over the limit pays no more tax than the amount it is over by.</summary>
    [JsonPropertyName("marginalRelief")]
    public bool MarginalRelief { get; set; }
}

/// <summary>The limits on the exemptions and deductions only the old regime allows.</summary>
public class IndiaOldRegimeClaims
{
    /// <summary>Section 123: PF, PPF, life insurance, ELSS, home-loan principal and the rest, together.</summary>
    [JsonPropertyName("savingsLimit")]
    public decimal SavingsLimit { get; set; }

    /// <summary>Section 124(3): the employee's own NPS contributions.</summary>
    [JsonPropertyName("ownPensionLimit")]
    public decimal OwnPensionLimit { get; set; }

    /// <summary>Section 126: health insurance for the employee and family, and separately for parents.</summary>
    [JsonPropertyName("healthInsuranceLimit")]
    public decimal HealthInsuranceLimit { get; set; }

    /// <summary>The section 126 limit when the person insured is a senior citizen.</summary>
    [JsonPropertyName("healthInsuranceSeniorLimit")]
    public decimal HealthInsuranceSeniorLimit { get; set; }

    /// <summary>Interest on a loan for the home the employee lives in, set against other income.</summary>
    [JsonPropertyName("homeLoanInterestLimit")]
    public decimal HomeLoanInterestLimit { get; set; }

    /// <summary>Rule 279: the share of salary HRA may be exempt up to in the listed cities.</summary>
    [JsonPropertyName("hraHigherRate")]
    public decimal HraHigherRate { get; set; }

    [JsonPropertyName("hraOtherRate")]
    public decimal HraOtherRate { get; set; }

    /// <summary>Rule 279: rent counts only above this share of salary.</summary>
    [JsonPropertyName("hraRentOverSalary")]
    public decimal HraRentOverSalary { get; set; }

    /// <summary>The cities rule 279 lists, with the other names they are often written under.</summary>
    [JsonPropertyName("hraHigherRateCities")]
    public List<string> HraHigherRateCities { get; set; } = [];

    /// <summary>The age from which someone counts as a senior citizen for health insurance.</summary>
    [JsonPropertyName("seniorAge")]
    public int SeniorAge { get; set; }
}

/// <summary>Where a group of figures comes from.</summary>
public class IndiaRateSource
{
    /// <summary>Which figures, from <see cref="IndiaIncomeTaxFigures"/>.</summary>
    [JsonPropertyName("figure")]
    public string Figure { get; set; } = string.Empty;

    [JsonPropertyName("url")]
    public string Url { get; set; } = string.Empty;

    /// <summary>True once the figures were read on an official page; false shows the "confirm before you pay" warning wherever they are used.</summary>
    [JsonPropertyName("checked")]
    public bool Checked { get; set; }
}

/// <summary>The names of the figure groups a source can vouch for, which the tax working records as it uses them.</summary>
public static class IndiaIncomeTaxFigures
{
    public const string NewRegime = "newRegime";
    public const string OldRegime = "oldRegime";
    public const string Cess = "cessRate";
    public const string NoPan = "noPanRate";
    public const string Rounding = "rounding";
    public const string Hra = "hra";
    public const string Savings = "savings";
    public const string OwnPension = "ownPension";
    public const string HealthInsurance = "healthInsurance";
    public const string HomeLoanInterest = "homeLoanInterest";

    public static IReadOnlyList<string> All { get; } =
        [NewRegime, OldRegime, Cess, NoPan, Rounding, Hra, Savings, OwnPension, HealthInsurance, HomeLoanInterest];
}
