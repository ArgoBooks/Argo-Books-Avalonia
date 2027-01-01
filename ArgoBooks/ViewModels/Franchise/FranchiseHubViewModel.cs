using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Franchise;
using ArgoBooks.Core.Services.Franchise;

namespace ArgoBooks.ViewModels;

/// <summary>Holds every franchise window, so the shell and the franchise pages share one object on both sides of the system.</summary>
public partial class FranchiseHubViewModel : ViewModelBase, ICompanyWindow
{
    public FranchiseHubViewModel()
    {
        Template.HandOutRequested += (_, _) => HandOut.Open(null);
        Location.HandOutRequested += (_, location) => HandOut.Open(location);
        Location.Saved += (_, _) => RaiseChanged();
        Statement.SendRequested += (_, report) => Send.Open(report);
        Send.Sent += (_, _) =>
        {
            Statement.IsOpen = false;
            RaiseChanged();
        };
    }

    public CompanyTemplateModalViewModel Template { get; } = new();

    public FranchiseLocationModalViewModel Location { get; } = new();

    public LocationReportModalViewModel Report { get; } = new();

    public HandOutTemplateModalViewModel HandOut { get; } = new();

    public RoyaltyStatementModalViewModel Statement { get; } = new();

    public SendToHeadOfficeModalViewModel Send { get; } = new();

    /// <summary>Raised when a franchise window changes a location, a report or the template, so the pages reload.</summary>
    public event EventHandler? Changed;

    public void RaiseChanged() => Changed?.Invoke(this, EventArgs.Empty);

    /// <summary>Raised to save a month's roll-up as a PDF.</summary>
    public event EventHandler<DateTime>? RollUpPdfRequested;

    public void RequestRollUpPdf(DateTime month) => RollUpPdfRequested?.Invoke(this, month);

    /// <summary>Raised to pick a report file a location emailed, and add it to its month.</summary>
    public event EventHandler? ReportFileRequested;

    public void RequestReportFile() => ReportFileRequested?.Invoke(this, EventArgs.Empty);

    /// <summary>Head office's franchise records, or null for a company that is not a head office.</summary>
    public static FranchiseBooks? BooksOf(CompanyData? data) => data?.Franchise;

    /// <summary>A location's link to its system, or null for a company that did not start from a template.</summary>
    public static FranchiseLink? LinkOf(CompanyData? data) => data?.Settings.Company.Franchise;

    public static DateTime Today => FranchisePack.Today;

    public void CloseAll() => HeldWindows.CloseAll(this);

    public void CloseForCompanyChange() => CloseAll();
}
