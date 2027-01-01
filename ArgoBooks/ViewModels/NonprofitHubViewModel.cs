using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Nonprofit;

namespace ArgoBooks.ViewModels;

/// <summary>Holds every nonprofit window, so the shell and the nonprofit pages share one object for funds, grants and receipts.</summary>
public partial class NonprofitHubViewModel : ViewModelBase, ICompanyWindow
{
    public NonprofitHubViewModel()
    {
        Fund.Saved += (_, _) => RaiseChanged();
        Grant.Saved += (_, _) => RaiseChanged();
        IssueReceipts.Issued += (_, _) => RaiseChanged();
        Setup.Saved += (_, _) => RaiseChanged();
        Grant.SetupRequested += (_, _) => Setup.Open();
        IssueReceipts.SetupRequested += (_, _) => Setup.Open();
    }

    public FundModalViewModel Fund { get; } = new();

    public GrantModalViewModel Grant { get; } = new();

    public IssueReceiptsModalViewModel IssueReceipts { get; } = new();

    public NonprofitSetupModalViewModel Setup { get; } = new();

    /// <summary>Raised when a nonprofit window changes funds, grants, receipts or the setup, so the pages reload.</summary>
    public event EventHandler? Changed;

    public void RaiseChanged() => Changed?.Invoke(this, EventArgs.Empty);

    /// <summary>The company's funds, grants and receipts, made on first use.</summary>
    public static NonprofitBooks BooksOf(CompanyData data) => data.Nonprofit ??= new NonprofitBooks();

    public void CloseAll() => HeldWindows.CloseAll(this);

    public void CloseForCompanyChange() => CloseAll();
}
