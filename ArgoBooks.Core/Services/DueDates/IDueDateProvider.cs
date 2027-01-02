using ArgoBooks.Core.Data;

namespace ArgoBooks.Core.Services.DueDates;

/// <summary>
/// One part of the books that has dates to pay or file by, such as GST returns, payroll dues, TDS or advance tax.
/// Each registers with <see cref="DueDatesService"/>, which merges every provider's dates into the one list the Due dates window and the reminders show.
/// </summary>
public interface IDueDateProvider
{
    /// <summary>Names the provider; registering another with the same id replaces it.</summary>
    string Id { get; }

    /// <summary>
    /// Every date up to <see cref="DueDateQuery.Until"/> that still matters on <see cref="DueDateQuery.Today"/>: those still to do however late,
    /// and those already done that fall on or after today. The service drops anything else, so returning more is harmless.
    /// </summary>
    IEnumerable<DueDateItem> DueDates(DueDateQuery query);

    /// <summary>The kinds of date this provider has for the company's country, whether or not one falls due now, so the Due dates window offers a filter for each and none that is always empty.</summary>
    IEnumerable<DueDateKind> KindsFor(CompanyData data);
}

/// <summary>What the list is asked for: the company's books, the day it is, and the last day to show.</summary>
public sealed record DueDateQuery(CompanyData Data, DateTime Today, DateTime Until)
{
    /// <summary>The only kind of date the list shows, or null for every kind; a provider with none of that kind can return nothing.</summary>
    public DueDateKind? Kind { get; init; }
}
