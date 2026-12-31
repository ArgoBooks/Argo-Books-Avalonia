using System.Collections.ObjectModel;
using ArgoBooks.Core.Services.BooksImport;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>What a move from Xero or MYOB brings in and what stays behind, so nothing is saved until the person chooses Import.</summary>
public partial class BooksImportSummaryViewModel : ViewModelBase, ICompanyWindow
{
    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    private string _title = string.Empty;

    [ObservableProperty]
    private bool _canImport;

    public ObservableCollection<BooksSummaryRow> Rows { get; } = [];

    private TaskCompletionSource<bool>? _completionSource;

    /// <summary>Shows the rows and returns true when the person chooses Import.</summary>
    public Task<bool> ShowAsync(BooksSource source, IReadOnlyList<BooksSummaryRow> rows, bool canImport)
    {
        _completionSource?.TrySetResult(false);

        Rows.Clear();
        foreach (var row in rows)
            Rows.Add(row);
        Title = "Bring in from {0}".TranslateFormat(BooksImportRows.SourceName(source));
        CanImport = canImport;

        _completionSource = new TaskCompletionSource<bool>();
        IsOpen = true;
        return _completionSource.Task;
    }

    [RelayCommand]
    private void Import()
    {
        if (CanImport)
            Close(true);
    }

    [RelayCommand]
    private void Cancel() => Close(false);

    /// <summary>Calls the move off, since the company it was going into has closed.</summary>
    public void CloseForCompanyChange() => Close(false);

    private void Close(bool import)
    {
        IsOpen = false;
        Rows.Clear();
        _completionSource?.TrySetResult(import);
        _completionSource = null;
    }
}
