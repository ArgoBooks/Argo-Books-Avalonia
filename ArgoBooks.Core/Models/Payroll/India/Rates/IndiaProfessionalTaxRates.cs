namespace ArgoBooks.Core.Models.Payroll.India.Rates;

/// <summary>One version of a state's Professional Tax on salaries, in one of the four shapes the states use.</summary>
public class IndiaProfessionalTaxRates : IndiaStateRates
{
    /// <summary>The most a person can be charged in a year, under Article 276(2) of the Constitution.</summary>
    public const decimal ConstitutionalYearlyLimit = 2_500m;

    /// <summary>The local body an employee is given when their employer typed in its own table from an assessment order.</summary>
    public const string CustomLocalBodyId = "custom";

    public IndiaProfessionalTaxRates()
    {
        Name = "Professional Tax";
    }

    [JsonPropertyName("shape")]
    public IndiaPtShape Shape { get; set; }

    /// <summary>
    /// The bands for everyone the state doesn't treat apart, lowest first. Pay is the month's for monthly bands,
    /// the half-year's for half-yearly bands and the tax year's for yearly bands, and so is each band's amount.
    /// </summary>
    [JsonPropertyName("bands")]
    public List<IndiaPtBand> Bands { get; set; } = [];

    /// <summary>The bands for women, where the state has its own, as Maharashtra does; null when women pay the same.</summary>
    [JsonPropertyName("bandsForWomen")]
    public List<IndiaPtBand>? BandsForWomen { get; set; }

    /// <summary>The months whose pay the tax is taken from, such as August and January in Tamil Nadu; empty for every month.</summary>
    [JsonPropertyName("deductionMonths")]
    public List<int> DeductionMonths { get; set; } = [];

    /// <summary>False when the deduction months were not read on an official page, though the amounts were; null when they stand with the version's own flag.</summary>
    [JsonPropertyName("deductionMonthsChecked")]
    public bool? DeductionMonthsChecked { get; set; }

    /// <summary>For yearly bands, how the year's tax is shared over the deduction months.</summary>
    [JsonPropertyName("spread")]
    public IndiaPtSpread Spread { get; set; }

    /// <summary>For yearly bands, the pay the year's band is chosen on, and so whether a part year is charged by its months.</summary>
    [JsonPropertyName("yearlyPay")]
    public IndiaPtYearlyPay YearlyPay { get; set; }

    /// <summary>True when the pay is rounded to whole rupees before it is banded, for states whose bands read "below 30,001".</summary>
    [JsonPropertyName("roundPay")]
    public bool RoundPay { get; set; }

    /// <summary>The kinds of pay the state leaves out of the wage it bands, as Manipur leaves out house rent, conveyance, travelling, medical and overtime; empty bands all of gross pay.</summary>
    [JsonPropertyName("wageExcludes")]
    public List<IndiaPayKind> WageExcludes { get; set; } = [];

    /// <summary>
    /// For monthly bands, true when a bonus counts as a twelfth of itself in every month of the tax year it is paid in, as Karnataka's s.2(j) Explanation says,
    /// so the bonus month also takes what the earlier months now owe.
    /// </summary>
    [JsonPropertyName("bonusSpreadOverYear")]
    public bool BonusSpreadOverYear { get; set; }

    /// <summary>
    /// The fewest days someone must be employed, in the half-year for half-yearly bands or in the tax year otherwise, to pay anything,
    /// so Karnataka's "120 days or less pay nothing" is 121; null when there is no such rule.
    /// </summary>
    [JsonPropertyName("minimumDaysEmployed")]
    public int? MinimumDaysEmployed { get; set; }

    /// <summary>
    /// An employee whose recorded joining and leaving dates are this many days apart or fewer pays nothing, as Manipur's casual basis of 180 days;
    /// someone with no leaving date pays. Null when there is no such rule.
    /// </summary>
    [JsonPropertyName("shortEngagementDays")]
    public int? ShortEngagementDays { get; set; }

    /// <summary>True when only someone already employed on the first day of the half-year, or of the tax year for other shapes, pays for it, as in Tamil Nadu.</summary>
    [JsonPropertyName("employedOnPeriodStart")]
    public bool EmployedOnPeriodStart { get; set; }

