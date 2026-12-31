namespace ArgoBooks.Core.Models.Payroll.Ie;

/// <summary>Whether the employee is a director, which the payroll submission reports and which sets the default PRSI class.</summary>
public enum IeDirector { NotDirector, Proprietary, NonProprietary }

/// <summary>The PRSI classes Argo Books works out; the subclass is picked from each week's pay.</summary>
public enum IePrsiClass { A, J, M, S }

/// <summary>Why an employee pays no Irish PRSI, as Revenue's payroll submission names the reasons.</summary>
public enum IePrsiExemptReason { A1PortableDocument, CertificateOfCoverage, PostedWorkerOtherNotification, FamilyMember, Under16, SocialWelfareScheme, Other }

/// <summary>The RPN's income tax calculation basis.</summary>
public enum IeTaxBasis { Cumulative, Week1, Emergency }

/// <summary>How the employee pays USC: at the ordinary bands, at the reduced rates the RPN carries, or not at all.</summary>
public enum IeUscStatus { Ordinary, Reduced, Exempt }

/// <summary>The kinds of pension contribution taken through payroll, each reported in its own field.</summary>
public enum IePensionType { Occupational, Avc, Prsa, Rac, Pepp, IncomeContinuance }

/// <summary>Whether a contribution is a percent of pay or a fixed amount each pay.</summary>
public enum IeAmountKind { Percent, Fixed }

public enum IeCarFuel { Petrol, Diesel, Hybrid, PlugInHybrid, BatteryElectric }

/// <summary>Revenue's vehicle categories by CO2 emissions; A1 is a car with none.</summary>
public enum IeCo2Category { A1, A, B, C, D, E }

/// <summary>Revenue's four bands of business kilometres a year in the company car table.</summary>
public enum IeBusinessKm { UpTo26000, From26001To39000, From39001To48000, From48001 }

/// <summary>A benefit in kind other than a company car or medical insurance.</summary>
public enum IeOtherBenefitKind { Van, Accommodation, PreferentialLoan, Other }

/// <summary>Which preferential loan rate applies: a qualifying home loan's or every other loan's.</summary>
public enum IeLoanKind { QualifyingHomeLoan, Other }

public enum IeLeavingReason { Resigned, Dismissed, Redundancy, ContractEnded, Retired, Died, NeverStarted }

/// <summary>The year annual leave builds up over: the calendar year, or 1 April to 31 March.</summary>
public enum IeLeaveYear { Calendar, AprilToMarch }

public enum IePaymentMethod { BankTransfer, Cheque, Cash }

/// <summary>Which day of the month monthly staff are paid.</summary>
public enum IeMonthlyPayDay { LastFriday, LastWorkingDay, DayOfMonth }

/// <summary>How payroll submissions reach Revenue: files uploaded in ROS, or a live connection with the ROS certificate.</summary>
public enum IeSendPayroll { UploadFiles, ConnectToRos }

/// <summary>How the employer pays Revenue, which sets the payment's due date.</summary>
public enum IePayRevenue { RosDebitOrCard, VariableDirectDebit, Quarterly }

/// <summary>How MyFutureFund contributions reach NAERSA.</summary>
public enum IeMffSending { UploadFile, TypeIntoPortal, ConnectToNaersa }

public enum IePayNaersa { DirectDebit, Card }

/// <summary>When Enhanced Reporting items go to Revenue: a month's together by the 14th of the next month, or on or before each payment date.</summary>
public enum IeErrTiming { Monthly, EachPaymentDate }

/// <summary>A one-off item entered on a pay run line; the last four are deductions from net pay.</summary>
public enum IeOtherPayKind
{
    Bonus,
    Commission,
    BackPay,
    HolidayPayInAdvance,
    SickPay,
    PublicHolidayPay,
    RemoteWorkingDays,
    TravelAndSubsistence,
    SalarySacrifice,
    Advance,
    Loan,
    Union,
    OtherDeduction,
    OtherPay,
}

/// <summary>Revenue's Enhanced Reporting sub-categories for tax-free travel and subsistence.</summary>
public enum IeTravelCategory { TravelVouched, TravelUnvouched, SubsistenceVouched, SubsistenceUnvouched, SiteBasedEmployees, EmergencyTravel, EatingOnSite, AdvancePayment }

/// <summary>What a salary sacrifice pays for.</summary>
public enum IeSacrificeKind { TravelPass, CycleToWork }

/// <summary>Where a payroll submission has got to with Revenue.</summary>
public enum IeSubmissionStatus { FileReady, SentNoResponse, Completed, CompletedWithWarnings, CompletedWithErrors, Deleted }

/// <summary>Whether a submission is a pay run's first, a correction of it, or one that only deletes its payslips.</summary>
public enum IeSubmissionKind { Original, Correction, Deletion }

/// <summary>Why a line is on emergency tax.</summary>
public enum IeEmergencyReason { NoPpsn, FirstJobNotRegistered, NoRpnReturned, EmergencyRpn }

/// <summary>What one amount making up a line's gross pay is for.</summary>
public enum IePayItemKind
{
    Salary,
    Hours,
    Overtime,
    Bonus,
    Commission,
    BackPay,
    HolidayPayInAdvance,
    SickPay,
    PublicHolidayPay,
    RemoteWorking,
    TravelAndSubsistence,
    UntakenLeave,
    Benefit,
    OtherPay,
}

/// <summary>A benefit in kind a line adds to gross pay as notional pay.</summary>
public enum IeBenefitKind { CompanyCar, MedicalInsurance, Van, Accommodation, PreferentialLoan, Other, SmallBenefit, UnrecoveredDeductions, EmployerPrsaExcess }
