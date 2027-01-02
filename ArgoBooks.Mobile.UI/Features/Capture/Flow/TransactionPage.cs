using System.ComponentModel;
using ArgoBooks.Mobile.UI.Controls;
using ArgoBooks.Mobile.UI.Features.Capture.Editor;
using ArgoBooks.Mobile.UI.Features.Capture.Model;
using ArgoBooks.Mobile.UI.Features.Capture.Photos;
using ArgoBooks.Mobile.UI.Features.More;
using ArgoBooks.Mobile.UI.Navigation;
using ArgoBooks.Mobile.UI.Platform;
using ArgoBooks.Shared.Mobile.V2;
using ArgoBooks.Shared.Sync.V2;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using ArgoBooks.Mobile.UI.Localization;

namespace ArgoBooks.Mobile.UI.Features.Capture.Flow;

/// <summary>Add expense, Add revenue, and changing an item that hasn't reached the computer yet.</summary>
public sealed class TransactionPage : DetailPage, IBackAware, INavigationAware
{
    private readonly TransactionEditorViewModel _editor;
    private readonly CaptureDeps? _deps;
    private readonly ReceiptPhotos _photos;
    private readonly Button _save;
    private readonly TextBlock _why;
    private bool _leaving;

    public TransactionPage(TransactionEditorViewModel editor, CaptureDeps? deps = null)
    {
        _editor = editor;
        _deps = deps;
        DataContext = editor;
        ShowClose = true;
        BackCommand = new CommunityToolkit.Mvvm.Input.RelayCommand(() => OnBackRequested());

        var attach = new Button();
        attach.Bind(ThemeProperty, attach.GetResourceObservable("IconButton"));
        ButtonAssist.SetIcon(attach, Icons.AttachFile);
        ToolTip.SetTip(attach, "Add a receipt photo".Translate());
        attach.Click += async (_, _) => await AddPhotoAsync();
        attach.IsVisible = deps is not null && editor.Mode == EditorMode.Manual;
        Actions = attach;

        _photos = new ReceiptPhotos { Height = 220, Margin = new Thickness(16, 8, 16, 0), ShowBar = false };
        var stack = new StackPanel();
        stack.Children.Add(_photos);
        stack.Children.Add(new TransactionEditorView { DataContext = editor });
        Content = stack;

        _save = new Button { HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center };
        _save.Bind(ThemeProperty, _save.GetResourceObservable("PrimaryButton"));
        _save.Click += (_, _) =>
        {
            if (editor.SaveCommand.CanExecute(null))
                editor.SaveCommand.Execute(null);
        };
        _why = SaveReason();
        Footer = new StackPanel { Spacing = 8, Children = { _why, _save } };

        editor.PropertyChanged += OnEditorChanged;
        editor.Saved += OnSaved;
        editor.Discarded += OnDiscarded;
        Refresh();
    }

    public TransactionEditorViewModel Editor => _editor;

    /// <summary>The line above the add button that says what is still missing while the button is off.</summary>
    internal static TextBlock SaveReason()
    {
        var why = new TextBlock { TextWrapping = Avalonia.Media.TextWrapping.Wrap, TextAlignment = Avalonia.Media.TextAlignment.Center, IsVisible = false };
        why.Classes.AddRange(["caption", "secondary"]);
        return why;
    }

