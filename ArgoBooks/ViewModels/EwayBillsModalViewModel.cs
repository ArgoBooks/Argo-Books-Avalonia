using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Text;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.India;
using ArgoBooks.Core.Services.InvoiceTemplates;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using Avalonia.Platform.Storage;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>A month the E-way bills window can show.</summary>
public sealed record EwayBillMonthOption(DateTime First, string Name)
{
    public override string ToString() => Name;
}

/// <summary>One invoice in the E-way bills window, with the vehicle and e-way bill number typed back on it.</summary>
public sealed partial class EwayBillRowViewModel : ObservableObject
{
    private readonly EwayBillRule _rule;
    private readonly DateTime _today;

    public EwayBillRowViewModel(EwayBillEntry entry, EwayBillRule rule, DateTime today)
    {
        _rule = rule;
        _today = today;
        Record = entry.Invoice;
        IsExport = entry.IsExport;
        Customer = entry.Customer?.Name ?? string.Empty;
        GoodsValue = MoneyFormat.Number(entry.GoodsValue, "INR");
        To = entry.IsExport ? "Outside India".Translate() : entry.Destination.Name;
        _vehicle = entry.Invoice.India?.VehicleNumber ?? string.Empty;
        _ewayBill = entry.Invoice.India?.EwayBillNumber ?? string.Empty;
        NeedsOne = string.IsNullOrWhiteSpace(_ewayBill);
        _isSelected = CanSelect;
    }

    public Invoice Record { get; }

    public string Invoice => Record.InvoiceNumber;

    public string DateText => DateFormatService.Format(Record.IssueDate);

    public string Customer { get; }

    public string GoodsValue { get; }

    public string To { get; }

    public string Km => Record.India?.DistanceKm is > 0 and var km ? km.ToString(CultureInfo.InvariantCulture) : string.Empty;

    public bool IsExport { get; }

    /// <summary>True for an invoice that had no e-way bill number when the window opened, so its vehicle and number stay boxes to type in.</summary>
    public bool NeedsOne { get; }

    [ObservableProperty]
    private bool _isSelected;

    [ObservableProperty]
    private string _vehicle;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSelect), nameof(Status), nameof(Tone))]
    private string _ewayBill;

    /// <summary>Only an invoice still without an e-way bill goes in the file, and an export's is made on the portal, where the port is picked.</summary>
    public bool CanSelect => !IsExport && string.IsNullOrWhiteSpace(EwayBill);

    public string? SelectTip => IsExport ? "An export's e-way bill runs to the port, so make it on the e-way bill portal.".Translate() : null;

    private EwayBillState State => EwayBills.Status(Record, EwayBill, _rule, _today);

    public string Status => State switch
    {
        { Status: EwayBillStatus.NeedsOne } => "Needs one".Translate(),
        { Status: EwayBillStatus.Expired } => "Expired".Translate(),
        { Status: EwayBillStatus.Valid, ValidUntil: { } until } => "Valid till {0}".TranslateFormat(DateFormatService.Format(until)),
        _ => "Made".Translate()
    };

    public IndiaTone Tone => State.Status switch
    {
        EwayBillStatus.NeedsOne => IndiaTone.Warning,
        EwayBillStatus.Expired => IndiaTone.Neutral,
        _ => IndiaTone.Good
    };

    partial void OnEwayBillChanged(string value)
    {
        if (!CanSelect)
            IsSelected = false;
    }
}

/// <summary>The E-way bills window: a month's invoices whose goods need an e-way bill, the portal's upload file for those ticked, and the numbers typed back.</summary>
public partial class EwayBillsModalViewModel : ViewModelBase, ICompanyWindow
{
    public const string UpgradeSource = "gst-return-file";

    private readonly Func<DateTime> _today;
    private readonly Func<bool> _hasPremium;
    private readonly Func<string, string, Task<string?>> _saveFile;
    private readonly Action<string> _openUpgrade;
    private readonly SalesTaxRulesService? _rules;
    private CompanyData? _data;
    private EwayBillRule? _rule;
    private bool _loading;

    public EwayBillsModalViewModel() : this(null)
    {
    }

    /// <summary>Tests give the day, the plan check, where the file is saved, the upgrade window and the rules; each defaults to the app's own.</summary>
    public EwayBillsModalViewModel(Func<DateTime>? today = null, Func<bool>? hasPremium = null, Func<string, string, Task<string?>>? saveFile = null,
        Action<string>? openUpgrade = null, SalesTaxRulesService? rules = null)
    {
        _today = today ?? (() => DateTime.Today);
        _hasPremium = hasPremium ?? (() => true);
        _saveFile = saveFile ?? SaveWithPickerAsync;
        _openUpgrade = openUpgrade ?? App.OpenUpgradeModal;
        _rules = rules;
    }

    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    private IReadOnlyList<EwayBillMonthOption> _months = [];

