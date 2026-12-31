using System.Windows.Input;
using ArgoBooks.Core.Services.Accountant;
using CommunityToolkit.Mvvm.ComponentModel;

namespace ArgoBooks.ViewModels;

/// <summary>A line in a list of what can or cannot be done in a copy, with a tick or a lock.</summary>
public sealed record AccountantRule(string Text, bool Allowed)
{
    public bool IsLocked => !Allowed;
}

/// <summary>One kind of record and how many of it the accountant changed, added and removed; a zero shows as blank.</summary>
public sealed record AccountantChangeCount(string Kind, string Changed, string Added, string Removed)
{
    public static AccountantChangeCount From(string kind, int changed, int added, int removed) =>
        new(kind, Blank(changed), Blank(added), Blank(removed));

    private static string Blank(int n) => n == 0 ? string.Empty : n.ToString(System.Globalization.CultureInfo.CurrentCulture);
}

/// <summary>One field of a changed record, before and after; a row for an added record shows only its amount here.</summary>
public sealed record AccountantFieldChange(string Field, string Before, string After)
{
    public bool HasField => Field.Length > 0;

    public bool HasBefore => Before.Length > 0;
}

/// <summary>One change in the review window: the record, what changed in it, and the accountant's note.</summary>
public sealed class AccountantChangeRow
{
    public string Kind { get; init; } = string.Empty;
    public string Date { get; init; } = string.Empty;
    public string What { get; init; } = string.Empty;
    public string Note { get; init; } = string.Empty;
    public bool HasNote => Note.Length > 0;
    public IReadOnlyList<AccountantFieldChange> Fields { get; init; } = [];
    public bool HasChange => Fields.Count > 0;

    /// <summary>"Show all 6" on a row that folds several records with the same change together.</summary>
    public string MoreText { get; init; } = string.Empty;
    public bool HasMore => MoreText.Length > 0;

    /// <summary>The records a folded row stands for, shown in its place when it is opened.</summary>
    public IReadOnlyList<AccountantChangeRow> Children { get; init; } = [];

    public ICommand? ShowAllCommand { get; set; }
}

/// <summary>A group of changes in the review window, such as everything the accountant added.</summary>
public sealed class AccountantChangeGroup
{
    public string Title { get; init; } = string.Empty;
    public string Detail { get; init; } = string.Empty;
    public bool HasDetail => Detail.Length > 0;
    public System.Collections.ObjectModel.ObservableCollection<AccountantChangeRow> Rows { get; init; } = [];
}

/// <summary>A value both sides changed, with the client's pick between theirs and the accountant's.</summary>
public sealed partial class AccountantClashRow : ObservableObject
{
    public required ChangeClash Clash { get; init; }
    public string Title { get; init; } = string.Empty;
    public string Detail { get; init; } = string.Empty;
    public string Yours { get; init; } = string.Empty;
    public string Theirs { get; init; } = string.Empty;

    [ObservableProperty]
    private bool _keepYours;

    [ObservableProperty]
    private bool _keepTheirs;

    partial void OnKeepYoursChanged(bool value)
    {
        if (value)
            KeepTheirs = false;
    }

    partial void OnKeepTheirsChanged(bool value)
    {
        if (value)
            KeepYours = false;
    }

    /// <summary>The pick, or null while neither is chosen.</summary>
    public ClashChoice? Choice => KeepYours ? ClashChoice.Client : KeepTheirs ? ClashChoice.Accountant : null;
}
