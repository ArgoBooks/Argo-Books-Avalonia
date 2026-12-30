using System.Collections.ObjectModel;
using System.ComponentModel;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Services;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>What a tag change did to tag names, so a page filtering by a tag can follow it.</summary>
public sealed class TagsChangedEventArgs(string? renamedFrom = null, string? renamedTo = null, string? deleted = null) : EventArgs
{
    public string? RenamedFrom { get; } = renamedFrom;
    public string? RenamedTo { get; } = renamedTo;
    public string? Deleted { get; } = deleted;
}

/// <summary>One line of the Manage Tags window: a tag, how many customers have it, and its rename state.</summary>
public partial class ManageTagRow(string name, int customers, TagChip chip) : ObservableObject
{
    public string Name { get; } = name;
    public int Customers { get; } = customers;

    public string CountText => Customers == 1
        ? "1 customer".Translate()
        : "{0} customers".TranslateFormat(Customers);

    /// <summary>The name and colour; its ChooseColorCommand changes the tag's colour at once.</summary>
    public TagChip Chip { get; } = chip;

    [ObservableProperty]
    private bool _isRenaming;

    [ObservableProperty]
    private string _renameText = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasRenameError))]
    private string? _renameError;

    public bool HasRenameError => RenameError != null;
}

/// <summary>
/// The Manage Tags window: every tag with its customer count, where a tag is added, recoloured, renamed
/// (or combined with another) and deleted, and the Add Tag modal. Each change is one undo step.
/// </summary>
public partial class ManageTagsViewModel : ViewModelBase
{
    [ObservableProperty]
    private bool _isOpen;

    public ObservableCollection<ManageTagRow> Rows { get; } = [];

    public bool HasTags => Rows.Count > 0;

    /// <summary>Raised after every change, undo and redo.</summary>
    public event EventHandler<TagsChangedEventArgs>? TagsChanged;

    public void Open()
    {
        LoadRows();
        IsOpen = true;
    }

    [RelayCommand]
    private void Close() => IsOpen = false;

    #region Add Tag

