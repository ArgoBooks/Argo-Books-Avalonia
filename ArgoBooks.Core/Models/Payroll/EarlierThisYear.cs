using ArgoBooks.Core.Models.Payroll.Us;

namespace ArgoBooks.Core.Models.Payroll;

/// <summary>Year-to-date figures from payroll run before the business started using Argo Books.</summary>
public class EarlierThisYear
{
    [JsonPropertyName("year")]
    public int Year { get; set; }

    [JsonPropertyName("paidThrough")]
    public DateTime PaidThrough { get; set; }

    [JsonPropertyName("grossPay")]
    public decimal GrossPay { get; set; }

    [JsonPropertyName("pensionableEarnings")]
    public decimal PensionableEarnings { get; set; }

    [JsonPropertyName("insurableEarnings")]
    public decimal InsurableEarnings { get; set; }

    [JsonPropertyName("cpp")]
    public decimal Cpp { get; set; }

    [JsonPropertyName("cpp2")]
    public decimal Cpp2 { get; set; }

    [JsonPropertyName("ei")]
    public decimal Ei { get; set; }

    [JsonPropertyName("qpip")]
    public decimal Qpip { get; set; }

    [JsonPropertyName("federalTax")]
    public decimal FederalTax { get; set; }

    [JsonPropertyName("provincialTax")]
    public decimal ProvincialTax { get; set; }

    [JsonPropertyName("usTaxes")]
    public List<UsTaxAmount> UsTaxes { get; set; } = [];

    [JsonPropertyName("usDeductions")]
    public List<UsDeductionAmount> UsDeductions { get; set; } = [];

    /// <summary>What the employer paid into the employee's HSA, which counts toward the HSA limit and W-2 box 12 W.</summary>
    [JsonPropertyName("usEmployerHsa")]
    public decimal EmployerHsa { get; set; }

    /// <summary>The qualified overtime premium, the half of time and a half, for W-2 box 12 TT.</summary>
    [JsonPropertyName("usQualifiedOvertime")]
    public decimal QualifiedOvertime { get; set; }