    [ObservableProperty]
    private EwayBillMonthOption? _selectedMonth;

    public ObservableCollection<EwayBillRowViewModel> Rows { get; } = [];

    public bool HasRows => Rows.Count > 0;

    /// <summary>A line under the table: what keeps ticked invoices out of the file, or where the file was saved.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMessage))]
    private string? _message;

    [ObservableProperty]
    private bool _messageIsError;

    public bool HasMessage => !string.IsNullOrEmpty(Message);

    private int SelectedCount => Rows.Count(r => r.IsSelected);

    public bool CanDownload => SelectedCount > 0;

    public string DownloadText => SelectedCount switch
    {
        0 => "Download file".Translate(),
        1 => "Download file for {0} invoice".TranslateFormat(1),
        var n => "Download file for {0} invoices".TranslateFormat(n)
    };

    /// <summary>The tick box above the table: ticked when every invoice that can go in the file is ticked, and in between when some are.</summary>
    public bool? AllSelected
    {
        get
        {
            var selectable = Rows.Where(r => r.CanSelect).ToList();
            if (selectable.Count == 0 || selectable.All(r => !r.IsSelected))
                return false;
            return selectable.All(r => r.IsSelected) ? true : null;
        }
        set
        {
            foreach (var row in Rows.Where(r => r.CanSelect))
                row.IsSelected = value == true;
        }
    }

    private SalesTaxRulesService Rules => _rules ?? SalesTaxRulesService.Shared;

    /// <summary>Opens the window on the open company, showing the current month, or the latest month with invoices when this one has none yet.</summary>
    public void Open()
    {
        if (App.CompanyManager?.CompanyData is { } data)
            Open(data);
    }

    /// <summary>Opens the window on <paramref name="data"/>, showing <paramref name="month"/> when given.</summary>
    public void Open(CompanyData data, DateTime? month = null)
    {
        if (Rules.For("IN")?.EwayBill is not { } rule)
            return;
        _data = data;
        _rule = rule;
        Message = null;
        _loading = true;
        try
        {
            var months = EwayBills.Months(data, rule, _today(), Rate).ToList();
            var shown = month is { } wanted ? new DateTime(wanted.Year, wanted.Month, 1)
                : months.Count > 1 && EwayBills.InMonth(data, rule, months[0], Rate).Count == 0 ? months[1]
                : months[0];
            if (!months.Contains(shown))
                months = [.. months.Append(shown).OrderByDescending(m => m)];
            Months = months.Select(m => new EwayBillMonthOption(m, m.ToString("MMMM yyyy", CultureInfo.CurrentCulture))).ToList();
            SelectedMonth = Months.First(m => m.First == shown);
        }
        finally
        {
            _loading = false;
        }
        LoadRows();
        IsOpen = true;
    }

    partial void OnSelectedMonthChanged(EwayBillMonthOption? value)
    {
        if (_loading)
            return;
        Commit();
        Message = null;
        LoadRows();
    }

    private void LoadRows()
    {
        foreach (var row in Rows)
            row.PropertyChanged -= OnRowChanged;
        Rows.Clear();
        if (_data != null && _rule != null && SelectedMonth != null)
        {
            foreach (var entry in EwayBills.InMonth(_data, _rule, SelectedMonth.First, Rate))
            {
                var row = new EwayBillRowViewModel(entry, _rule, _today());
                row.PropertyChanged += OnRowChanged;
                Rows.Add(row);
            }
        }
        OnPropertyChanged(nameof(HasRows));
        OnSelectionChanged();
    }