    /// <summary>For half-yearly bands, true when someone who joins after the half-year's deduction month and is liable for it pays from their next pay, as in Puducherry.</summary>
    [JsonPropertyName("joinerPaysFromNextPay")]
    public bool JoinerPaysFromNextPay { get; set; }

    /// <summary>For half-yearly bands, true when someone liable for the half-year who leaves before its deduction month pays from their final pay, as in Kerala and Puducherry.</summary>
    [JsonPropertyName("leaverPaysFromFinalPay")]
    public bool LeaverPaysFromFinalPay { get; set; }

    /// <summary>For half-yearly bands, true when nothing paid in the deduction month moves the tax to the next pay in the half-year, as Tamil Nadu's Rule 277(5).</summary>
    [JsonPropertyName("nilPayTakenFromNextPay")]
    public bool NilPayTakenFromNextPay { get; set; }

    /// <summary>For monthly bands, true when a leaver's last month is charged for the days employed in it, to the nearest rupee, as Gujarat's Explanation II.</summary>
    [JsonPropertyName("leaverLastMonthByDays")]
    public bool LeaverLastMonthByDays { get; set; }

    /// <summary>The age, on the last day of the wage period, from which an employee pays nothing; null when age doesn't exempt.</summary>
    [JsonPropertyName("exemptFromAge")]
    public int? ExemptFromAge { get; set; }

    /// <summary>When set, the age exemption holds only while the yearly pay is at or under this, as Assam's ₹5 lakh.</summary>
    [JsonPropertyName("exemptFromAgeUpToYearlyPay")]
    public decimal? ExemptFromAgeUpToYearlyPay { get; set; }

    /// <summary>When set, only an employee whose taxable salary for the year is over the income-tax nil slab pays, as with Punjab's Development Tax.</summary>
    [JsonPropertyName("incomeTaxPayersOnly")]
    public IndiaPtIncomeTest? IncomeTaxPayersOnly { get; set; }

    /// <summary>The reasons the employee window offers under Exempt for this state, and the only ones that exempt; empty offers and honours every reason.</summary>
    [JsonPropertyName("exemptionReasons")]
    public List<IndiaPtExemptReason> ExemptionReasons { get; set; } = [];

    /// <summary>Reasons offered though nobody has read them on an official page, as Madhya Pradesh's disability exemption, so an employee exempt by one gets the "confirm before you pay" warning.</summary>
    [JsonPropertyName("uncheckedReasons")]
    public List<IndiaPtExemptReason> UncheckedReasons { get; set; } = [];

    /// <summary>Reasons that exempt only while the employee owes no income tax, as West Bengal's disability exemption, judged by <see cref="NoIncomeTaxTest"/>.</summary>
    [JsonPropertyName("reasonsNeedNoIncomeTax")]
    public List<IndiaPtExemptReason> ReasonsNeedNoIncomeTax { get; set; } = [];

    /// <summary>Where income tax starts for <see cref="ReasonsNeedNoIncomeTax"/>: taxable salary over the nil slab owes tax, so a state that counts the rebate writes the rebate's limit as the slab.</summary>
    [JsonPropertyName("noIncomeTaxTest")]
    public IndiaPtIncomeTest? NoIncomeTaxTest { get; set; }

    /// <summary>The local bodies or work locations with their own bands, way of charging or collector; an employee is charged at theirs, or the default one.</summary>
    [JsonPropertyName("localBodies")]
    public List<IndiaPtLocalBody> LocalBodies { get; set; } = [];

    [JsonPropertyName("defaultLocalBody")]
    public string? DefaultLocalBody { get; set; }

    /// <summary>True when an employer may type in its own local body's bands from its assessment order, as in Tamil Nadu and Kerala.</summary>
    [JsonPropertyName("customBandsAllowed")]
    public bool CustomBandsAllowed { get; set; }

    /// <summary>The flat amount a month, for the flat shape.</summary>
    [JsonPropertyName("monthlyAmount")]
    public decimal MonthlyAmount { get; set; }

    /// <summary>For the flat shape, the yearly pay at or under which nothing is taken.</summary>
    [JsonPropertyName("exemptUpToYearlyPay")]
    public decimal? ExemptUpToYearlyPay { get; set; }