    private void OnEditorChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(TransactionEditorViewModel.CanSave) or nameof(TransactionEditorViewModel.SaveText) or nameof(TransactionEditorViewModel.IsSaving)
            or nameof(TransactionEditorViewModel.SaveBlockedText) or nameof(TransactionEditorViewModel.Title) or nameof(TransactionEditorViewModel.HasPhotos))
            Refresh();
    }

    private void Refresh()
    {
        Title = _editor.Title;
        _save.Content = _editor.SaveText;
        _save.IsEnabled = _editor.CanSave;
        ButtonAssist.SetIsBusy(_save, _editor.IsSaving);
        _why.Text = _editor.SaveBlockedText;
        _why.IsVisible = _editor.SaveBlockedText is not null;
        _photos.IsVisible = _editor.Photos.Count > 0;
        _photos.Files = _editor.Photos.ToList();
    }

    /// <summary>Scans a receipt for the form being typed and saves it as a draft at once, so the photo is kept even if the app closes.</summary>
    private async Task AddPhotoAsync()
    {
        if (_deps is not { } deps || _editor.Books is not { } books)
            return;
        List<string> files;
        if (deps.Scanner.IsAvailable)
        {
            var result = await AppLock.WhileAway(() => deps.Scanner.ScanAsync(new ScanOptions(MaxPages: 10, AllowGalleryImport: true)));
            files = result.Outcome != ScanOutcome.Scanned ? [] : result.PageFiles.Count > 0 ? result.PageFiles.ToList() : result.PdfFile is { } pdf ? [pdf] : [];
        }
        else
            files = (await AppLock.WhileAway(() => deps.Picker.PickAsync(new PickRequest(PickKind.PhotosOrPdf, AllowMultiple: false)))).Select(p => p.Path).ToList();
        if (files.Count == 0)
            return;

        var all = _editor.Photos.Concat(files).ToList();
        var kind = _editor.IsExpense ? PhoneOpKinds.ExpenseAdd : PhoneOpKinds.RevenueAdd;
        var draft = await books.SaveDraftAsync(all, kind, PhoneOpSources.Manual);
        if (_editor.ItemId is { } old && old != draft.Id)
        {
            await books.DiscardAsync(old);
            await deps.Store.DeleteAsync(draft.CompanyUid, old);
        }
        var record = new CaptureRecord { DraftId = draft.Id, CompanyUid = draft.CompanyUid, CreatedAt = DateTime.UtcNow, ReadState = ReadState.NotRead };
        await deps.Store.SaveAsync(record);
        _editor.AdoptDraft(draft, record);
        Refresh();
    }

    public bool OnBackRequested()
    {
        if (_leaving)
            return false;
        _ = LeaveAsync();
        return true;
    }

    /// <summary>A form with a photo stays as a draft, a typed form without one asks before it is thrown away, and a changed waiting item asks to save.</summary>
    private async Task LeaveAsync()
    {
        if (_editor.Mode == EditorMode.EditPending)
        {
            if (await _editor.LeavePendingAsync())
                Close();
            return;
        }
        if (_editor.Mode != EditorMode.Manual || !_editor.HasInput)
        {
            Close();
            return;
        }
        if (_editor.ItemId is not null)
        {
            await _editor.PersistNowAsync();
            _deps?.Nav.Toast(Strings.KeptForLater);
            Close();
            return;
        }
        var choice = await (_deps?.Sheets ?? Sheets.CaptureSheets.Instance).AskLeaveAsync(canKeep: false);
        if (choice == LeaveChoice.Discard)
            Close();
    }

    private void Close()
    {
        _leaving = true;
        (_deps?.Nav ?? AppCaptureNav.Instance).Close();
    }

    private void OnSaved(object? sender, PendingItem item)
    {
        _leaving = true;
        var nav = _deps?.Nav ?? AppCaptureNav.Instance;
        nav.Toast(_editor.LastSavedMessage ?? Strings.Saved(_editor.IsExpense));
        nav.Close();
    }

    private void OnDiscarded(object? sender, EventArgs e)
    {
        _leaving = true;
        var nav = _deps?.Nav ?? AppCaptureNav.Instance;
        nav.Toast(Strings.DiscardedReceipt);
        nav.Close();
    }

    void INavigationAware.OnClosed()
    {
        _editor.PropertyChanged -= OnEditorChanged;
        _editor.Saved -= OnSaved;
        _editor.Discarded -= OnDiscarded;
    }
}
