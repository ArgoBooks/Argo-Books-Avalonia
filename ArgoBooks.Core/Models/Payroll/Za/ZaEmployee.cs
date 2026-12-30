namespace ArgoBooks.Core.Models.Payroll.Za;

/// <summary>The South Africa-only details of an employee. Null for every other country.</summary>
public class ZaEmployee
{
    /// <summary>The 13-digit South African identity number, which the IRP5 and the UIF declaration carry.</summary>
    [JsonPropertyName("idNumber")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? IdNumber { get; set; }

    /// <summary>The passport number of an employee who has no South African identity number.</summary>
    [JsonPropertyName("passportNumber")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? PassportNumber { get; set; }

    /// <summary>The employee's SARS income tax reference number.</summary>
    [JsonPropertyName("incomeTaxNumber")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? IncomeTaxNumber { get; set; }

    /// <summary>The account the employee is paid into.</summary>
    [JsonPropertyName("bankAccountNumber")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? BankAccountNumber { get; set; }

    #region Details

    [JsonPropertyName("surname")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Surname { get; set; }

    /// <summary>The first names; the shared <see cref="Employee.Name"/> holds them followed by the surname.</summary>
    [JsonPropertyName("firstNames")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? FirstNames { get; set; }

    /// <summary>Letters only, as the IRP5 allows, filled from the first names and editable.</summary>
    [JsonPropertyName("initials")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Initials { get; set; }

    [JsonPropertyName("identity")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public ZaIdentityKind Identity { get; set; }

    /// <summary>The three-letter code of the country that issued the passport.</summary>
    [JsonPropertyName("passportCountry")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? PassportCountry { get; set; }

    /// <summary>The asylum seeker permit number.</summary>
    [JsonPropertyName("permitNumber")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? PermitNumber { get; set; }

    /// <summary>Read from the ID number when there is one, typed otherwise.</summary>
    [JsonPropertyName("dateOfBirth")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? DateOfBirth { get; set; }

    /// <summary>A director or close corporation member, counted apart from the employees on the COIDA return.</summary>
    [JsonPropertyName("director")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Director { get; set; }

    [JsonPropertyName("jobTitle")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? JobTitle { get; set; }

    [JsonPropertyName("email")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Email { get; set; }

    [JsonPropertyName("cellNumber")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? CellNumber { get; set; }

    /// <summary>The business telephone number the IRP5 needs; null uses the employer's number.</summary>
    [JsonPropertyName("workNumber")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? WorkNumber { get; set; }

    /// <summary>The home address.</summary>
    [JsonIgnore]
    public ZaAddress Residential { get; set; } = new();

    [JsonPropertyName("postalKind")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public ZaPostalKind PostalKind { get; set; }

    /// <summary>The postal address when <see cref="PostalKind"/> is not the home address.</summary>
    [JsonPropertyName("postal")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ZaPostalAddress? Postal { get; set; }

    [JsonPropertyName("bankAccountType")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public ZaBankAccountType BankAccountType { get; set; }

    /// <summary>The bank's six-digit branch code.</summary>
    [JsonPropertyName("branchCode")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? BranchCode { get; set; }

    [JsonPropertyName("bankName")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? BankName { get; set; }

    [JsonPropertyName("accountHolder")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? AccountHolder { get; set; }

    [JsonIgnore]
    public ZaHolderRelationship HolderRelationship { get; set; } = ZaHolderRelationship.Own;

    #endregion

    #region Pay

    /// <summary>Each pay rate with the day it starts, the newest also kept in <see cref="Employee.PayRate"/>; empty when the pay has never changed, so that rate applies throughout.</summary>
    [JsonIgnore]
    public List<ZaPayChange> PayChanges { get; set; } = [];

    /// <summary>Working days a week, which leave builds from and a day without pay is worked out on; the ordinary hours a week are <see cref="Employee.StandardHoursPerWeek"/>.</summary>
    [JsonIgnore]
    public decimal DaysPerWeek { get; set; } = 5m;

    /// <summary>Normally works Sundays, so Sunday work is paid at one and a half times instead of double.</summary>
    [JsonPropertyName("worksSundays")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool WorksSundays { get; set; }

    [JsonIgnore]
    public List<ZaFixedAllowance> Allowances { get; set; } = [];

    [JsonPropertyName("companyCar")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ZaCompanyCar? CompanyCar { get; set; }

    [JsonIgnore]
    public List<ZaStaffLoan> Loans { get; set; } = [];

    /// <summary>Retirement funds and unions, each with the employee's and the business's contributions.</summary>
    [JsonIgnore]
    public List<ZaFundMembership> Funds { get; set; } = [];

    [JsonPropertyName("medicalAid")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ZaMedicalAid? MedicalAid { get; set; }

    [JsonIgnore]
    public ZaTaxSettings Tax { get; set; } = new();

    [JsonIgnore]
    public ZaUifSettings Uif { get; set; } = new();

    [JsonIgnore]
    public ZaEtiSettings Eti { get; set; } = new();

    /// <summary>The minimum wage the employee's ordinary hourly pay is checked against.</summary>
    [JsonIgnore]
    public ZaWageMeasure Minimum { get; set; } = new();

    /// <summary>Unused annual leave on <see cref="LeaveStartDate"/>; the balance adds what each pay builds and takes off what each pay records.</summary>
    [JsonPropertyName("leaveDaysAtStart")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public decimal LeaveDaysAtStart { get; set; }

    [JsonPropertyName("leaveStartDate")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? LeaveStartDate { get; set; }

    [JsonPropertyName("beforeArgo")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ZaBeforeArgo? BeforeArgo { get; set; }

    [JsonPropertyName("leaving")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ZaLeaving? Leaving { get; set; }

    #endregion

    #region File

    // Each part left as a new employee starts stays out of the file, so an employee who uses none of them saves nothing extra.
    [JsonInclude]
    [JsonPropertyName("residential")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    private ZaAddress? ResidentialJson { get => Residential == new ZaAddress() ? null : Residential; set => Residential = value ?? new(); }

    [JsonInclude]
    [JsonPropertyName("holderRelationship")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    private ZaHolderRelationship? HolderRelationshipJson
    {
        get => HolderRelationship == ZaHolderRelationship.Own ? null : HolderRelationship;
        set => HolderRelationship = value ?? ZaHolderRelationship.Own;
    }

    [JsonInclude]
    [JsonPropertyName("payChanges")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    private List<ZaPayChange>? PayChangesJson { get => PayChanges.Count == 0 ? null : PayChanges; set => PayChanges = value ?? []; }

    [JsonInclude]
    [JsonPropertyName("daysPerWeek")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    private decimal? DaysPerWeekJson { get => DaysPerWeek == 5m ? null : DaysPerWeek; set => DaysPerWeek = value ?? 5m; }

    [JsonInclude]
    [JsonPropertyName("allowances")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    private List<ZaFixedAllowance>? AllowancesJson { get => Allowances.Count == 0 ? null : Allowances; set => Allowances = value ?? []; }

    [JsonInclude]
    [JsonPropertyName("loans")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    private List<ZaStaffLoan>? LoansJson { get => Loans.Count == 0 ? null : Loans; set => Loans = value ?? []; }

    [JsonInclude]
    [JsonPropertyName("funds")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    private List<ZaFundMembership>? FundsJson { get => Funds.Count == 0 ? null : Funds; set => Funds = value ?? []; }

    [JsonInclude]
    [JsonPropertyName("tax")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    private ZaTaxSettings? TaxJson { get => Tax == new ZaTaxSettings() ? null : Tax; set => Tax = value ?? new(); }

    [JsonInclude]
    [JsonPropertyName("uif")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    private ZaUifSettings? UifJson { get => Uif == new ZaUifSettings() ? null : Uif; set => Uif = value ?? new(); }

    [JsonInclude]
    [JsonPropertyName("eti")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    private ZaEtiSettings? EtiJson { get => Eti == new ZaEtiSettings() ? null : Eti; set => Eti = value ?? new(); }

    [JsonInclude]
    [JsonPropertyName("minimum")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    private ZaWageMeasure? MinimumJson { get => Minimum == new ZaWageMeasure() ? null : Minimum; set => Minimum = value ?? new(); }

    #endregion
}
