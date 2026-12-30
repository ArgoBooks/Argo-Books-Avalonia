using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.India;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.DueDates;
using ArgoBooks.Core.Services.India;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using Avalonia.Platform.Storage;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>A numbered step of a "how to" list.</summary>
public sealed record Gstr2bStepItem(string Number, string Text);

/// <summary>The Import GSTR-2B window (S18): how to download it from the GST portal, the file chosen, what it holds, and the import.</summary>
public partial class ImportGstr2bModalViewModel : ViewModelBase
{
    private readonly Func<CompanyData?> _data;
    private readonly Func<DateTime> _today;
    private readonly Func<Task<string?>> _chooseFile;
    private readonly Func<bool> _allowed;
    private readonly Action _blocked;
    private Gstr2bStatement? _read;
    private TaxRegistration? _registration;

    public ImportGstr2bModalViewModel() : this(() => App.CompanyManager?.CompanyData, () => DateTime.Today, ChooseFileAsync,
        () => App.HasPremiumFeatures, () => App.OpenUpgradeModal("gst-return-file"))
    {
    }

    /// <param name="chooseFile">Asks for the downloaded file and gives its path, or null when nothing was chosen.</param>
    /// <param name="allowed">Whether the plan includes importing GSTR-2B.</param>
    /// <param name="blocked">What opening does when the plan doesn't include it.</param>
    public ImportGstr2bModalViewModel(Func<CompanyData?> data, Func<DateTime> today, Func<Task<string?>> chooseFile, Func<bool> allowed, Action blocked)
    {
        _data = data;
        _today = today;
        _chooseFile = chooseFile;
        _allowed = allowed;
        _blocked = blocked;
    }

