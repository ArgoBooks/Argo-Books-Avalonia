using System.Collections.ObjectModel;
using System.Globalization;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Details;
using ArgoBooks.Core.EInvoicing.French;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>One address the national directory holds for a customer, which the owner picks for their invoices.</summary>
public partial class FrenchDirectoryOption(FrenchDirectoryEntry entry, string title, string detail) : ObservableObject
{
    public FrenchDirectoryEntry Entry { get; } = entry;
    public string Title { get; } = title;
    public string Detail { get; } = detail;
    public string Identifier => Entry.Identifier;

    [ObservableProperty]
    private bool _isSelected;
}

/// <summary>The French rows of the customer window: the SIREN and SIRET, and where the national directory says their invoices go.</summary>
public partial class CustomerEInvoicingFieldsViewModel
{
    /// <summary>Stands in for the platform's directory lookup when set, as the screens tool does; null asks the open company's platform.</summary>
    public static Func<string, Task<IReadOnlyList<FrenchDirectoryEntry>>>? FrenchDirectoryLookup { get; set; }

    /// <summary>The clock the "checked" line reads; the screens tool sets the day it shows.</summary>
    internal static Func<DateTime> Now { get; set; } = () => DateTime.Now;

    public bool ShowFrance => Country == EInvoiceCountry.France && IsBusiness;

    [ObservableProperty]
    private string _franceSiret = "";

    public ObservableCollection<FrenchDirectoryOption> DirectoryOptions { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDirectoryResult), nameof(DirectoryFoundText), nameof(DirectoryCheckedText), nameof(DirectoryReceives))]
    private FrenchDirectoryEntry? _directoryHeadline;

    public bool HasDirectoryResult => DirectoryHeadline != null;

    public bool DirectoryReceives => DirectoryHeadline?.IsActive == true;

    public string DirectoryFoundText => DirectoryHeadline is not { } found ? string.Empty
        : found.IsActive ? "{0} receives e-invoices".TranslateFormat(found.Name)
        : "{0} has no live address yet".TranslateFormat(found.Name);

    public string DirectoryCheckedText => DirectoryHeadline is not { } found ? string.Empty
        : found.CheckedAt.Date == Now().Date
            ? "Checked today at {0}".TranslateFormat(found.CheckedAt.ToString("t", CultureInfo.CurrentCulture))
            : "Checked {0}".TranslateFormat(DateFormatService.Format(found.CheckedAt));

    public bool HasManyDirectoryOptions => DirectoryOptions.Count > 1;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDirectoryProblem))]
    private string? _directoryProblem;

    public bool HasDirectoryProblem => !string.IsNullOrEmpty(DirectoryProblem);

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(LookUpDirectoryCommand))]
    private bool _isLookingUpDirectory;

    [RelayCommand(CanExecute = nameof(CanLookUpDirectory))]
    private async Task LookUpDirectory()
    {
        DirectoryProblem = null;
        var siren = FrenchIds.Digits(LegalId);
        if (!FrenchIds.IsSiren(siren))
        {
            DirectoryProblem = "Enter the customer's 9-digit SIREN first.".Translate();
            return;
        }
        var lookup = FrenchDirectoryLookup
                     ?? (App.CompanyManager?.CompanyData is { } data ? s => FrenchPlatformActions.LookUpAsync(data, s) : null);
        if (lookup == null)
        {
            DirectoryProblem = FrenchPlatformMessages.NotConnected.Translate();
            return;
        }
        IsLookingUpDirectory = true;
        try
        {
            ShowDirectory(await lookup(siren), FrenchIds.Digits(FranceSiret));
            if (!HasDirectoryResult)
                DirectoryProblem = "The national directory has no business with this SIREN.".Translate();
        }
        catch (HttpRequestException)
        {
            DirectoryProblem = "Couldn't reach your platform. Try again in a moment.".Translate();
        }
        catch (FrenchPlatformException ex)
        {
            DirectoryProblem = ex.Message.Translate();
        }
        finally
        {
            IsLookingUpDirectory = false;
        }
    }

    private bool CanLookUpDirectory() => !IsLookingUpDirectory;

    /// <summary>Lists what the directory holds, with the address for the customer's SIRET chosen, else the whole company.</summary>
    public void ShowDirectory(IReadOnlyList<FrenchDirectoryEntry> entries, string? siret)
    {
        DirectoryOptions.Clear();
        DirectoryHeadline = entries.FirstOrDefault(e => !e.Identifier.Contains('_')) ?? entries.FirstOrDefault();
        foreach (var entry in entries)
        {
            var place = string.Join(", ", new[] { entry.Address, $"{entry.PostCode} {entry.City}".Trim() }.Where(v => !string.IsNullOrWhiteSpace(v)));
            var whole = !entry.Identifier.Contains('_');
            DirectoryOptions.Add(new FrenchDirectoryOption(entry,
                whole ? "The whole company".Translate() : entry.Name,
                whole ? "{0} · head office, {1}".TranslateFormat(entry.Identifier, place) : $"{entry.Identifier} · {place}"));
        }
        var chosen = DirectoryOptions.FirstOrDefault(o => !string.IsNullOrEmpty(siret) && o.Identifier.EndsWith("_" + siret, StringComparison.Ordinal))
                     ?? DirectoryOptions.FirstOrDefault();
        if (chosen != null)
            chosen.IsSelected = true;
        OnPropertyChanged(nameof(HasManyDirectoryOptions));
    }

    private void LoadFrance(CustomerEInvoiceDetails? details)
    {
        FranceSiret = details?.FranceSiret ?? "";
        DirectoryProblem = null;
        DirectoryOptions.Clear();
        DirectoryHeadline = null;
        if (details?.FranceDirectory is { } saved)
            ShowDirectory([saved], details.FranceSiret);
    }

    private FrenchDirectoryEntry? SelectedDirectoryEntry() => DirectoryOptions.FirstOrDefault(o => o.IsSelected)?.Entry;
}