    private void OnRowChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(EwayBillRowViewModel.IsSelected) or nameof(EwayBillRowViewModel.CanSelect))
            OnSelectionChanged();
    }

    private void OnSelectionChanged()
    {
        OnPropertyChanged(nameof(AllSelected));
        OnPropertyChanged(nameof(CanDownload));
        OnPropertyChanged(nameof(DownloadText));
    }

    [RelayCommand]
    private void Close()
    {
        Commit();
        IsOpen = false;
    }

    /// <summary>Closes the window without putting what was typed on the invoices, and lets go of the company it was opened on.</summary>
    public void CloseForCompanyChange()
    {
        IsOpen = false;
        _data = null;
        Message = null;
        LoadRows();
        Months = [];
    }

    [RelayCommand]
    private async Task DownloadAsync()
    {
        if (_data is not { } data || SelectedMonth == null || !CanDownload)
            return;
        if (!_hasPremium())
        {
            _openUpgrade(UpgradeSource);
            return;
        }

        Commit();
        var selected = Rows.Where(r => r.IsSelected).ToList();
        var problems = Problems(data, selected);
        if (problems.Count > 0)
        {
            MessageIsError = true;
            Message = string.Join(Environment.NewLine, problems);
            return;
        }

        try
        {
            var json = EwayBillFile.Build(data, selected.Select(r => r.Record), Rate);
            var saved = await _saveFile($"e-way-bills-{SelectedMonth.First:yyyy-MM}.json", json);
            if (saved == null)
                return;
            MessageIsError = false;
            Message = "Saved {0}. Upload it on the e-way bill portal.".TranslateFormat(saved);
        }
        catch (Exception ex)
        {
            App.ErrorLogger?.LogError(ex, Core.Models.Telemetry.ErrorCategory.Export, "India.EwayBillFile");
            MessageIsError = true;
            Message = "The file couldn't be saved. Try another folder.".Translate();
        }
    }

    /// <summary>One line for each thing that keeps a ticked invoice out of the file.</summary>
    private static List<string> Problems(CompanyData data, IEnumerable<EwayBillRowViewModel> rows)
    {
        var lines = new List<string>();
        foreach (var row in rows)
        {
            var line = EwayBillFile.ProblemWith(data, row.Record) switch
            {
                EwayBillProblem.NoCompanyPin => "Add your business's PIN code in Edit Company, so the file can say where the goods leave from.".Translate(),
                EwayBillProblem.NoPartyPin => "{0}: add the PIN code of the address the goods go to.".TranslateFormat(row.Invoice),
                EwayBillProblem.NoHsn => "{0}: every line of goods needs an HSN code.".TranslateFormat(row.Invoice),
                EwayBillProblem.NoVehicle => "{0}: type the vehicle number, or put the transporter's GSTIN on the invoice.".TranslateFormat(row.Invoice),
                _ => null
            };
            if (line != null && !lines.Contains(line))
                lines.Add(line);
        }
        return lines;
    }

    /// <summary>Puts the vehicle and e-way bill numbers typed in the window onto their invoices, as one step undo can take back.</summary>
    private void Commit()
    {
        if (_data is not { } data)
            return;
        var changes = Rows
            .Select(r => new TypedBack(r.Record, r.Record.India?.Copy(), Blank(r.Vehicle), Blank(r.EwayBill)))
            .Where(c => c.Vehicle != Blank(c.Before?.VehicleNumber) || c.Number != Blank(c.Before?.EwayBillNumber))
            .ToList();
        if (changes.Count == 0)
            return;

        void Apply()
        {
            foreach (var change in changes)
            {
                var india = change.Invoice.India ??= new InvoiceIndia
                {
                    Kind = IndiaInvoices.DefaultKind(data, change.Invoice.LineItems.Select(l => l.TaxCodeId), Rules)
                };
                india.VehicleNumber = change.Vehicle;
                india.EwayBillNumber = change.Number;
                change.Invoice.UpdatedAt = DateTime.UtcNow;
            }
            App.CompanyManager?.MarkAsChanged();
        }

        var history = changes.Select(c => HistoryFields.EwayBill.Capture(c.Invoice)).ToList();
        Apply();
        HistoryFields.Note(HistoryFields.ForEach(changes.Select((c, i) => (c.Invoice.InvoiceNumber, HistoryFields.EwayBill.Changes(history[i], c.Invoice)))));
        App.UndoRedoManager.RecordAction(new DelegateAction(
            "Record e-way bills".Translate(),
            () =>
            {
                foreach (var change in changes)
                {
                    change.Invoice.India = change.Before?.Copy();
                    change.Invoice.UpdatedAt = DateTime.UtcNow;
                }
                App.CompanyManager?.MarkAsChanged();
            },
            Apply));
    }

    private sealed record TypedBack(Invoice Invoice, InvoiceIndia? Before, string? Vehicle, string? Number);

    private static string? Blank(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    private static decimal? Rate(string from, string to, DateTime date) => InvoiceParticulars.CachedRate(from, to, date);

    private static async Task<string?> SaveWithPickerAsync(string suggestedName, string json)
    {
        if (App.DesktopMainWindow?.StorageProvider is not { } storage)
            return null;
        var file = await storage.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Save the e-way bill file".Translate(),
            SuggestedFileName = suggestedName,
            DefaultExtension = "json",
            FileTypeChoices = [new FilePickerFileType("JSON") { Patterns = ["*.json"] }],
        });
        if (file == null)
            return null;
        await File.WriteAllTextAsync(file.Path.LocalPath, json, new UTF8Encoding(false));
        return file.Name;
    }
}