    /// <summary>Called with the statement once it is imported, so the matching tab can show it.</summary>
    public Action<Gstr2bStatement>? AfterImport { get; set; }

    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    private IReadOnlyList<Gstr2bStepItem> _steps = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasFile))]
    private string _fileName = "";

    public bool HasFile => FileName.Length > 0;

    [ObservableProperty]
    private string _previewTitle = "";

    [ObservableProperty]
    private string _previewDetail = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPreview))]
    [NotifyCanExecuteChangedFor(nameof(ImportCommand))]
    private bool _isReadable;

    public bool HasPreview => IsReadable;

    /// <summary>Shown when the period was imported before: what importing it again keeps.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAgainNote))]
    private string _againNote = "";

    public bool HasAgainNote => AgainNote.Length > 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    private string _error = "";

    public bool HasError => Error.Length > 0;

    /// <summary>Opens the window with the steps for <paramref name="month"/>, or the latest month whose GSTR-2B is out; without Premium it opens the upgrade window instead.</summary>
    public void Open(DateTime? month = null)
    {
        if (!_allowed())
        {
            _blocked();
            return;
        }

        _read = null;
        _registration = null;
        FileName = "";
        PreviewTitle = "";
        PreviewDetail = "";
        AgainNote = "";
        Error = "";
        IsReadable = false;
        Steps = StepsFor(month ?? LatestMonth(_today()));
        IsOpen = true;
    }

    /// <summary>The last month whose GSTR-2B the portal has made: it comes on the 14th of the month after.</summary>
    public static DateTime LatestMonth(DateTime today)
    {
        var made = today.Date.AddDays(-13);
        return new DateTime(made.Year, made.Month, 1).AddMonths(-1);
    }

    private static IReadOnlyList<Gstr2bStepItem> StepsFor(DateTime month) =>
    [
        new("1", "On gst.gov.in, open Returns Dashboard, choose {0} and {1}, and open GSTR-2B.".TranslateFormat(
            IndiaFinancialYear.NameOf(month), month.ToString("MMMM", CultureInfo.CurrentCulture))),
        new("2", "Click Download, then Generate JSON file to download.".Translate()),
        new("3", "Choose the downloaded file here. A .zip is fine.".Translate()),
    ];

    [RelayCommand]
    private async Task ChooseFile()
    {
        if (await _chooseFile() is not { Length: > 0 } path)
            return;

        Gstr2bReadResult result;
        try
        {
            result = Gstr2bReader.Read(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            result = new Gstr2bReadResult(null, Gstr2bReadError.NotGstr2b);
        }

        Load(result, Path.GetFileName(path));
    }

    /// <summary>Shows what a chosen file holds, or why it can't be imported.</summary>
    public void Load(Gstr2bReadResult result, string fileName)
    {
        FileName = fileName;
        _read = null;
        _registration = null;
        PreviewTitle = "";
        PreviewDetail = "";
        AgainNote = "";
        IsReadable = false;
        Error = result.Error switch
        {
            Gstr2bReadError.IsGstr2a => "This looks like GSTR-2A. Download GSTR-2B instead; it's the one GSTR-3B uses.".Translate(),
            _ when result.Statement == null => "This isn't a GSTR-2B download.".Translate(),
            _ => ""
        };
        if (result.Statement is not { } statement || _data() is not { } data)
            return;

        var registration = Gstr2bMatching.RegistrationFor(data, statement);
        if (registration == null)
        {
            var own = GstReturnList.RegistrationsOf(data).OrderByDescending(r => r.IsHome).FirstOrDefault()?.Number ?? "";
            Error = "This file is for GSTIN {0}, not this company's {1}.".TranslateFormat(statement.Gstin, own);
            return;
        }

        Gstr2bReader.TryPeriod(statement.ReturnPeriod, out var month);
        var period = Gstr2bMatching.PeriodFor(registration, month);
        var periodName = PurchaseMatchingViewModel.PeriodName(period.Start, period.End);
        var currency = data.Settings.Localization.Currency;
        PreviewTitle = statement.GeneratedOn is { } made
            ? "GSTR-2B for {0}, made on {1}".TranslateFormat(periodName, DateFormatService.Format(made))
            : "GSTR-2B for {0}".TranslateFormat(periodName);
        var suppliers = statement.Documents.Select(d => d.SupplierGstin.Length > 0 ? d.SupplierGstin : d.SupplierName).Distinct(StringComparer.OrdinalIgnoreCase).Count();
        PreviewDetail = "{0} documents from {1} suppliers · {2} GST".TranslateFormat(
            statement.Documents.Count, suppliers, CurrencyInfo.FormatAmount(statement.Documents.Sum(d => d.Sign * d.Tax), currency));
        if (Gstr2bMatching.Find(data, registration, period.Start, period.End) is { } before)
        {
            AgainNote = "You imported {0}'s GSTR-2B on {1}. Importing again keeps your choices for documents that haven't changed."
                .TranslateFormat(PurchaseMatchingViewModel.ShortPeriodName(period.Start, period.End), DateFormatService.Format(before.ImportedOn));
        }

        _read = statement;
        _registration = registration;
        IsReadable = true;
    }

    [RelayCommand(CanExecute = nameof(IsReadable))]
    private void Import()
    {
        if (_read is not { } read || _registration is not { } registration || _data() is not { } data)
            return;

        var before = data.Gstr2bStatements;
        var after = Gstr2bMatching.WithImported(data, registration, read, _today());
        var imported = after[^1];
        var history = HistoryFields.Gstr2bImport.Capture(Gstr2bMatching.Find(data, registration, imported.PeriodStart, imported.PeriodEnd));

        void Set(List<Gstr2bStatement>? statements)
        {
            data.Gstr2bStatements = statements;
            data.MarkAsModified();
            GstReturnsPageViewModel.RaiseFilingsChanged();
        }

        Set(after);
        HistoryFields.Note(HistoryFields.ForEach([("GSTR-2B " + PurchaseMatchingViewModel.PeriodName(imported.PeriodStart, imported.PeriodEnd),
            HistoryFields.Gstr2bImport.Changes(history, imported))]));
        App.UndoRedoManager.RecordAction(new DelegateAction("Import GSTR-2B".Translate(), () => Set(before), () => Set(after)));
        App.CompanyManager?.MarkAsChanged();
        IsOpen = false;
        AfterImport?.Invoke(imported);
    }

    [RelayCommand]
    private void Close() => IsOpen = false;

    private static async Task<string?> ChooseFileAsync()
    {
        if (App.DesktopMainWindow?.StorageProvider is not { } storage)
            return null;

        var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Choose the GSTR-2B download".Translate(),
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType("GSTR-2B (.json, .zip)".Translate()) { Patterns = ["*.json", "*.zip"] }]
        });
        return files.Count > 0 ? files[0].Path.LocalPath : null;
    }
}