    /// <summary>
    /// For the flat shape, the month from which each pay takes everything owed for the tax year so far,
    /// so someone who becomes liable part way through pays the months they missed, as Punjab does in February; null for none.
    /// </summary>
    [JsonPropertyName("catchUpMonth")]
    public int? CatchUpMonth { get; set; }

    /// <summary>A sum for the whole year the employer may choose instead of the monthly amounts, as Punjab's 2,200 or Mizoram's per-band yearly figures.</summary>
    [JsonPropertyName("lumpSum")]
    public IndiaPtLumpSum? LumpSum { get; set; }

    /// <summary>What the business pays each year on its own account, apart from what is taken from salaries, such as Maharashtra's PTEC.</summary>
    [JsonPropertyName("businessOwnTax")]
    public IndiaPtBusinessTax? BusinessOwnTax { get; set; }

    /// <summary>The id of the local body that collects the tax on these figures, once narrowed to one that has its own payee; null when the state's agency does.</summary>
    [JsonIgnore]
    public string? CollectingBodyId { get; private set; }

    /// <summary>The bands that apply to this gender.</summary>
    public List<IndiaPtBand> BandsFor(IndiaGender gender) =>
        gender == IndiaGender.Female && BandsForWomen is { Count: > 0 } ? BandsForWomen : Bands;

    /// <summary>True when an exempt reason is one this version offers but nobody has read on an official page.</summary>
    public bool ReasonUnchecked(IndiaPtExemptReason reason) =>
        UncheckedReasons.Contains(reason) && (ExemptionReasons.Count == 0 || ExemptionReasons.Contains(reason));

