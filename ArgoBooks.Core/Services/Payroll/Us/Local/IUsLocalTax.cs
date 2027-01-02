using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us.States;

namespace ArgoBooks.Core.Services.Payroll.Us.Local;

/// <summary>Every local tax on wages in one state: its cities, counties, school districts and transit districts. One shared instance serves every pay line, so it keeps no state between calls.</summary>
public interface IUsLocalTax
{
    /// <summary>The two-letter state code, such as "PA".</summary>
    string State { get; }

    /// <summary>False until the state's local rules are built; the engine refuses a pay run that needs it.</summary>
    bool IsImplemented { get; }

    /// <summary>The state's local certificates, field by field, such as Detroit's DW-4 exemptions or the Portland Metro opt-out, saved to <c>UsEmployee.LocalForms</c> under the state code. Empty when no local tax asks the employee anything.</summary>
    /// <remarks>Every label, option label and help text is a plain string literal written directly in a <c>new UsStateFormField(...)</c> or <c>new UsStateFormOption(...)</c> call (help as the named <c>Help:</c> argument), never interpolated, joined or held in a variable, because the translation tool collects them from the source and the screen translates them when it draws the form.</remarks>
    IReadOnlyList<UsStateFormField> FormFields { get; }

    /// <summary>One line per local tax charged this period, coded <c>UsTaxCodes.Local(area.Id)</c> and paid to <c>UsTaxCodes.LocalAgency(area.CollectorId)</c> under the collector's name; empty when none applies.</summary>
    /// <remarks>The engine calls it for every state with a chosen area, and for the work and home states even with no area chosen, so a statewide tax such as Oregon's transit tax is charged.</remarks>
    IReadOnlyList<UsTaxLine> Calculate(UsLocalTaxInput input);
}

/// <summary>Finds the local tax class for a state.</summary>
public interface IUsLocalTaxSource
{
    /// <summary>The state's class, or null when the app has none for it.</summary>
    IUsLocalTax? For(string state);
}
