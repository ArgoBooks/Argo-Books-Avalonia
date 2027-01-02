using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Mileage;
using ArgoBooks.Core.Models.Payroll.Ie;
using ArgoBooks.Core.Models.Payroll.India;
using ArgoBooks.Core.Models.Payroll.Sg;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Za;

namespace ArgoBooks.Core.Models.Payroll;

/// <summary>
/// One payroll for one period.
///
/// Once approved, every computed figure on its lines is frozen. Rates change twice a year, so
/// recalculating on demand would make a historical run disagree with the pay stub the employee
/// is holding, and the T4 would not reconcile. This is the difference between a payroll record
/// and a calculator.
/// </summary>
public class PayRun : IRecord
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    /// <summary>
    /// The date the employees are paid. This, not the period, decides which CRA edition
    /// applies, because a July edition can carry figures that only apply to the second half
    /// of the year.
    /// </summary>
    [JsonPropertyName("payDate")]
    public DateTime PayDate { get; set; }

    [JsonPropertyName("periodStart")]
    public DateTime PeriodStart { get; set; }

    [JsonPropertyName("periodEnd")]
    public DateTime PeriodEnd { get; set; }

    [JsonPropertyName("status")]
    public PayRunStatus Status { get; set; } = PayRunStatus.Draft;

    /// <summary>
    /// The CRA edition this run was calculated with, so it can always say which rules produced
    /// its numbers.
    /// </summary>
    [JsonPropertyName("rateEditionId")]
    public string RateEditionId { get; set; } = string.Empty;

    /// <summary>
    /// Set on the reversing run created by a void, pointing at the run it cancels. Voiding
    /// writes a reversal rather than deleting, because a pay stub may already be in someone's
    /// hands.
    /// </summary>
    [JsonPropertyName("voidsPayRunId")]
    public string? VoidsPayRunId { get; set; }

    [JsonPropertyName("lines")]
    public List<PayRunLine> Lines { get; set; } = [];

    [JsonPropertyName("createdAt")]
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    [JsonPropertyName("approvedAt")]
    public DateTime? ApprovedAt { get; set; }

    /// <summary>The expense that paid this run's remittance to CRA, once it has been recorded.</summary>
    [JsonPropertyName("craRemittanceExpenseId")]
    public string? CraRemittanceExpenseId { get; set; }

    /// <summary>The expense that paid this run's remittance to Revenu Quebec, once it has been recorded.</summary>
    [JsonPropertyName("quebecRemittanceExpenseId")]
    public string? QuebecRemittanceExpenseId { get; set; }

    /// <summary>The expense that paid each US agency's share of this run, keyed by agency id.</summary>
    [JsonPropertyName("usRemittanceExpenseIds")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<string, string>? UsRemittanceExpenseIds { get; set; }

    /// <summary>The expense that paid each Indian body's share of this run, such as EPFO or a state's Professional Tax, keyed by agency id.</summary>
    [JsonPropertyName("indiaRemittanceExpenseIds")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<string, string>? IndiaRemittanceExpenseIds { get; set; }

    /// <summary>The expense that paid each South African body's or fund's share of this run, such as SARS or a pension fund, keyed by agency id.</summary>
    [JsonPropertyName("zaRemittanceExpenseIds")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<string, string>? ZaRemittanceExpenseIds { get; set; }

    /// <summary>The expense that paid each Singapore body's share of this run, such as the CPF Board, keyed by agency id.</summary>
    [JsonPropertyName("sgRemittanceExpenseIds")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<string, string>? SgRemittanceExpenseIds { get; set; }

    /// <summary>The expense that paid each Irish body's or pension provider's share of this run, such as Revenue or NAERSA, keyed by agency id.</summary>
    [JsonPropertyName("ieRemittanceExpenseIds")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<string, string>? IeRemittanceExpenseIds { get; set; }

    /// <summary>What leaves the bank: the sum of every employee's net pay.</summary>
    public decimal TotalNetPay => Lines.Sum(l => l.NetPay);

    /// <summary>
    /// What is owed for the run: everything withheld, plus the employer's share. For a Quebec
    /// employee that is two payments, split by <see cref="CraRemittance"/> and
    /// <see cref="QuebecRemittance"/>.
    /// </summary>
    public decimal TotalRemittance => Lines.Sum(l => l.TotalRemittance);

    [JsonIgnore]
    public decimal CraRemittance => Lines.Sum(l => l.CraRemittance);

    [JsonIgnore]
    public decimal QuebecRemittance => Lines.Sum(l => l.QuebecRemittance);

    /// <summary>The employer's own CPP, EI (and QPIP) contributions, US employer taxes and HSA contributions, or the employer's Indian, South African, Singapore or Irish shares, paid on top of wages.</summary>
    [JsonIgnore]
    public decimal TotalEmployerShare => Lines.Sum(l => l.EmployerShare);

    /// <summary>The part of the remittance taken out of employees' pay.</summary>
    [JsonIgnore]
    public decimal TotalWithheld =>
        // The employer's HSA contribution is in the employer share but goes to the HSA provider rather than in the remittance.
        TotalRemittance - TotalEmployerShare + Lines.Sum(l => l.Us?.EmployerHsa ?? 0m);

    /// <summary>What the payroll actually costs: gross less cash tips and benefits in kind, plus employer contributions.</summary>
    public decimal TotalCost => Lines.Sum(l => l.TotalCost);

    public decimal TotalGross => Lines.Sum(l => l.GrossPay);

    [JsonIgnore]
    public decimal TotalMileage => Lines.Sum(l => l.Mileage);

    [JsonIgnore]
    public decimal TotalCardTips => Lines.Sum(l => l.CardTips);

    [JsonIgnore]
    public decimal TotalCashTips => Lines.Sum(l => l.CashTips);

    /// <summary>The benefits in kind inside the run's gross pay, which are taxed with the pay but never paid out.</summary>
    [JsonIgnore]
    public decimal TotalNotionalPay => Lines.Sum(l => l.NotionalPay);
}

public enum PayRunStatus
{
    /// <summary>Still editable. Nothing has been recorded in the books.</summary>
    Draft,

    /// <summary>Locked. Stubs issued, expenses recorded, figures frozen.</summary>
    Approved,

    /// <summary>Cancelled by a reversing run. Kept for the audit trail.</summary>
    Void,
}

/// <summary>
/// One employee's pay for one run. Everything below the inputs is stored rather than derived,
/// so an approved run never changes.
/// </summary>
public class PayRunLine
{
    [JsonPropertyName("employeeId")]
    public string EmployeeId { get; set; } = string.Empty;

    /// <summary>Copied at approval so a stub still reads correctly if the employee is renamed.</summary>
    [JsonPropertyName("employeeName")]
    public string EmployeeName { get; set; } = string.Empty;

    [JsonPropertyName("province")]
    public string Province { get; set; } = string.Empty;

    [JsonPropertyName("payPeriodsPerYear")]
    public int PayPeriodsPerYear { get; set; }

    /// <summary>
    /// Whether the employee was exempt from CPP or EI when this line was calculated. Kept on the
    /// line because the employee's own flag only says what is true now: someone who turns 70 in
    /// July is exempt from then on, and the year-end slips have to leave those months out of
    /// pensionable earnings while keeping January to June in.
    /// </summary>
    [JsonPropertyName("cppExempt")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool CppExempt { get; set; }

    [JsonPropertyName("eiExempt")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool EiExempt { get; set; }

    #region Inputs

    [JsonPropertyName("hoursWorked")]
    public decimal HoursWorked { get; set; }

    [JsonPropertyName("basePay")]
    public decimal BasePay { get; set; }

    [JsonPropertyName("bonus")]
    public decimal Bonus { get; set; }

    [JsonPropertyName("vacationPay")]
    public decimal VacationPay { get; set; }

    /// <summary>The vacation pay is for vacation not taken, such as a payout on leaving, so income tax treats it like a bonus.</summary>
    [JsonPropertyName("vacationPaidOut")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool VacationPaidOut { get; set; }

    /// <summary>The pay that does not recur every period, which T4127 taxes without annualising it.</summary>
    [JsonIgnore]
    public decimal NonPeriodicPay => Bonus + (VacationPaidOut ? VacationPay : 0m);

    [JsonIgnore]
    public decimal CardTips => Us?.CardTips ?? 0m;

    [JsonIgnore]
    public decimal CashTips => Us?.CashTips ?? 0m;

    /// <summary>The benefits in kind inside <see cref="GrossPay"/>, such as an Irish company car, which are taxed but never paid out.</summary>
    [JsonIgnore]
    public decimal NotionalPay => Ie?.NotionalPay ?? 0m;

    #endregion

    #region Stored results

    [JsonPropertyName("grossPay")]
    public decimal GrossPay { get; set; }

    [JsonPropertyName("cppEmployee")]
    public decimal CppEmployee { get; set; }

    [JsonPropertyName("cppEmployer")]
    public decimal CppEmployer { get; set; }

    [JsonPropertyName("cpp2Employee")]
    public decimal Cpp2Employee { get; set; }

    [JsonPropertyName("cpp2Employer")]
    public decimal Cpp2Employer { get; set; }

    [JsonPropertyName("eiEmployee")]
    public decimal EiEmployee { get; set; }

    [JsonPropertyName("eiEmployer")]
    public decimal EiEmployer { get; set; }

    /// <summary>Quebec parental insurance plan. Zero for every employee outside Quebec.</summary>
    [JsonPropertyName("qpipEmployee")]
    public decimal QpipEmployee { get; set; }

    [JsonPropertyName("qpipEmployer")]
    public decimal QpipEmployer { get; set; }

    /// <summary>The employer's contribution to Quebec's health services fund on this line's pay. Zero outside Quebec.</summary>
    [JsonPropertyName("hsfEmployer")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public decimal HsfEmployer { get; set; }

    [JsonPropertyName("federalTax")]
    public decimal FederalTax { get; set; }

    [JsonPropertyName("provincialTax")]
    public decimal ProvincialTax { get; set; }

    [JsonPropertyName("netPay")]
    public decimal NetPay { get; set; }

    /// <summary>The US figures for this line. Null for every other country's line.</summary>
    [JsonPropertyName("us")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public UsPayLine? Us { get; set; }

    /// <summary>The Indian figures for this line. Null for every other country's line.</summary>
    [JsonPropertyName("india")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IndiaPayLine? India { get; set; }

    /// <summary>The South African figures for this line. Null for every other country's line.</summary>
    [JsonPropertyName("za")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ZaPayLine? Za { get; set; }

    /// <summary>The Singapore figures for this line. Null for every other country's line.</summary>
    [JsonPropertyName("sg")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public SgPayLine? Sg { get; set; }

    /// <summary>The Irish figures for this line. Null for every other country's line.</summary>
    [JsonPropertyName("ie")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IePayLine? Ie { get; set; }

    /// <summary>The Colombian figures. Null for every other country.</summary>
    [JsonPropertyName("co")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Co.CoPayLine? Co { get; set; }

    #endregion

    /// <summary>Tax-free mileage paid back with the wages, kept out of gross pay so no deduction, remittance or slip sees it.</summary>
    [JsonPropertyName("mileage")]
    public decimal Mileage { get; set; }

    [JsonPropertyName("mileageTrips")]
    public List<PaidTripAmount> MileageTrips { get; set; } = [];

    /// <summary>What the employee receives: net pay plus the mileage paid back.</summary>
    [JsonIgnore]
    public decimal TotalPaid => NetPay + Mileage;

    /// <summary>Set when approval records the wage expense, so a void can reverse it.</summary>
    [JsonPropertyName("expenseId")]
    public string? ExpenseId { get; set; }

    public decimal TotalRemittance =>
        CppEmployee + CppEmployer + Cpp2Employee + Cpp2Employer
        + EiEmployee + EiEmployer + QpipEmployee + QpipEmployer + HsfEmployer + FederalTax + ProvincialTax
        + UsRemittance + IndiaRemittance + ZaRemittance + SgRemittance + IeRemittance + CoRemittance;

    /// <summary>The part of <see cref="TotalRemittance"/> paid to US agencies: the line's US taxes, split by agency when they are paid.</summary>
    [JsonIgnore]
    public decimal UsRemittance => Us?.TotalTaxes ?? 0m;

    /// <summary>The part of <see cref="TotalRemittance"/> paid to Indian bodies: the line's PF, ESI, Professional Tax, welfare fund and TDS.</summary>
    [JsonIgnore]
    public decimal IndiaRemittance => India?.TotalStatutory ?? 0m;

    /// <summary>The part of <see cref="TotalRemittance"/> paid to South African bodies and funds: the line's PAYE, UIF and SDL, its retirement fund and medical aid amounts, less the Employment Tax Incentive.</summary>
    [JsonIgnore]
    public decimal ZaRemittance => Za?.TotalStatutory ?? 0m;

    /// <summary>The part of <see cref="TotalRemittance"/> paid to Singapore bodies: the line's CPF, SDL and self-help group funds.</summary>
    [JsonIgnore]
    public decimal SgRemittance => Sg?.TotalStatutory ?? 0m;

    /// <summary>The part of <see cref="TotalRemittance"/> paid to Irish bodies and pension providers: the line's income tax, USC, PRSI and LPT to Revenue, MyFutureFund to NAERSA, and its pension contributions.</summary>
    [JsonIgnore]
    public decimal IeRemittance => Ie?.TotalStatutory ?? 0m;

    /// <summary>The part of <see cref="TotalRemittance"/> paid through PILA and to DIAN: health, pension, ARL, the parafiscales and the withholding.</summary>
    [JsonIgnore]
    public decimal CoRemittance => Co?.TotalStatutory ?? 0m;

    /// <summary>
    /// The part of <see cref="TotalRemittance"/> paid to Revenu Quebec rather than CRA: Quebec
    /// income tax and QPP from a Quebec line, and QPIP from any line. The same split the Payroll
    /// Remittance report makes, read off the line's own province so it survives a transfer.
    /// </summary>
    [JsonIgnore]
    public decimal QuebecRemittance =>
        (Services.Payroll.CraFormat.IsQuebec(Province)
            ? ProvincialTax + CppEmployee + CppEmployer + Cpp2Employee + Cpp2Employer
            : 0m)
        + QpipEmployee + QpipEmployer + HsfEmployer;

    /// <summary>Everything else: federal tax and EI, and provincial tax and CPP outside Quebec.</summary>
    [JsonIgnore]
    public decimal CraRemittance => TotalRemittance - QuebecRemittance - UsRemittance - IndiaRemittance - ZaRemittance - SgRemittance - IeRemittance - CoRemittance;

    /// <summary>The employer's own contributions: CPP, EI, QPIP and the health services fund, the US employer taxes and the employer's HSA contribution, or the employer's Indian, South African, Singapore or Irish shares.</summary>
    [JsonIgnore]
    public decimal EmployerShare =>
        CppEmployer + Cpp2Employer + EiEmployer + QpipEmployer + HsfEmployer + (Us?.EmployerShare ?? 0m) + (Us?.EmployerHsa ?? 0m)
        + (India?.EmployerShare ?? 0m) + (Za?.EmployerShare ?? 0m) + (Sg?.EmployerShare ?? 0m) + (Ie?.EmployerShare ?? 0m) + (Co?.EmployerShare ?? 0m);

    /// <summary>What the line costs the business: gross pay less the cash tips the employee already held and the benefits in kind never paid out, plus the employer's contributions.</summary>
    public decimal TotalCost => GrossPay - CashTips - NotionalPay + EmployerShare;
}
