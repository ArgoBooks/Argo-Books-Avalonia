using ArgoBooks.Core.Data;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>
/// The Document numbers window, opened from the Invoices page and from Edit Company. It edits the
/// company's number series through <see cref="DocumentNumbersEditor"/> and saves them as one step that undo can take back.
/// </summary>
public partial class DocumentNumbersModalViewModel : ViewModelBase
{
    private readonly Func<DateTime> _today;
    private Action? _onSaved;
    private CompanyData? _data;

    public DocumentNumbersModalViewModel() : this(() => DateTime.Today)
    {
    }

    /// <param name="today">The day the window works out next numbers for, which tests set.</param>
    public DocumentNumbersModalViewModel(Func<DateTime> today)
    {
        _today = today;
    }

    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    private DocumentNumbersEditor? _editor;

    /// <summary>Opens the window on the open company. <paramref name="onSaved"/> runs after a save that changed something.</summary>
    public void Open(Action? onSaved = null)
    {
        if (App.CompanyManager?.CompanyData is { } data)
            Open(data, onSaved);
    }

    /// <summary>Opens the window on <paramref name="data"/>.</summary>
    public void Open(CompanyData data, Action? onSaved = null)
    {
        _onSaved = onSaved;
        _data = data;
        Editor = new DocumentNumbersEditor(data, _today());
        IsOpen = true;
    }

    [RelayCommand]
    private void Close() => IsOpen = false;

    [RelayCommand]
    private void Save()
    {
        if (Editor == null) return;

        var history = _data == null ? null : HistoryFields.DocumentNumbers.Capture(_data);
        var change = Editor.Save();
        if (change == null && !Editor.CanSave) return;

        if (change != null)
        {
            if (history != null)
                HistoryFields.DocumentNumbers.Note(history, _data!);
            App.UndoRedoManager.RecordAction(new DelegateAction(
                "Change document numbers".Translate(),
                () =>
                {
                    change.Undo();
                    App.CompanyManager?.MarkAsChanged();
                },
                () =>
                {
                    change.Redo();
                    App.CompanyManager?.MarkAsChanged();
                }));
            App.CompanyManager?.MarkAsChanged();
            _onSaved?.Invoke();
        }

        IsOpen = false;
    }
}
