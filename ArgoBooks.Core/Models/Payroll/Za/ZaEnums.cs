namespace ArgoBooks.Core.Models.Payroll.Za;

/// <summary>What proves who an employee is, which sets the certificate's nature of person: A for an ID or passport, M for an asylum seeker, R for a refugee.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ZaIdentityKind
{
    SaId,
    Passport,
    AsylumSeeker,
    Refugee,
}

/// <summary>Where the employee's post goes; the certificate's postal address indicator 3288 is this value plus one.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ZaPostalKind
{
    SameAsResidential,
    PoBox,
    Street,
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ZaBoxKind
{
    PoBox,
    PrivateBag,
}

/// <summary>The kind of account pay goes into, numbered as certificate code 3240 numbers them.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ZaBankAccountType
{
    /// <summary>Not paid by electronic transfer, so the certificate carries no bank details.</summary>
    NotElectronic = 0,
    Current = 1,
    Savings = 2,
    Transmission = 3,
}

/// <summary>Whose account pay goes into, numbered as certificate code 3246 numbers them.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ZaHolderRelationship
{
    Own = 1,
    Joint = 2,
    ThirdParty = 3,
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ZaAllowanceKind
{
    Travel,
    CellPhone,
    OtherTaxable,
    OtherNotTaxable,
}

/// <summary>Whether a fund contribution is a percentage of salary or a fixed amount a month.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ZaFundBasis
{
    PercentOfSalary,
    AmountPerMonth,
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ZaFundKind
{
    Pension,
    Provident,
    RetirementAnnuity,
    MedicalAid,
    UnionOrCouncil,
}

/// <summary>How an employee's PAYE is worked out.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ZaTaxMethod
{
    /// <summary>SARS's tax tables, worked by the statutory formula.</summary>
    Tables,

    /// <summary>25% of pay, or nothing for at least 5 hours a day at under the casual daily limit.</summary>
    Casual,

    /// <summary>A SARS directive's fixed percentage of pay, with no medical tax credit.</summary>
    DirectivePercent,

    /// <summary>A SARS directive's fixed amount a pay.</summary>
    DirectiveAmount,

    /// <summary>A non-resident non-executive director, 25% of pay until SARS gives a directive.</summary>
    NonResidentDirector,
}

/// <summary>Which minimum wage an employee's ordinary hourly pay is checked against.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ZaWageMeasureKind
{
    National,

    /// <summary>The Expanded Public Works Programme rate.</summary>
    PublicWorks,

    /// <summary>A sectoral or learnership minimum the employer types in.</summary>
    Own,
}

/// <summary>Which way a pay day that falls on a weekend or public holiday moves.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ZaPayDayMove
{
    WorkingDayBefore,
    WorkingDayAfter,
}

/// <summary>An IRP5, for pay that had tax taken, or an IT3(a), for pay that had none.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ZaCertificateKind
{
    Irp5,
    It3a,
}

/// <summary>A one-off amount typed on a pay run.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ZaOneOffKind
{
    Bonus,
    Commission,
    BackPay,
    Advance,
    OtherPay,
    OtherNotTaxable,
}

/// <summary>What a pay item is, which decides how it is taxed and the certificate code it goes under.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ZaPayItemKind
{
    Salary,
    Wages,
    Overtime,
    Sunday,
    PublicHoliday,

    /// <summary>Pay taken off for days not worked, a negative amount.</summary>
    DaysWithoutPay,

    /// <summary>An hourly employee's pay for leave days taken.</summary>
    LeavePay,
    Commission,
    Bonus,
    BackPay,
    Advance,
    OtherPay,
    TravelAllowance,
    CellPhoneAllowance,
    OtherAllowance,
    NotTaxableAllowance,

    /// <summary>Kilometre pay up to SARS's rate, which is not taxed.</summary>
    KilometrePay,

    /// <summary>Kilometre pay above SARS's rate, which is taxed in full.</summary>
    KilometrePayTaxed,
    LoanBenefit,
    CarBenefit,
    MedicalBenefit,
    PensionBenefit,
    ProvidentBenefit,
    AnnuityBenefit,

    /// <summary>Unused annual leave paid on leaving.</summary>
    LeavePayout,
    Severance,
}
