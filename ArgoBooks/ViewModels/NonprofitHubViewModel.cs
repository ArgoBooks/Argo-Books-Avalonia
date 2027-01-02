using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Nonprofit;

namespace ArgoBooks.ViewModels;

/// <summary>Holds every nonprofit window, so the shell and the nonprofit pages share one object for funds, grants, receipts and Gift Aid.</summary>
public partial class NonprofitHubViewModel : ViewModelBase, ICompanyWindow
{
    public NonprofitHubViewModel()
    {
        Changes = new NonprofitChanges(RaiseChanged);
        Fund = new FundModalViewModel(Changes);
        Transfer = new FundTransferModalViewModel(Changes);
        Grant = new GrantModalViewModel(Changes);
        IssueReceipts = new IssueReceiptsModalViewModel();
        Setup = new NonprofitSetupModalViewModel(Changes);
        Declaration = new GiftAidDeclarationModalViewModel(Changes);
        Claim = new GiftAidClaimModalViewModel(Changes);

        IssueReceipts.Issued += (_, _) => RaiseChanged();
        Grant.SetupRequested += (_, _) => Setup.Open(NonprofitSetupModalViewModel.ReceiptsTab);
        IssueReceipts.SetupRequested += (_, _) => Setup.Open(NonprofitSetupModalViewModel.ReceiptsTab);
    }

    /// <summary>Records each window's change as one undo step and reloads the pages.</summary>
    public NonprofitChanges Changes { get; }

    public FundModalViewModel Fund { get; }

    public FundTransferModalViewModel Transfer { get; }

    public GrantModalViewModel Grant { get; }

    public IssueReceiptsModalViewModel IssueReceipts { get; }

    public NonprofitSetupModalViewModel Setup { get; }

    public GiftAidDeclarationModalViewModel Declaration { get; }

    public GiftAidClaimModalViewModel Claim { get; }

    /// <summary>Raised when a nonprofit window changes funds, grants, receipts, Gift Aid records or the setup, including by undo, so the pages reload.</summary>
    public event EventHandler? Changed;

    public void RaiseChanged() => Changed?.Invoke(this, EventArgs.Empty);

    /// <summary>The company's funds, grants and receipts, made on first use.</summary>
    public static NonprofitBooks BooksOf(CompanyData data) => data.Nonprofit ??= new NonprofitBooks();

    public void CloseAll() => HeldWindows.CloseAll(this);

    public void CloseForCompanyChange()
    {
        CloseAll();
        Changes.Forget();
    }
}
