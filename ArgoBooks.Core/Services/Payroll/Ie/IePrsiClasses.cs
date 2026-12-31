using ArgoBooks.Core.Models.Payroll.Ie;

namespace ArgoBooks.Core.Services.Payroll.Ie;

/// <summary>Picks an employee's PRSI class: the default for a new employee, the change an RPN brings, and Class M for someone under 16.</summary>
public static class IePrsiClasses
{
    /// <summary>S for a proprietary director, who pays PRSI as a self-employed person, and A for everyone else.</summary>
    public static IePrsiClass DefaultFor(IeDirector director) => director == IeDirector.Proprietary ? IePrsiClass.S : IePrsiClass.A;

    /// <summary>The default class for the director status with the latest RPN's change applied.</summary>
    public static IePrsiClass For(IeDirector director, IeRpn? rpn) => AfterRpn(DefaultFor(director), rpn);

    /// <summary>The class the RPN carries when it is one Argo Books works out, else J when the RPN says the employee draws the State Pension (Contributory), else the current class.</summary>
    public static IePrsiClass AfterRpn(IePrsiClass current, IeRpn? rpn)
    {
        if (rpn == null)
            return current;
        if (FromRevenue(rpn.PrsiClass) is { } carried)
            return carried;
        return rpn.StatePensionContributory ? IePrsiClass.J : current;
    }

    /// <summary>The class from Revenue's class and subclass, such as "A1" or "J0"; null when there is none or it is a class Argo Books doesn't work out.</summary>
    public static IePrsiClass? FromRevenue(string? classAndSubclass) => classAndSubclass?.Trim().ToUpperInvariant() switch
    {
        null or "" => null,
        var code when code[0] == 'A' => IePrsiClass.A,
        var code when code[0] == 'J' => IePrsiClass.J,
        var code when code[0] == 'M' => IePrsiClass.M,
        var code when code[0] == 'S' => IePrsiClass.S,
        _ => null,
    };

    /// <summary>True when the employee is younger than the Class M age on the pay date; false without a date of birth.</summary>
    public static bool IsUnderClassMAge(DateTime? dateOfBirth, DateTime payDate, int classMUnderAge) =>
        dateOfBirth is { } born && payDate.Date < born.Date.AddYears(classMUnderAge);
}
