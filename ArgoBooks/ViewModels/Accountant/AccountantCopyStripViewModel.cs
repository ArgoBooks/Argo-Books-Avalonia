using ArgoBooks.Core.Models;
using ArgoBooks.Core.Services.Accountant;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>The strip under the title bar while a copy is out (on the client's side) or open (on the accountant's), with what can be done about it.</summary>
public sealed partial class AccountantCopyStripViewModel : ViewModelBase
{
    private Func<Task>? _primary;
    private Func<Task>? _secondary;
    private Func<Task>? _tertiary;

    [ObservableProperty]
    private bool _isVisible;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsClientSide))]
    private bool _isAccountantSide;

    public bool IsClientSide => !IsAccountantSide;

    [ObservableProperty]
    private string _title = string.Empty;

    [ObservableProperty]
    private string _detail = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPrimaryAction))]
    private string _primaryAction = string.Empty;

    public bool HasPrimaryAction => PrimaryAction.Length > 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSecondaryAction))]
    private string _secondaryAction = string.Empty;

    public bool HasSecondaryAction => SecondaryAction.Length > 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasTertiaryAction))]
    private string _tertiaryAction = string.Empty;

    public bool HasTertiaryAction => TertiaryAction.Length > 0;

    /// <summary>The client's side: who has the books, to which date and since when, or that the changes came back through Argo.</summary>
    /// <param name="reviewArrived">Opens the changes that came back through Argo, or null when none have.</param>
    public void ShowClient(OutstandingCopy copy, Func<Task> takeBack, Func<Task> openChanges, Func<Task>? reviewArrived)
    {
        var name = AccountantCopyText.Name(copy.Accountant);
        IsAccountantSide = false;
        if (reviewArrived != null)
        {
            Title = "{0} sent your books back".TranslateFormat(name);
            Detail = "Review the changes, then accept them or turn them down.".Translate();
            Set(("Review changes".Translate(), reviewArrived), ("Take the books back".Translate(), takeBack), default);
        }
        else
        {
            Title = "{0} has your books up to {1}".TranslateFormat(name, DateFormatService.Format(copy.DividingDate));
            Detail = "Sent {0}. Records dated up to then can't be changed until the changes come back. You can still add new ones."
                .TranslateFormat(DateFormatService.Format(copy.SentAt.ToLocalTime()));
            Set(default, ("Take the books back".Translate(), takeBack), ("Open changes...".Translate(), openChanges));
        }
        IsVisible = true;
    }

    /// <summary>The accountant's side: whose copy it is, the dividing date and how many changes so far.</summary>
    public void ShowAccountant(AccountantCopySession session, int changes, Func<Task> review, Func<Task> sendBack)
    {
        var copy = session.Copy;
        IsAccountantSide = true;
        Title = string.IsNullOrWhiteSpace(copy.OwnerName)
            ? "Accountant's copy of {0}".TranslateFormat(copy.CompanyName)
            : "Accountant's copy of {0}, from {1}".TranslateFormat(copy.CompanyName, copy.OwnerName!);
        if (session.SentBackAt is { } sent)
        {
            Detail = "You sent the changes back on {0}. This copy is read only now.".TranslateFormat(DateFormatService.Format(sent.ToLocalTime()));
            Set(default, default, default);
        }
        else
        {
            var dividing = DateFormatService.Format(session.DividingDate);
            Detail = changes == 1
                ? "You can change records dated up to {0}. Records after that are read only. 1 change so far.".TranslateFormat(dividing)
                : "You can change records dated up to {0}. Records after that are read only. {1} changes so far.".TranslateFormat(dividing, changes);
            Set(("Send changes back".Translate(), sendBack), ("Review changes".Translate(), review), default);
        }
        IsVisible = true;
    }

    public void Hide()
    {
        IsVisible = false;
        Set(default, default, default);
    }

    private void Set((string Text, Func<Task> Run) primary, (string Text, Func<Task> Run) secondary, (string Text, Func<Task> Run) tertiary)
    {
        PrimaryAction = primary.Text ?? string.Empty;
        _primary = primary.Run;
        SecondaryAction = secondary.Text ?? string.Empty;
        _secondary = secondary.Run;
        TertiaryAction = tertiary.Text ?? string.Empty;
        _tertiary = tertiary.Run;
    }

    [RelayCommand]
    private Task Primary() => _primary?.Invoke() ?? Task.CompletedTask;

    [RelayCommand]
    private Task Secondary() => _secondary?.Invoke() ?? Task.CompletedTask;

    [RelayCommand]
    private Task Tertiary() => _tertiary?.Invoke() ?? Task.CompletedTask;
}
