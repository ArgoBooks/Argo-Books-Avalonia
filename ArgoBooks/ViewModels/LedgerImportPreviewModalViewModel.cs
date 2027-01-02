using System.Collections.ObjectModel;
using ArgoBooks.Core.Services.LedgerImport;
using ArgoBooks.Localization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>Shows what a QuickBooks Desktop, Reckon or Tally file will bring in, and what it leaves out, before anything is written.</summary>
public partial class LedgerImportPreviewModalViewModel : ViewModelBase, ICompanyWindow
{
    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    private string _title = "";

    [ObservableProperty]
    private string _subtitle = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEmpty))]
    private bool _canImport;

    public bool IsEmpty => !CanImport;

    [ObservableProperty]
    private string _leftOutTitle = "";

    [ObservableProperty]
    private bool _hasLeftOut;

    public ObservableCollection<LedgerPlanRow> Rows { get; } = [];

    public ObservableCollection<LedgerLeftOut> LeftOut { get; } = [];

    private TaskCompletionSource<bool>? _completion;

    /// <summary>Returns true when the person chooses to import.</summary>
    public Task<bool> ShowAsync(LedgerImportPlan plan, LedgerText text)
    {
        // A second preview cannot start while one is on screen, and replacing it would strand the first caller.
        if (_completion != null)
            return Task.FromResult(false);

        Title = "Import from {0}".TranslateFormat(plan.ProgramName);
        Subtitle = string.Join(", ", plan.File.FileNames.Select(Path.GetFileName));
        CanImport = !plan.IsEmpty;

        Rows.Clear();
        foreach (var row in plan.Rows(text))
            Rows.Add(row);

        LeftOut.Clear();
        foreach (var item in plan.LeftOut)
            LeftOut.Add(item);
        HasLeftOut = LeftOut.Count > 0;
        LeftOutTitle = "Left out ({0})".TranslateFormat(LeftOut.Count);

        _completion = new TaskCompletionSource<bool>();
        IsOpen = true;
        return _completion.Task;
    }

    [RelayCommand]
    private void Import() => Complete(CanImport);

    [RelayCommand]
    private void Cancel() => Complete(false);

    public void CloseForCompanyChange() => Complete(false);

    private void Complete(bool import)
    {
        IsOpen = false;
        Rows.Clear();
        LeftOut.Clear();
        var completion = _completion;
        _completion = null;
        completion?.TrySetResult(import);
    }
}
