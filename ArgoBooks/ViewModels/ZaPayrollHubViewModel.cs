using System.Globalization;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Services.DueDates;
using ArgoBooks.Core.Services.Payroll.Za;
using ArgoBooks.Localization;
using ArgoBooks.Services;

namespace ArgoBooks.ViewModels;

/// <summary>Holds every South African payroll window, so the shell and the payroll pages know one object for the whole country.</summary>
public partial class ZaPayrollHubViewModel : ViewModelBase, ICompanyWindow
{
    private const string RowPrefix = "payroll-za:";

    public ZaPayrollHubViewModel()
    {
        FilingsModal.OpenEmp201 = Emp201Modal.Open;
        FilingsModal.OpenUifDeclaration = UifDeclarationModal.Open;
        FilingsModal.OpenEmp501 = Emp501Modal.Open;

        FinalPayModal.PrintIrp5 = PrintIrp5Async;
        FinalPayModal.PrintUi19 = PrintUi19Async;
        FinalPayModal.PrintServiceCertificate = PrintServiceCertificateAsync;

        EmployeeModal.Saved += OnWindowChanged;
        SetupModal.Saved += OnWindowChanged;
        PayRunModal.Approved += OnWindowChanged;
        RemittanceModal.Recorded += OnWindowChanged;
        Emp201Modal.Submitted += OnWindowChanged;
        UifDeclarationModal.Sent += OnWindowChanged;
        Emp501Modal.Submitted += OnWindowChanged;
        FinalPayModal.FinalPayChanged += OnWindowChanged;

        DueDatesModalViewModel.RegisterOpener(ZaPayrollDueDates.Opens, ZaPayrollWindows.NeedsPayrollPlan(OpenPayment));
        DueDatesModalViewModel.RegisterOpener(ZaPayrollDueDates.FilingsOpens, ZaPayrollWindows.NeedsPayrollPlan(OpenFiling));
    }

    /// <summary>Raised when a South African payroll window changes employees, pay runs, payments or filings, so the payroll pages reload.</summary>
    public event EventHandler? Changed;

    public ZaEmployeeModalViewModel EmployeeModal { get; } = new();

    public ZaPayrollSetupModalViewModel SetupModal { get; } = new();

    public ZaPayRunModalViewModel PayRunModal { get; } = new();

    public ZaRemittanceModalViewModel RemittanceModal { get; } = new();

    public ZaPayrollFilingsModalViewModel FilingsModal { get; } = new();

    public ZaEmp201ModalViewModel Emp201Modal { get; } = new();

    public ZaUifDeclarationModalViewModel UifDeclarationModal { get; } = new();

    public ZaEmp501ModalViewModel Emp501Modal { get; } = new();

    public ZaFinalPayModalViewModel FinalPayModal { get; } = new();

    public void RaiseChanged() => Changed?.Invoke(this, EventArgs.Empty);

    /// <summary>Closes every South African payroll window: each view model the hub holds in a public property.</summary>
    public void CloseAll() => HeldWindows.CloseAll(this);

    public void CloseForCompanyChange() => CloseAll();

    // The filings window stays open under the EMP201, UIF and EMP501 windows, so it shows what they marked.
    private void OnWindowChanged(object? sender, EventArgs e)
    {
        if (FilingsModal.IsOpen)
            FilingsModal.Refresh();
        RaiseChanged();
    }

    #region Due dates

    /// <summary>Opens Record payments on a fund row's payment.</summary>
    internal void OpenPayment(DueDateRow row)
    {
        (string? agencyId, DateTime? month) = PaymentOf(row.Id);
        RemittanceModal.Open(agencyId, month);
    }

    /// <summary>The body and month a fund row's id names, such as fund:fund-1 and December 2026 for payroll-za:fund:fund-1:2026-12, or nulls for another id.</summary>
    internal static (string? AgencyId, DateTime? Month) PaymentOf(string id)
    {
        string[] parts = PartsOf(id);
        int at = parts.Length > 1 ? Array.FindIndex(parts, 1, p => MonthOf(p) != null) : -1;
        return at > 0 ? (string.Join(':', parts[..at]), MonthOf(parts[at])) : (null, null);
    }

    /// <summary>Opens the window for a filings row by the kind its id carries.</summary>
    internal void OpenFiling(DueDateRow row)
    {
        string[] parts = PartsOf(row.Id);
        string? key = parts.Length > 1 ? parts[1] : null;
        switch (ZaPayrollDueDates.KindOf(row.Id))
        {
            case ZaPayrollDueDates.Emp201 when MonthOf(key) is { } month:
                Emp201Modal.Open(month);
                return;
            case ZaPayrollDueDates.Uif when MonthOf(key) is { } month:
                UifDeclarationModal.Open(month);
                return;
            case ZaPayrollDueDates.Emp501 when key?.Split('-') is [var period, var year] && YearOf(year) is { } taxYear:
                Emp501Modal.Open(taxYear, period == "annual" ? ZaEmp501.Annual : ZaEmp501.Interim);
                return;
            case ZaPayrollDueDates.Irp5 when YearOf(key) is { } taxYear:
                FilingsModal.Open(1, taxYear);
                return;
            case ZaPayrollDueDates.Coida when YearOf(key) is { } taxYear:
                FilingsModal.Open(2, taxYear);
                return;
            case ZaPayrollDueDates.Leaver when parts.Length > 1 && LeaverOf(string.Join(':', parts[1..])) is { } employee:
                FinalPayModal.Open(employee);
                return;
            default:
                FilingsModal.Open();
                return;
        }
    }

    /// <summary>The parts of a row's id after payroll-za, the first being the row's kind.</summary>
    private static string[] PartsOf(string id) =>
        id.StartsWith(RowPrefix, StringComparison.Ordinal) ? id[RowPrefix.Length..].Split(':') : [];

    private static DateTime? MonthOf(string? text) =>
        DateTime.TryParseExact(text, "yyyy-MM", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime month) ? month : null;

    private static int? YearOf(string? text) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int year) ? year : null;

    private static Employee? LeaverOf(string employeeId) =>
        App.CompanyManager?.CompanyData?.Employees.FirstOrDefault(e => e.Id == employeeId);

    #endregion

    #region Final pay papers

    private async Task PrintIrp5Async(Employee employee)
    {
        if (App.CompanyManager?.CompanyData is not { } data || (employee.Za?.Leaving?.LastDay ?? employee.EndDate) is not { } lastDay)
            return;
        if (ZaPayrollFiles.EditionFor(lastDay) is not { } edition)
        {
            ShowPrinted("Argo Books doesn't have the South African payroll rates for {0}.".TranslateFormat(ZaRemittanceModalViewModel.MonthText(lastDay)));
            return;
        }

        ShowPrinted(await ZaPayrollFiles.SaveCertificatesPdfAsync(data, [ZaCertificates.ForLeaver(data, employee, edition)], copy: false));
    }

    private async Task PrintUi19Async(Employee employee)
    {
        if (App.CompanyManager?.CompanyData is { } data)
            ShowPrinted(await ZaPayrollFiles.SaveUi19Async(data, employee));
    }

    private async Task PrintServiceCertificateAsync(Employee employee, bool withReason)
    {
        if (App.CompanyManager?.CompanyData is { } data)
            ShowPrinted(await ZaPayrollFiles.SaveServiceCertificateAsync(data, employee, withReason));
    }

    private void ShowPrinted(string? message)
    {
        if (message != null)
            FinalPayModal.PapersNote = message;
    }

    #endregion
}
