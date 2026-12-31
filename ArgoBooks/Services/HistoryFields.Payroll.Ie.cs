using System.Globalization;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Ie;
using ArgoBooks.Core.Services.Payroll.Ie;

namespace ArgoBooks.Services;

public static partial class HistoryFields
{
    public static readonly HistoryFields<IePayrollSetup> IeSetup = new HistoryFields<IePayrollSetup>()
        .Text("Employer registration number", s => s.EmployerRegistrationNumber)
        .Text("Agent TAIN", s => s.AgentTain)
        .Text("Weekly pay days", s => IePayDaysText(s.PayDaysFor(PayFrequency.Weekly)))
        .Text("Fortnightly pay days", s => IePayDaysText(s.PayDaysFor(PayFrequency.Biweekly)))
        .Text("Four-weekly pay days", s => IePayDaysText(s.PayDaysFor(PayFrequency.FourWeekly)))
        .Text("Monthly pay days", s => IePayDaysText(s.PayDaysFor(PayFrequency.Monthly)))
        .Text("Send payroll", s => s.SendPayroll == IeSendPayroll.ConnectToRos ? "Connect Argo Books to ROS" : "Upload files in ROS")
        .Text("Pay Revenue", s => s.PayRevenue switch
        {
            IePayRevenue.VariableDirectDebit => "Variable Direct Debit",
            IePayRevenue.Quarterly => "Quarterly",
            _ => "ROS Debit Instruction or card",
        })
        .Text("MyFutureFund contributions", s => s.MffSending switch
        {
            IeMffSending.TypeIntoPortal => "Type them into the portal",
            IeMffSending.ConnectToNaersa => "Connect Argo Books to NAERSA",
            _ => "Upload a file in the employer portal",
        })
        .Text("Pay NAERSA", s => s.PayNaersa == IePayNaersa.Card ? "Card" : "Direct Debit")
        .Text("Small benefits, remote working and travel", s => s.ErrTiming == IeErrTiming.EachPaymentDate ? "With each pay run" : "Monthly, by the 14th")
        .YesNo("Occupational pension scheme", s => s.HasOccupationalScheme);

    private static readonly HistoryFields<IeSalary> IeSalaryFields = new HistoryFields<IeSalary>()
        .Money("Amount", s => s.Amount);

    private static readonly HistoryFields<IePension> IePensionFields = new HistoryFields<IePension>()
        .Text("Kind", p => IePensionName(p.Type))
        .Text("Provider", p => p.Provider)
        .Text("Tracing number", p => p.TracingNumber)
        .Field("Theirs", (p, c) => IeAmountText(p.EmployeeKind, p.EmployeeAmount, c))
        .Field("Yours", (p, c) => IeAmountText(p.EmployerKind, p.EmployerAmount, c));

    private static readonly HistoryFields<IeOtherBenefit> IeOtherBenefitFields = new HistoryFields<IeOtherBenefit>()
        .Text("Kind", b => Words(b.Kind))
        .Money("Yearly value", b => b.YearlyValue)
        .YesNo("Spread over the year", b => b.SpreadOverYear)
        .Text("Loan", b => b.LoanKind is { } kind ? Words(kind) : null)
        .Money("Loan balance", b => b.LoanBalance)
        .Money("Interest paid", b => b.InterestPaid);

    private static readonly HistoryFields<IeSmallBenefit> IeSmallBenefitFields = new HistoryFields<IeSmallBenefit>()
        .Text("Description", b => b.Description)
        .Money("Amount", b => b.Amount)
        .YesNo("Cash", b => b.IsCash);

    private static readonly HistoryFields<IeEarlierThisYear> IeEarlierFields = new HistoryFields<IeEarlierThisYear>()
        .Money("Pay for income tax", e => e.PayForIncomeTax)
        .Money("Income tax", e => e.IncomeTax)
        .Money("Pay for USC", e => e.PayForUsc)
        .Money("USC", e => e.Usc)
        .Money("Local Property Tax", e => e.Lpt)
        .Money("MyFutureFund gross pay", e => e.MyFutureFundGross);