    [ObservableProperty]
    private bool _isAddOpen;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AddPreviewName))]
    private string _addName = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAddGray), nameof(IsAddRed), nameof(IsAddYellow), nameof(IsAddGreen), nameof(IsAddBlue))]
    private CustomerTagColor _addColor;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAddNameError))]
    private string? _addNameError;

    public bool HasAddNameError => AddNameError != null;

    public bool IsAddGray => AddColor == CustomerTagColor.Gray;
    public bool IsAddRed => AddColor == CustomerTagColor.Red;
    public bool IsAddYellow => AddColor == CustomerTagColor.Yellow;
    public bool IsAddGreen => AddColor == CustomerTagColor.Green;
    public bool IsAddBlue => AddColor == CustomerTagColor.Blue;

    /// <summary>The preview chip's text, so an empty box still shows how the tag will look.</summary>
    public string AddPreviewName => CustomerTags.Clean(AddName) ?? "Tag name".Translate();

    private Action<string>? _onAdded;

    /// <summary>Opens the Add Tag modal with <paramref name="name"/> filled in; <paramref name="onAdded"/> gets the saved tag.</summary>
    public void OpenAdd(string? name, Action<string>? onAdded = null)
    {
        AddName = CustomerTags.Clean(name) ?? string.Empty;
        AddColor = CustomerTagColor.Gray;
        AddNameError = null;
        _onAdded = onAdded;
        IsAddOpen = true;
    }

    [RelayCommand]
    private void OpenAddTag() => OpenAdd(null);

    partial void OnAddNameChanged(string value) => AddNameError = null;

    [RelayCommand]
    private void SelectAddColor(CustomerTagColor color) => AddColor = color;

    [RelayCommand]
    private void CloseAdd()
    {
        IsAddOpen = false;
        _onAdded = null;
    }

    [RelayCommand]
    private void SaveAdd()
    {
        if (Data is not { } data)
            return;

        if (CustomerTags.Clean(AddName) is not { } name)
        {
            AddNameError = "Enter a tag name.".Translate();
            return;
        }

        if (CustomerTags.Exists(data, name))
        {
            AddNameError = "A tag with this name already exists.".Translate();
            return;
        }

        var color = AddColor;
        var onAdded = _onAdded;
        Change(data, $"Add tag '{name}'", () =>
        {
            CustomerTags.SetColor(data.Settings, name, color);
            return 0;
        }, new TagsChangedEventArgs(), new TagsChangedEventArgs());
        CloseAdd();
        onAdded?.Invoke(name);
    }

    #endregion

    private static CompanyData? Data => App.CompanyManager?.CompanyData;

    private void LoadRows()
    {
        Rows.Clear();
        if (Data is { } data)
        {
            foreach (var (tag, customers) in CustomerTags.Counts(data))
            {
                var row = new ManageTagRow(tag, customers, TagChip.For(data.Settings, tag));
                row.Chip.PropertyChanged += (_, e) => OnChipChanged(row, e);
                Rows.Add(row);
            }
        }
        OnPropertyChanged(nameof(HasTags));
    }

    private void OnChipChanged(ManageTagRow row, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(TagChip.Color) && Data is { } data
            && row.Chip.Color != CustomerTags.ColorOf(data.Settings, row.Name))
            ApplyColor(data, row.Name, row.Chip.Color);
    }

    [RelayCommand]
    private void StartRename(ManageTagRow row)
    {
        foreach (var other in Rows)
        {
            other.IsRenaming = false;
            other.RenameError = null;
        }
        row.RenameText = row.Name;
        row.IsRenaming = true;
    }

    [RelayCommand]
    private void CancelRename(ManageTagRow row)
    {
        row.IsRenaming = false;
        row.RenameError = null;
    }

    [RelayCommand]
    private async Task SaveRenameAsync(ManageTagRow row)
    {
        if (Data is not { } data)
            return;

        if (CustomerTags.Clean(row.RenameText) is not { } newName)
        {
            row.RenameError = "Enter a tag name.".Translate();
            return;
        }

        if (newName == row.Name)
        {
            CancelRename(row);
            return;
        }

        if (CustomerTags.IsOtherTag(data, row.Name, newName))
        {
            var existing = CustomerTags.Spelling(data, newName);
            if (!await ConfirmCombineAsync(existing, row.Name))
                return;
        }

        var from = row.Name;
        var combined = CustomerTags.IsOtherTag(data, from, newName);
        Change(data, $"Edit tag '{from}'",
            () => CustomerTags.Rename(data, from, newName),
            new TagsChangedEventArgs(renamedFrom: from, renamedTo: newName),
            // The combined-into tag still exists after an undo, so a filter on it stays put.
            combined ? new TagsChangedEventArgs() : new TagsChangedEventArgs(renamedFrom: newName, renamedTo: from));
    }

    [RelayCommand]
    private async Task DeleteAsync(ManageTagRow row)
    {
        if (Data is not { } data)
            return;

        var message = row.Customers switch
        {
            0 => "Delete the {0} tag?".TranslateFormat(row.Name),
            1 => "Remove {0} from 1 customer?".TranslateFormat(row.Name),
            _ => "Remove {0} from {1} customers?".TranslateFormat(row.Name, row.Customers)
        };
        if (!await ConfirmDeleteAsync("Delete Tag".Translate(), message))
            return;

        var tag = row.Name;
        Change(data, $"Delete tag '{tag}'",
            () => CustomerTags.Remove(data, tag),
            new TagsChangedEventArgs(deleted: tag),
            new TagsChangedEventArgs());
    }

    private static async Task<bool> ConfirmCombineAsync(string existing, string from)
    {
        var dialog = App.ConfirmationDialog;
        if (dialog == null)
            return false;

        var result = await dialog.ShowAsync(new ConfirmationDialogOptions
        {
            Title = "Combine Tags".Translate(),
            Message = "{0} already exists. Combine {1} with it?".TranslateFormat(existing, from),
            PrimaryButtonText = "Combine".Translate(),
            CancelButtonText = "Cancel".Translate()
        });
        return result == ConfirmationResult.Primary;
    }

    private void ApplyColor(CompanyData data, string tag, CustomerTagColor color) =>
        Change(data, $"Edit tag '{tag}'", () =>
        {
            CustomerTags.SetColor(data.Settings, tag, color);
            return 0;
        }, new TagsChangedEventArgs(), new TagsChangedEventArgs());

    /// <summary>Runs the change and records it as one undo step that restores every customer's tags and the colours.</summary>
    private void Change(CompanyData data, string description, Func<int> apply, TagsChangedEventArgs forward, TagsChangedEventArgs reverse)
    {
        var tagsBefore = data.Customers.ToDictionary(c => c, c => new List<string>(c.Tags));
        var colorsBefore = new Dictionary<string, CustomerTagColor>(data.Settings.CustomerTagColors);

        apply();

        var changed = data.Customers.Where(c => !c.Tags.SequenceEqual(tagsBefore[c])).ToList();
        var tagsAfter = changed.ToDictionary(c => c, c => new List<string>(c.Tags));
        var colorsAfter = new Dictionary<string, CustomerTagColor>(data.Settings.CustomerTagColors);

        void Restore(Dictionary<Customer, List<string>> tags, Dictionary<string, CustomerTagColor> colors, TagsChangedEventArgs args)
        {
            foreach (var (customer, list) in tags)
            {
                customer.Tags.Clear();
                customer.Tags.AddRange(list);
            }
            data.Settings.CustomerTagColors = new(colors);
            data.MarkAsModified();
            LoadRows();
            TagsChanged?.Invoke(this, args);
        }

        var tagsBeforeChanged = changed.ToDictionary(c => c, c => tagsBefore[c]);
        var history = HistoryFields.ForEach(changed.Select(c => (c.Name, HistoryFields.OneChange("Tags", CustomerTags.Join(tagsBefore[c]), CustomerTags.Join(c.Tags)))));
        foreach (var tag in colorsBefore.Keys.Union(colorsAfter.Keys))
        {
            var oldColor = colorsBefore.TryGetValue(tag, out var was) ? HistoryFields.Words(was) : string.Empty;
            var newColor = colorsAfter.TryGetValue(tag, out var now) ? HistoryFields.Words(now) : string.Empty;
            HistoryFields.AddIfDifferent(history, $"Tag color ({tag})", oldColor, newColor);
        }
        HistoryFields.Note(history);
        App.UndoRedoManager.RecordAction(new DelegateAction(description,
            () => Restore(tagsBeforeChanged, colorsBefore, reverse),
            () => Restore(tagsAfter, colorsAfter, forward)));

        data.MarkAsModified();
        LoadRows();
        TagsChanged?.Invoke(this, forward);
    }
}
