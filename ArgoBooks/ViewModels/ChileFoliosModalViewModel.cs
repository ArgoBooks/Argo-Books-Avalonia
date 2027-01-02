using System.Collections.ObjectModel;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Chilean;
using ArgoBooks.Core.EInvoicing.Settings;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using Avalonia.Platform.Storage;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>One CAF in the folios window: its range, how far Argo has got through it, and when it stops being usable.</summary>
public sealed record ChileCafRow(
    string Type,
    string FileName,
    string Range,
    string Authorised,
    string Next,
    string Used,
    string Left,
    string Expires,
    string State,
    bool IsGood,
    bool IsWarning,
    bool IsSpent)
{
    public double Opacity => IsSpent ? 0.6 : 1;
}

/// <summary>The folios window for Chile: every CAF loaded, what is left of each, and loading a new one from the SII.</summary>
public partial class ChileFoliosModalViewModel : ViewModelBase
{
    private readonly Func<CompanyData?> _data;
    private readonly Func<Task> _save;
    private readonly Func<bool> _fileHasPassword;

    public ChileFoliosModalViewModel() : this(() => App.CompanyManager?.CompanyData, SaveCompanyAsync, () => App.CompanyManager?.IsEncrypted == true)
    {
    }

    public ChileFoliosModalViewModel(Func<CompanyData?> data, Func<Task> save, Func<bool> fileHasPassword)
    {
        _data = data;
        _save = save;
        _fileHasPassword = fileHasPassword;
    }

    /// <summary>The day expiry and the low-folio warnings count from; the screens tool fixes it.</summary>
    internal static Func<DateTime> Today { get; set; } = () => DateTime.Today;

    /// <summary>Picks a CAF file; the screens tool replaces it.</summary>
    internal static Func<Task<(string Name, byte[] Content)?>> PickCaf { get; set; } = PickCafWithPickerAsync;

    /// <summary>Raised after a CAF is loaded, so the settings tab can show the new folios.</summary>
    public event Action? Changed;

    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    private string _message = string.Empty;

    [ObservableProperty]
    private bool _messageIsProblem;

    public ObservableCollection<ChileCafRow> Rows { get; } = [];

    public bool HasRows => Rows.Count > 0;

    public string Subtitle => "{0} CAF files loaded".TranslateFormat(Rows.Count);

    public string LowFoliosText => Settings is { } chile
        ? "Argo warns you when a type has {0} folios or fewer left, or its folios expire within 30 days.".TranslateFormat(chile.LowFolios)
        : string.Empty;

    private ChileEInvoiceSettings? Settings => _data()?.Settings.EInvoicing?.For(EInvoiceCountry.Chile) as ChileEInvoiceSettings;

    public void Open()
    {
        Message = string.Empty;
        Load();
        IsOpen = true;
    }

    private void Load()
    {
        Rows.Clear();
        if (Settings is { } chile)
        {
            var today = Today();
            var order = DteTypes.Issued.ToList();
            foreach (var caf in chile.Cafs.OrderBy(c => order.IndexOf(c.Type)).ThenByDescending(c => c.From))
                Rows.Add(RowFor(caf, chile, today));
        }
        OnPropertyChanged(nameof(HasRows));
        OnPropertyChanged(nameof(Subtitle));
        OnPropertyChanged(nameof(LowFoliosText));
    }

    private static ChileCafRow RowFor(ChileCaf caf, ChileEInvoiceSettings chile, DateTime today)
    {
        var expired = caf.IsExpired(today);
        var spent = caf.Left == 0;
        var soon = caf.ExpiresOn is { } expires && !expired && (expires - today).TotalDays <= 30;
        var low = !spent && caf.Left <= chile.LowFolios;
        var state = spent ? "All used".Translate()
            : expired ? "Expired".Translate()
            : soon ? "Expires soon".Translate()
            : low ? "Running low".Translate()
            : "In use".Translate();
        return new ChileCafRow(
            "{0} ({1})".TranslateFormat(DteTypes.Name(caf.Type), caf.Type),
            caf.FileName,
            "{0} to {1}".TranslateFormat(caf.From, caf.To),
            DateFormatService.Format(caf.AuthorisedOn),
            spent || expired ? "None".Translate() : caf.NextFolio.ToString(System.Globalization.CultureInfo.InvariantCulture),
            caf.Used.ToString("N0", System.Globalization.CultureInfo.CurrentCulture),
            caf.Left.ToString("N0", System.Globalization.CultureInfo.CurrentCulture),
            caf.ExpiresOn is { } on ? DateFormatService.Format(on) : "Never".Translate(),
            state,
            !spent && !expired && !soon && !low,
            (soon || low) && !spent && !expired,
            spent || expired);
    }

    [RelayCommand]
    private async Task LoadCaf()
    {
        if (Settings is not { } chile || await PickCaf() is not { } file)
            return;
        var data = _data()!;
        var companyRut = EInvoiceSettingsDraft.HomeRegistration(data)?.Number;
        var problem = ChileCafProblem.None;
        // A CAF carries the private key that signs each timbre, so it is kept only where the file's password encrypts it.
        if (!EInvoiceCredentialStore.Set(data, _fileHasPassword(), credentials => problem = ChileCafFile.Add(chile, credentials, companyRut, file.Name, file.Content)))
        {
            MessageIsProblem = true;
            Message = "Set a password for this company file first. A CAF holds the key that signs each timbre, so Argo keeps it only in a file encrypted with a password.".Translate();
            return;
        }
        MessageIsProblem = problem != ChileCafProblem.None;
        Message = problem switch
        {
            ChileCafProblem.NotACaf => "That file isn't a CAF. Download the folios' XML from sii.cl and choose it here.".Translate(),
            ChileCafProblem.OtherRut => "That CAF belongs to another RUT.".Translate(),
            ChileCafProblem.NotIssued => "That CAF is for a document type Argo doesn't issue.".Translate(),
            ChileCafProblem.AlreadyLoaded => "Those folios are already loaded.".Translate(),
            _ => "Loaded {0}.".TranslateFormat(file.Name)
        };
        if (problem != ChileCafProblem.None)
            return;
        await _save();
        Load();
        Changed?.Invoke();
    }

    [RelayCommand]
    private void Close() => IsOpen = false;

    private static async Task<(string Name, byte[] Content)?> PickCafWithPickerAsync()
    {
        if (App.DesktopMainWindow?.StorageProvider is not { } storage)
            return null;
        var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Choose the CAF file from the SII".Translate(),
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType("CAF file (.xml)".Translate()) { Patterns = ["*.xml"] }]
        });
        if (files.Count == 0 || files[0].TryGetLocalPath() is not { Length: > 0 } path)
            return null;
        return (Path.GetFileName(path), await File.ReadAllBytesAsync(path));
    }

    private static async Task SaveCompanyAsync()
    {
        if (App.CompanyManager is not { } manager)
            return;
        manager.MarkChangedWithoutUndo();
        await manager.SaveCompanyAsync();
    }
}