    public static readonly SecretHistoryFields<Employee> IeEmployee = new HistoryFields<Employee>(_ => "EUR")
        .Text("First name", e => e.Ie?.FirstName)
        .Text("Family name", e => e.Ie?.FamilyName)
        .Text("Employment ID", e => e.Ie?.EmploymentId)
        .Date("Date of birth", e => e.Ie?.DateOfBirth)
        .Date("Started", e => e.StartDate)
        .Text("Job title", e => e.Ie?.JobTitle)
        .Text("Director", e => e.Ie is { } ie ? IeDirectorName(ie.Director) : null)
        .Text("Address", e => e.Ie is { } ie ? string.Join(", ", ie.AddressLines) : null)
        .Text("County", e => e.Ie?.County)
        .Text("Eircode", e => e.Ie?.Eircode)
        .Text("Email", e => e.Ie?.Email)
        .Text("Mobile", e => e.Ie?.Mobile)
        .Text("Paid by", e => e.Ie is { } ie ? Words(ie.PaymentMethod) : null)
        .Text("Paid", e => IeFrequencies.IsIrish(e.PayFrequency) ? IeFrequencies.DisplayName(e.PayFrequency) : null)
        .Text("Pay", e => e.PayType == PayType.Hourly ? "By the hour" : "A yearly salary")
        .Lines("Pay rates", e => e.Ie?.Salaries ?? [], s => DateFormatService.Format(s.From), IeSalaryFields)
        .Number("Contracted hours a week", e => e.Ie?.ContractedHoursPerWeek)
        .Number("Working days a week", e => e.Ie?.WorkingDaysPerWeek)
        .Field("Overtime rate", (e, c) => e.Ie?.OvertimeRate is { } rate ? Money(rate, c) : null)
        .Number("Annual leave days", e => e.Ie?.AnnualLeaveDays)
        .Text("Leave year", e => e.Ie is { } ie ? (ie.LeaveYear == IeLeaveYear.AprilToMarch ? "1 April to 31 March" : "The calendar year") : null)
        .YesNo("Board", e => e.Ie?.Board == true)
        .YesNo("Lodging", e => e.Ie?.Lodging == true)
        .Text("PRSI class", e => e.Ie?.PrsiClass.ToString())
        .YesNo("Exempt from Irish PRSI", e => e.Ie?.PrsiExempt == true)
        .Text("Exempt because", e => e.Ie?.PrsiExemptReason is { } reason ? Words(reason) : null)
        .Lines("Pensions", e => e.Ie?.Pensions ?? [], p => p.Provider.Length > 0 ? p.Provider : IePensionName(p.Type), IePensionFields)
        .Field("Company car", (e, c) => e.Ie?.CompanyCar is { } car ? IeCarText(car, c) : null)
        .Field("Medical insurance", (e, c) => e.Ie?.MedicalInsurance is { } medical ? $"{Money(medical.YearlyPremium, c)} a year" : null)
        .Lines("Other benefits", e => e.Ie?.OtherBenefits ?? [], b => b.Description.Length > 0 ? b.Description : Words(b.Kind), IeOtherBenefitFields)
        .Lines("Small benefits", e => e.Ie?.SmallBenefits ?? [], b => DateFormatService.Format(b.Date), IeSmallBenefitFields)
        .Lines("Earlier this year", e => e.Ie?.EarlierThisYear ?? [], y => y.TaxYear.ToString(CultureInfo.InvariantCulture), IeEarlierFields)
        .Secret("PPSN", e => e.Ie?.Ppsn)
        .Secret("IBAN", e => e.Ie?.Iban)
        .Secret("BIC", e => e.Ie?.Bic);

    public static readonly HistoryFields<Employee> IeLeavingDetails = new HistoryFields<Employee>(_ => "EUR")
        .Date("Last day", e => e.Ie?.Leaving?.LastDay)
        .Text("Reason", e => e.Ie?.Leaving is { } leaving ? IeLeavingReasonName(leaving.Reason) : null)
        .Date("Date of death", e => e.Ie?.Leaving?.DateOfDeath)
        .Number("Annual leave not taken", e => e.Ie?.Leaving?.UntakenLeaveDays);

    private static string IeDirectorName(IeDirector director) => director switch
    {
        IeDirector.Proprietary => "Proprietary director",
        IeDirector.NonProprietary => "Non-proprietary director",
        _ => "Not a director",
    };

    private static string IePensionName(IePensionType type) => type switch
    {
        IePensionType.Occupational => "Occupational scheme",
        IePensionType.Avc => "AVC",
        IePensionType.Prsa => "PRSA",
        IePensionType.Rac => "RAC",
        IePensionType.Pepp => "PEPP",
        _ => "Income continuance",
    };

    private static string IeLeavingReasonName(IeLeavingReason reason) => reason switch
    {
        IeLeavingReason.ContractEnded => "Contract ended",
        IeLeavingReason.NeverStarted => "Never started",
        _ => reason.ToString(),
    };

    private static string IeAmountText(IeAmountKind kind, decimal amount, string currency) =>
        kind == IeAmountKind.Percent ? Percent(amount) : $"{Money(amount, currency)} each pay";

    private static string IeCarText(IeCompanyCar car, string currency)
    {
        var parts = new List<string> { Words(car.Fuel), Money(car.OriginalMarketValue, currency) };
        if (car.Co2GramsPerKm is { } grams && car.Fuel != IeCarFuel.BatteryElectric)
            parts.Add($"{grams} g/km");
        if (car.AvailableFrom is { } from)
            parts.Add($"from {DateFormatService.Format(from)}");
        if (car.AvailableTo is { } to)
            parts.Add($"to {DateFormatService.Format(to)}");
        parts.Add(Words(car.BusinessKm));
        if (car.LowKmRelief)
            parts.Add("low business kilometres relief");
        if (car.EmployeePaysYearly != 0m)
            parts.Add($"pays {Money(car.EmployeePaysYearly, currency)} a year");
        return string.Join(", ", parts);
    }

    private static string IePayDaysText(IePayDays? days)
    {
        if (days is not { On: true })
            return "Off";
        return days.Frequency switch
        {
            PayFrequency.Monthly => days.MonthlyRule switch
            {
                IeMonthlyPayDay.LastWorkingDay => "Last working day of the month",
                IeMonthlyPayDay.DayOfMonth => $"Day {days.DayOfMonth} of the month",
                _ => "Last Friday of the month",
            },
            PayFrequency.Weekly => $"{days.Weekday}s",
            _ => days.FirstPayDate is { } first ? $"{days.Weekday}s from {DateFormatService.Format(first)}" : $"{days.Weekday}s",
        };
    }
}