    /// <summary>The local body with this id, else the default one, or null when the state has no local bodies.</summary>
    public IndiaPtLocalBody? LocalBodyFor(string? id)
    {
        if (LocalBodies.Count == 0)
        {
            return null;
        }

        return LocalBodies.FirstOrDefault(b => string.Equals(b.Id, id, StringComparison.OrdinalIgnoreCase))
               ?? LocalBodies.FirstOrDefault(b => string.Equals(b.Id, DefaultLocalBody, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// The figures for an employee working at this local body: the state's, with whatever the body sets for itself in their place.
    /// The custom body takes the employer's own bands, when the state allows them and some were typed in, with the rest from the body that assessed the employer.
    /// </summary>
    /// <param name="customBody">The local body the employer picked, whose assessment order its own bands come from and which they are paid to; the default body when none.</param>
    public IndiaProfessionalTaxRates ForLocalBody(string? id, IReadOnlyList<IndiaPtBand>? customBands = null, string? customBody = null)
    {
        bool custom = CustomBandsAllowed && string.Equals(id, CustomLocalBodyId, StringComparison.OrdinalIgnoreCase) && customBands is { Count: > 0 };
        IndiaPtLocalBody? body = LocalBodyFor(custom ? customBody : id);
        if (body == null && !custom)
        {
            return this;
        }

        var rates = (IndiaProfessionalTaxRates)MemberwiseClone();
        rates.LocalBodies = [];
        if (body != null)
        {
            rates.Shape = body.Shape ?? Shape;
            rates.Bands = body.Bands ?? Bands;
            rates.BandsForWomen = body.Bands != null ? body.BandsForWomen : BandsForWomen;
            rates.DeductionMonths = body.DeductionMonths ?? DeductionMonths;
            rates.Spread = body.Spread ?? Spread;
            rates.Checked = Checked && body.Checked != false;
            rates.Sources = body.Sources ?? Sources;
            rates.Dues = body.Dues ?? Dues;
            rates.ExemptionReasons = body.ExemptionReasons ?? ExemptionReasons;
            rates.UncheckedReasons = body.UncheckedReasons ?? UncheckedReasons;
            if (!string.IsNullOrWhiteSpace(body.Payee))
            {
                rates.AgencyName = body.Payee;
                rates.CollectingBodyId = body.Id;
            }
        }

        // The employer's own table stands in for the body's bands, so whether the body's bands were read does not matter.
        if (custom)
        {
            rates.Bands = [.. customBands!];
            rates.BandsForWomen = null;
            rates.Checked = Checked;
        }

        return rates;
    }
}

/// <summary>The four ways states charge Professional Tax on salaries.</summary>
public enum IndiaPtShape
{
    /// <summary>A band on each month's pay, with its own February amount where the state has one, as Maharashtra and Karnataka do.</summary>
    MonthlyBands,

    /// <summary>A band on half a tax year's pay, April to September or October to March, set by the local body and taken in the deduction months, as in Tamil Nadu, Kerala and Puducherry.</summary>
    HalfYearlyByLocalBody,

    /// <summary>A band on the tax year's pay, taken over the deduction months as <see cref="IndiaProfessionalTaxRates.Spread"/> says, as in Madhya Pradesh, Bihar and Jharkhand.</summary>
    YearlyBandsTakenMonthly,

    /// <summary>A flat amount each month for anyone not exempt by yearly pay or income tax, as Punjab's State Development Tax works.</summary>
    MonthlyFlatWithExemption,
}

/// <summary>How a yearly band's tax is shared over the deduction months.</summary>
public enum IndiaPtSpread
{
    /// <summary>Evenly in whole rupees, the last deduction month of the year taking what is left, as Madhya Pradesh's 208 eleven times and 212 in March.</summary>
    EvenOverYear,

    /// <summary>A quarter of the year by the end of each quarter, its last month taking what is left, as Jharkhand's 208, 208 and 209 match its quarterly deposits.</summary>
    EvenOverEachQuarter,

    /// <summary>Each deduction month takes all of the year's tax still owed, as Bihar takes the year in September and any rise in February.</summary>
    AllOwedEachDeductionMonth,

    /// <summary>Each month takes its band's monthly amount and February the band's February amount, as Odisha's 200 a month and 300 in the twelfth.</summary>
    FixedMonthly,
}

/// <summary>The pay a yearly band is chosen on.</summary>
public enum IndiaPtYearlyPay
{
    /// <summary>The pay of the tax year: what has been paid so far plus this month's pay for each month left, the tax spread over the months employed.</summary>
    PaidAndProjected,

    /// <summary>
    /// The month's regular salary times twelve, leaving out bonus and other one-off pay, with each month employed charged its instalment of the year's tax,
    /// so a joiner pays nothing for the months before joining and a leaver nothing after leaving, as Madhya Pradesh, Jharkhand and Manipur do.
    /// </summary>
    MonthlyRate,
}

/// <summary>Kinds of pay some states leave out of the wage they band.</summary>
public enum IndiaPayKind
{
    HouseRentAllowance,
    Conveyance,
    Travelling,
    Medical,
    Overtime,
    Bonus,
    Commission,
    Gratuity,
}

/// <summary>
/// One band: pay up to <see cref="UpTo"/>, or below <see cref="Below"/>, is charged <see cref="Amount"/>; the top band has neither.
/// An Act that says "₹4,000 or more" puts 4,000 in the higher band, so the band beneath reads below 4,000; "exceeds ₹4,000" reads up to 4,000.
/// </summary>
public class IndiaPtBand
{
    /// <summary>The highest pay in the band, itself included.</summary>
    [JsonPropertyName("upTo")]
    public decimal? UpTo { get; set; }

    /// <summary>The pay where the next band starts, itself not in this band.</summary>
    [JsonPropertyName("below")]
    public decimal? Below { get; set; }

    [JsonPropertyName("amount")]
    public decimal Amount { get; set; }

    /// <summary>The amount for February's pay where it differs, as Maharashtra takes 300 instead of 200 to reach 2,500 a year.</summary>
    [JsonPropertyName("february")]
    public decimal? February { get; set; }

    /// <summary>For the fixed monthly spread, what each month takes from a band whose amount is the year's, as Odisha's 200 a month on 2,500 a year.</summary>
    [JsonPropertyName("monthly")]
    public decimal? Monthly { get; set; }

    /// <summary>The band's yearly sum where the employer chose the lump sum and the state sets one per band, as Mizoram's 2,500 for the top band.</summary>
    [JsonPropertyName("lumpSum")]
    public decimal? LumpSum { get; set; }

    /// <summary>The band's edge, whichever way it is written.</summary>
    [JsonIgnore]
    public decimal? Edge => UpTo ?? Below;

    /// <summary>True when the pay is inside this band's edge, or the band is the top one.</summary>
    public bool Holds(decimal pay) => UpTo is { } top ? pay <= top : Below is not { } below || pay < below;

    /// <summary>The band pay falls in: the first that holds it, or the last.</summary>
    public static IndiaPtBand? For(IReadOnlyList<IndiaPtBand> bands, decimal pay) =>
        bands.FirstOrDefault(b => b.Holds(pay)) ?? bands.LastOrDefault();
}

/// <summary>The income-tax figures Punjab's test reads: the year's taxable salary is gross pay less the standard deduction, and only salary over the nil slab is charged.</summary>
public class IndiaPtIncomeTest
{
    [JsonPropertyName("newRegimeNilSlab")]
    public decimal NewRegimeNilSlab { get; set; }

    [JsonPropertyName("newRegimeStandardDeduction")]
    public decimal NewRegimeStandardDeduction { get; set; }

    /// <summary>The old regime's nil slab by age at the end of the tax year, youngest first.</summary>
    [JsonPropertyName("oldRegimeNilSlabs")]
    public List<IndiaPtAgeSlab> OldRegimeNilSlabs { get; set; } = [];

    [JsonPropertyName("oldRegimeStandardDeduction")]
    public decimal OldRegimeStandardDeduction { get; set; }

    [JsonPropertyName("checked")]
    public bool Checked { get; set; }

    [JsonPropertyName("sources")]
    public List<IndiaStateSource> Sources { get; set; } = [];

    /// <summary>True when the year's gross salary leaves taxable salary over the nil slab for the regime and age.</summary>
    public bool Liable(decimal yearlyGross, IndiaTaxRegime regime, int? ageAtYearEnd)
    {
        if (regime == IndiaTaxRegime.New)
        {
            return yearlyGross - NewRegimeStandardDeduction > NewRegimeNilSlab;
        }

        decimal nilSlab = OldRegimeNilSlabs.LastOrDefault(s => s.FromAge <= (ageAtYearEnd ?? 0))?.NilSlab
                          ?? OldRegimeNilSlabs.FirstOrDefault()?.NilSlab ?? 0m;
        return yearlyGross - OldRegimeStandardDeduction > nilSlab;
    }
}

public class IndiaPtAgeSlab
{
    [JsonPropertyName("fromAge")]
    public int FromAge { get; set; }

    [JsonPropertyName("nilSlab")]
    public decimal NilSlab { get; set; }
}

/// <summary>The year's tax as one sum the employer chooses instead of the monthly amounts, taken from one month's pay.</summary>
public class IndiaPtLumpSum
{
    /// <summary>The yearly sum, as Punjab's 2,200; null where each band sets its own in <see cref="IndiaPtBand.LumpSum"/>.</summary>
    [JsonPropertyName("amount")]
    public decimal? Amount { get; set; }

    /// <summary>The month whose pay takes the sum, such as April in Punjab and June in Mizoram.</summary>
    [JsonPropertyName("month")]
    public int Month { get; set; }

    /// <summary>When the employer must choose it and when the sum is paid, such as Punjab's Form PSDT-17 by 31 March and payment by 30 April.</summary>
    [JsonPropertyName("dues")]
    public List<IndiaLevyDue> Dues { get; set; } = [];

    [JsonPropertyName("checked")]
    public bool Checked { get; set; }

    [JsonPropertyName("sources")]
    public List<IndiaStateSource> Sources { get; set; } = [];
}

/// <summary>A city corporation, municipality, panchayat or council area where an employee works, which may set its own bands or way of charging, or collect the tax itself.</summary>
public class IndiaPtLocalBody
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    /// <summary>The body's own bands; null when it uses the state's.</summary>
    [JsonPropertyName("bands")]
    public List<IndiaPtBand>? Bands { get; set; }

    [JsonPropertyName("bandsForWomen")]
    public List<IndiaPtBand>? BandsForWomen { get; set; }

    /// <summary>Who collects the tax for employees working here, such as Gujarat's municipal corporations; null when the state's agency does.</summary>
    [JsonPropertyName("payee")]
    public string? Payee { get; set; }

    /// <summary>The body's own way of charging, as Mizoram's autonomous councils take a yearly band once; null for the state's.</summary>
    [JsonPropertyName("shape")]
    public IndiaPtShape? Shape { get; set; }

    [JsonPropertyName("deductionMonths")]
    public List<int>? DeductionMonths { get; set; }

    [JsonPropertyName("spread")]
    public IndiaPtSpread? Spread { get; set; }

    /// <summary>Whether the body's own figures were read on an official page; null when they are the state's.</summary>
    [JsonPropertyName("checked")]
    public bool? Checked { get; set; }

    [JsonPropertyName("sources")]
    public List<IndiaStateSource>? Sources { get; set; }

    [JsonPropertyName("dues")]
    public List<IndiaLevyDue>? Dues { get; set; }

    /// <summary>The body's own exemption reasons, as Tamil Nadu's village panchayats do not exempt the CISF; null for the state's.</summary>
    [JsonPropertyName("exemptionReasons")]
    public List<IndiaPtExemptReason>? ExemptionReasons { get; set; }

    /// <summary>The body's own reasons nobody has read on an official page; null for the state's.</summary>
    [JsonPropertyName("uncheckedReasons")]
    public List<IndiaPtExemptReason>? UncheckedReasons { get; set; }
}

/// <summary>The tax a business pays each year on its own account, such as Maharashtra's PTEC: an entry for the due dates list, never a pay deduction.</summary>
public class IndiaPtBusinessTax
{
    /// <summary>What the state calls it, such as "PTEC".</summary>
    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    /// <summary>The sum for every business when there are no <see cref="Entries"/> and it doesn't depend on the number of staff.</summary>
    [JsonPropertyName("yearlyAmount")]
    public decimal YearlyAmount { get; set; }

    /// <summary>The sum for every business by number of staff, fewest first, when there are no <see cref="Entries"/>.</summary>
    [JsonPropertyName("byStaff")]
    public List<IndiaStaffBand> ByStaff { get; set; } = [];

    /// <summary>The Schedule's entries by kind of business, as Nagaland's companies, firms by turnover and shops by staff; where several apply, the highest is paid.</summary>
    [JsonPropertyName("entries")]
    public List<IndiaPtBusinessEntry> Entries { get; set; } = [];

    [JsonPropertyName("due")]
    public IndiaLevyDue Due { get; set; } = new();

    /// <summary>When a business that enrols late in the year pays instead, as Tripura's "within one month of enrolment" after 31 August; null when the state has no such rule.</summary>
    [JsonPropertyName("lateEnrolment")]
    public IndiaPtLateEnrolment? LateEnrolment { get; set; }

    [JsonPropertyName("checked")]
    public bool Checked { get; set; }

    [JsonPropertyName("sources")]
    public List<IndiaStateSource> Sources { get; set; } = [];

    /// <summary>The year's sum for a business of this kind, turnover and staff, where a kind or turnover not yet known counts as the most it could be.</summary>
    public decimal AmountFor(int staff, IndiaBusinessKind? kind = null, decimal? turnover = null)
    {
        if (Entries.Count == 0)
        {
            return ByStaff.Count == 0 ? YearlyAmount : IndiaStaffBand.For(ByStaff, staff).Amount;
        }

        return EntryFor(staff, kind, turnover)?.AmountFor(staff, turnover) ?? 0m;
    }

    /// <summary>The entry that sets the business's sum, the highest of those it falls under; null when none does or there are no entries.</summary>
    public IndiaPtBusinessEntry? EntryFor(int staff, IndiaBusinessKind? kind = null, decimal? turnover = null) =>
        Entries.Where(e => kind is not { } known || e.Kinds.Count == 0 || e.Kinds.Contains(known))
            .OrderByDescending(e => e.AmountFor(staff, turnover))
            .FirstOrDefault(e => e.AmountFor(staff, turnover) > 0);

    /// <summary>When the sum for the tax year holding the date is due, or within the late-enrolment time of a business that enrolled late in that year.</summary>
    public DateTime DueDate(DateTime date, DateTime? enrolled = null) =>
        enrolled is { } on && TaxYearOf(on) == TaxYearOf(date) && LateEnrolment?.DueDate(on) is { } late ? late : Due.DueDate(date);

    private static int TaxYearOf(DateTime date) => date.Month >= 4 ? date.Year : date.Year - 1;
}

/// <summary>One Schedule entry for a business's own tax: the kinds of business it charges and its sum, flat or by turnover or staff.</summary>
public class IndiaPtBusinessEntry
{
    /// <summary>The kinds of business the entry charges; empty for every kind, as Madhya Pradesh charges anyone over ₹20 lakh turnover.</summary>
    [JsonPropertyName("kinds")]
    public List<IndiaBusinessKind> Kinds { get; set; } = [];

    /// <summary>The flat sum, when the entry has neither turnover nor staff bands.</summary>
    [JsonPropertyName("amount")]
    public decimal Amount { get; set; }

    /// <summary>The sum by yearly turnover, or by gross income for professionals, lowest first, with the edges the Schedule writes.</summary>
    [JsonPropertyName("byTurnover")]
    public List<IndiaPtBand> ByTurnover { get; set; } = [];

    /// <summary>The sum by number of staff, fewest first, as Assam's shops from nil with no employees to 2,500 above ten.</summary>
    [JsonPropertyName("byStaff")]
    public List<IndiaStaffBand> ByStaff { get; set; } = [];

    [JsonPropertyName("checked")]
    public bool Checked { get; set; }

    [JsonPropertyName("sources")]
    public List<IndiaStateSource> Sources { get; set; } = [];

    /// <summary>The entry's sum for this staff and turnover; with turnover bands and no turnover known, the top band's.</summary>
    public decimal AmountFor(int staff, decimal? turnover)
    {
        if (ByTurnover.Count > 0)
        {
            return turnover is { } known ? IndiaPtBand.For(ByTurnover, known)!.Amount : ByTurnover.Max(b => b.Amount);
        }

        return ByStaff.Count > 0 ? IndiaStaffBand.For(ByStaff, staff).Amount : Amount;
    }
}

/// <summary>When a business that enrols on or after a day of the tax year pays its own tax: a set time after enrolling instead of the usual date.</summary>
public class IndiaPtLateEnrolment
{
    /// <summary>The month of the first enrolment day the rule covers, such as 9 for Tripura's "enrolled after 31 August".</summary>
    [JsonPropertyName("enrolledFromMonth")]
    public int EnrolledFromMonth { get; set; }

    [JsonPropertyName("enrolledFromDay")]
    public int EnrolledFromDay { get; set; }

    /// <summary>Months after enrolment the sum is due, as "within one month of enrolment".</summary>
    [JsonPropertyName("withinMonths")]
    public int? WithinMonths { get; set; }

    /// <summary>Days after enrolment the sum is due, as Madhya Pradesh's "within thirty days of registration".</summary>
    [JsonPropertyName("withinDays")]
    public int? WithinDays { get; set; }

    [JsonPropertyName("checked")]
    public bool Checked { get; set; }

    [JsonPropertyName("sources")]
    public List<IndiaStateSource> Sources { get; set; } = [];

    /// <summary>The due date for a business that enrolled on this day, or null when it enrolled before the rule's day of its tax year.</summary>
    public DateTime? DueDate(DateTime enrolled)
    {
        int yearStart = enrolled.Month >= 4 ? enrolled.Year : enrolled.Year - 1;
        var from = new DateTime(EnrolledFromMonth >= 4 ? yearStart : yearStart + 1, EnrolledFromMonth, EnrolledFromDay);
        if (enrolled.Date < from)
        {
            return null;
        }

        return WithinDays is { } days ? enrolled.Date.AddDays(days) : enrolled.Date.AddMonths(WithinMonths ?? 1);
    }
}

public class IndiaStaffBand
{
    /// <summary>The most staff in the band; null for the top band.</summary>
    [JsonPropertyName("upToStaff")]
    public int? UpToStaff { get; set; }

    [JsonPropertyName("amount")]
    public decimal Amount { get; set; }

    /// <summary>The band a business with this many staff falls in: the first that holds it, or the last.</summary>
    public static IndiaStaffBand For(IReadOnlyList<IndiaStaffBand> bands, int staff) =>
        bands.FirstOrDefault(b => b.UpToStaff is not { } top || staff <= top) ?? bands[^1];
}