    /// <summary>All tips reported, for W-2 box 12 TP.</summary>
    [JsonPropertyName("usTipsReported")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public decimal UsTipsReported { get; set; }

    /// <summary>Tips that counted for Social Security, for W-2 box 7.</summary>
    [JsonPropertyName("usSocialSecurityTips")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public decimal UsSocialSecurityTips { get; set; }

    /// <summary>Social Security on tips never collected, for W-2 box 12 A.</summary>
    [JsonPropertyName("usUncollectedSocialSecurity")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public decimal UsUncollectedSocialSecurity { get; set; }

    /// <summary>Medicare on tips never collected, for W-2 box 12 B.</summary>
    [JsonPropertyName("usUncollectedMedicare")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public decimal UsUncollectedMedicare { get; set; }

    /// <summary>True when each state unemployment row keeps the employee's share in Withheld and the employer's in Employer, as the employee window saves them.</summary>
    [JsonPropertyName("usSharesApart")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool UsSharesApart { get; set; }

    /// <summary>The part of these figures paid from the start of PaidThrough's quarter, which that quarter's returns report; null when it wasn't asked, and then the whole amount counts in that quarter.</summary>
    [JsonPropertyName("usQuarter")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public UsEarlierQuarter? UsQuarter { get; set; }

    /// <summary>What the employee paid of a row's tax.</summary>
    public decimal EmployeeShare(UsTaxAmount amount) => EmployerPaysAll(amount) ? 0m : amount.Withheld;

    /// <summary>What the employer paid of a row's tax.</summary>
    public decimal EmployerShare(UsTaxAmount amount) => EmployerPaysAll(amount) ? amount.Withheld : amount.Employer;

    // FUTA's one figure is the employer's, and so is a lone state unemployment figure in a file without UsSharesApart.
    private bool EmployerPaysAll(UsTaxAmount amount) =>
        amount.Code == "futa" || (!UsSharesApart && amount.Employer == 0m && amount.Code.StartsWith("sui:", StringComparison.Ordinal));

    /// <summary>A copy that shares nothing, so an undo snapshot cannot change when the form does.</summary>
    public EarlierThisYear Clone() => new()
    {
        Year = Year,
        PaidThrough = PaidThrough,
        GrossPay = GrossPay,
        PensionableEarnings = PensionableEarnings,
        InsurableEarnings = InsurableEarnings,
        Cpp = Cpp,
        Cpp2 = Cpp2,
        Ei = Ei,
        Qpip = Qpip,
        FederalTax = FederalTax,
        ProvincialTax = ProvincialTax,
        UsTaxes = UsTaxes.Select(t => new UsTaxAmount { Code = t.Code, TaxableWages = t.TaxableWages, Withheld = t.Withheld, Employer = t.Employer })
            .ToList(),
        UsDeductions = UsDeductions.Select(d => new UsDeductionAmount { Kind = d.Kind, Amount = d.Amount }).ToList(),
        EmployerHsa = EmployerHsa,
        QualifiedOvertime = QualifiedOvertime,
        UsTipsReported = UsTipsReported,
        UsSocialSecurityTips = UsSocialSecurityTips,
        UsUncollectedSocialSecurity = UsUncollectedSocialSecurity,
        UsUncollectedMedicare = UsUncollectedMedicare,
        UsSharesApart = UsSharesApart,
        UsQuarter = UsQuarter?.Clone(),
    };
}

/// <summary>Gross pay and taxes from the earlier figures that were paid in the quarter they end in.</summary>
public class UsEarlierQuarter
{
    [JsonPropertyName("grossPay")]
    public decimal GrossPay { get; set; }

    [JsonPropertyName("usTaxes")]
    public List<UsTaxAmount> UsTaxes { get; set; } = [];

    /// <summary>All tips reported, for W-2 box 12 TP.</summary>
    [JsonPropertyName("usTipsReported")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public decimal UsTipsReported { get; set; }

    /// <summary>Tips that counted for Social Security, for W-2 box 7.</summary>
    [JsonPropertyName("usSocialSecurityTips")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public decimal UsSocialSecurityTips { get; set; }

    /// <summary>Social Security on tips never collected, for W-2 box 12 A.</summary>
    [JsonPropertyName("usUncollectedSocialSecurity")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public decimal UsUncollectedSocialSecurity { get; set; }

    /// <summary>Medicare on tips never collected, for W-2 box 12 B.</summary>
    [JsonPropertyName("usUncollectedMedicare")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public decimal UsUncollectedMedicare { get; set; }

    public UsEarlierQuarter Clone() => new()
    {
        GrossPay = GrossPay,
        UsTipsReported = UsTipsReported,
        UsSocialSecurityTips = UsSocialSecurityTips,
        UsUncollectedSocialSecurity = UsUncollectedSocialSecurity,
        UsUncollectedMedicare = UsUncollectedMedicare,
        UsTaxes = UsTaxes.Select(t => new UsTaxAmount { Code = t.Code, TaxableWages = t.TaxableWages, Withheld = t.Withheld, Employer = t.Employer })
            .ToList(),
    };
}

/// <summary>One US tax's year-to-date figures.</summary>
public class UsTaxAmount
{
    [JsonPropertyName("code")]
    public string Code { get; set; } = string.Empty;

    [JsonPropertyName("taxableWages")]
    public decimal TaxableWages { get; set; }

    /// <summary>The employee's share; <see cref="EarlierThisYear.EmployeeShare"/> says when it is the employer's instead, as for FUTA.</summary>
    [JsonPropertyName("withheld")]
    public decimal Withheld { get; set; }

    /// <summary>The employer's share, such as a state program's or state unemployment's.</summary>
    [JsonPropertyName("employer")]
    public decimal Employer { get; set; }
}

/// <summary>One US deduction's year-to-date amount.</summary>
public class UsDeductionAmount
{
    [JsonPropertyName("kind")]
    public UsDeductionKind Kind { get; set; }

    [JsonPropertyName("amount")]
    public decimal Amount { get; set; }
}
