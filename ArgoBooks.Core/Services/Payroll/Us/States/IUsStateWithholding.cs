namespace ArgoBooks.Core.Services.Payroll.Us.States;

/// <summary>One state's income tax withholding, worked out by its own employer guide. One shared instance serves every pay line, so it keeps no state between calls.</summary>
public interface IUsStateWithholding
{
    /// <summary>The two-letter state code, such as "CA" or "DC".</summary>
    string State { get; }

    /// <summary>False until the state's rules are built; the engine refuses a pay run that needs it.</summary>
    bool IsImplemented { get; }

    /// <summary>The state's withholding certificate, field by field, which the employee form draws and saves to <c>UsStateForm.Fields</c>. Empty for a state that reads the federal W-4.</summary>
    IReadOnlyList<UsStateFormField> FormFields { get; }

    /// <summary>The state income tax for the period, regular and supplemental together, rounded as the guide says, before the form's additional withholding and its exempt box, which the engine applies.</summary>
    decimal Withhold(UsStateWithholdingInput input);
}

/// <summary>Finds the withholding class for a state.</summary>
public interface IUsStateWithholdingSource
{
    /// <summary>The state's class, or null when the app has none for it.</summary>
    IUsStateWithholding? For(string state);
}
