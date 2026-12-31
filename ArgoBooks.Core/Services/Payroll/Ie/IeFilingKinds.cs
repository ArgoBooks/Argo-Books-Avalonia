namespace ArgoBooks.Core.Services.Payroll.Ie;

/// <summary>The kinds of Irish return marked as filed, as <see cref="Models.Payroll.PayrollFiledReturn.Kind"/> holds them.</summary>
public static class IeFilingKinds
{
    /// <summary>Revenue's monthly statement accepted in ROS, keyed by the month, such as "2027-01".</summary>
    public const string MonthlyStatement = "monthly-statement";

    /// <summary>A payroll submission sent to Revenue, keyed by its submission id, such as "WEEKLY-2027-W05-1".</summary>
    public const string PayrollSubmission = "payroll-submission";

    /// <summary>A MyFutureFund contribution file uploaded to the employer portal, keyed by its submission id.</summary>
    public const string MyFutureFundFile = "myfuturefund-file";

    /// <summary>An Enhanced Reporting file sent to Revenue, keyed by the month, such as "2027-01", or the payment date.</summary>
    public const string EnhancedReporting = "enhanced-reporting";
}
