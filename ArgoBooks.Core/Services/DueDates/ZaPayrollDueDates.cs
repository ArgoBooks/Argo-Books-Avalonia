using ArgoBooks.Core.Data;
using ArgoBooks.Core.Services.Payroll;

namespace ArgoBooks.Core.Services.DueDates;

/// <summary>South African payroll's dates to pay and file by. Its id differs from India's "payroll", because registering a provider replaces the one with the same id.</summary>
public sealed class ZaPayrollDueDates : IDueDateProvider
{
    /// <summary>The Record what you paid window, which the app registers an opener for.</summary>
    public const string Opens = "za-payroll-payments";

    /// <summary>The Payroll filings window, which the app registers an opener for.</summary>
    public const string FilingsOpens = "za-payroll-filings";

    public string Id => "payroll-za";

    public IEnumerable<DueDateKind> KindsFor(CompanyData data) => PayrollRegions.For(data) == PayrollRegion.SouthAfrica ? [DueDateKind.Payroll] : [];

    public IEnumerable<DueDateItem> DueDates(DueDateQuery query) => [];
}
