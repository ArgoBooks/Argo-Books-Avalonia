using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Ie;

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
