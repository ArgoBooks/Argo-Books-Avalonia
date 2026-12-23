using ArgoBooks.Mobile.UI.Navigation;
using ArgoBooks.Shared.Mobile.V2;
using ArgoBooks.Shared.Sync.V2;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.Mobile.UI.ViewModels;

/// <summary>A base for view models that show the books, whose Books, Snapshot, Pending and Status stay current and change only on the UI thread.</summary>
public abstract partial class BooksViewModel : ObservableObject, INavigationAware, IDisposable
{
    private readonly BooksObserver _observer;
    private string? _companyUid;

    protected BooksViewModel(IBooksHub? hub = null)
    {
        _observer = new BooksObserver(OnObserved, hub);
        Capture();
        _companyUid = Books?.CompanyUid;
    }

    public IBooksHub? Hub => _observer.Hub;

    /// <summary>The company shown, or null before pairing.</summary>
    [ObservableProperty]
    public partial IBooks? Books { get; private set; }

    /// <summary>The books from the computer, or null until the first copy arrives.</summary>
    [ObservableProperty]
    public partial PhoneSnapshot? Snapshot { get; private set; }

    /// <summary>Items made on this phone that the books don't have yet, plus booked ones for 30 days, newest first.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<PendingItem> Pending { get; private set; } = [];

    [ObservableProperty]
    public partial SyncStatus Status { get; private set; } = SyncStatus.Empty;

    /// <summary>The company name for titles: from the books, or the label it was paired with.</summary>
    [ObservableProperty]
    public partial string CompanyName { get; private set; } = string.Empty;

    public virtual void OnNavigatedTo(RouteRequest request)
    {
    }

    public virtual void OnNavigatedFrom()
    {
    }

    public virtual void OnClosed() => Dispose();

    public void Dispose()
    {
        _observer.Dispose();
        GC.SuppressFinalize(this);
    }

    /// <summary>Runs on the UI thread after the books, pending items or status change; build the rows again here.</summary>
    protected virtual void OnBooksChanged()
    {
    }

    /// <summary>Runs before OnBooksChanged when the user switched to another company; reset filters and selections here.</summary>
    protected virtual void OnCompanyChanged()
    {
    }

    /// <summary>Fetches the latest books and sends what waits; pull to refresh and the sync chip bind to it.</summary>
    [RelayCommand]
    private async Task RefreshAsync()
    {
        if (Books is not { } books)
            return;
        await books.RefreshAsync();
        if (!books.Status.Online && MobileApp.HasRoot)
            MobileApp.Snackbars.Show(SyncNotices.OfflineText(books.Status), icon: Icons.CloudOff);
    }

    private void OnObserved()
    {
        Capture();
        var uid = Books?.CompanyUid;
        if (!string.Equals(uid, _companyUid, StringComparison.Ordinal))
        {
            _companyUid = uid;
            OnCompanyChanged();
        }
        OnBooksChanged();
    }

    private void Capture()
    {
        var books = _observer.Books;
        Books = books;
        Snapshot = books?.Snapshot;
        Pending = books?.Pending ?? [];
        Status = books?.Status ?? SyncStatus.Empty;
        CompanyName = books?.CompanyName ?? string.Empty;
    }
}
