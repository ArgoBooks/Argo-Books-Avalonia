namespace ArgoBooks.Core.Services.Payroll.Us;

/// <summary>Why an employee's pay can't be worked out, which decides whether the owner fixes the employee or waits for an update.</summary>
public enum UsPayRefusalKind
{
    /// <summary>The employee has no work state.</summary>
    NoWorkState,

    /// <summary>The work state isn't one of the 50 states or DC, such as a Canadian province.</summary>
    NotAUsState,

    /// <summary>A local tax area saved on the employee is no longer in the tables or was retired.</summary>
    AreaChanged,

    /// <summary>The tables for the pay date don't have the work state yet.</summary>
    StateNotInTables,

    /// <summary>The app can't work the pay out yet, for the engine's reason in the detail.</summary>
    CantWorkOut,
}

/// <summary>One employee the run can't pay.</summary>
/// <param name="Detail">The work state's code or name, the area's name or empty when the tables have none, or the engine's reason, as the kind needs.</param>
public sealed record UsPayRefusal(string EmployeeName, UsPayRefusalKind Kind, string Detail);
