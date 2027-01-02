using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.IO.Compression;
using ArgoBooks.Core.Platform;
using ArgoBooks.Core.Utilities;
using ArgoBooks.Localization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>
/// ViewModel for the QuickBooks import modal. It collects the exported reports;
/// App.EventWiring hands each one to the spreadsheet importer.
/// </summary>
public partial class QuickBooksImportModalViewModel : ViewModelBase
{
    [ObservableProperty]
    private bool _isOpen;

    /// <summary>
    /// QuickBooks Online and QuickBooks Desktop export through different menus,
    /// so the steps are written out twice and this picks which set is shown.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDesktopSelected))]
    private bool _isOnlineSelected = true;

    public bool IsDesktopSelected => !IsOnlineSelected;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasFiles))]
    [NotifyPropertyChangedFor(nameof(FileSummary))]
    private int _fileCount;

    public bool HasFiles => FileCount > 0;

    /// <summary>Says why a chosen file was not added, such as a QuickBooks company file only QuickBooks can open.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNotice))]
    private string? _notice;

    public bool HasNotice => !string.IsNullOrEmpty(Notice);

    public string FileSummary => FileCount == 1
        ? "1 file ready".Translate()
        : "{0} files ready".TranslateFormat(FileCount);

    /// <summary>
    /// Everything the person has chosen so far. Several reports make up one
    /// import, so this is a list rather than a single path.
    /// </summary>
    public ObservableCollection<QuickBooksFileRow> Files { get; } = [];

    public QuickBooksImportModalViewModel()
    {
        Files.CollectionChanged += OnFilesChanged;
    }

    private void OnFilesChanged(object? sender, NotifyCollectionChangedEventArgs e)
        => FileCount = Files.Count;

    /// <summary>Where zips were unpacked, so the copies can be removed once they are done with.</summary>
    private readonly List<string> _unpacked = [];

    /// <summary>Zips already unpacked, so adding one twice does not list its reports twice.</summary>
    private readonly HashSet<string> _zips = new(StringComparer.OrdinalIgnoreCase);

    private static readonly string[] ReportExtensions = [".xlsx", ".xls", ".csv"];

    /// <summary>QuickBooks company, backup and accountant's copy files, which people often pick first.</summary>
    public static readonly string[] UnreadableExtensions = [".qbw", ".qbb", ".qbm", ".qbx", ".qba", ".qby"];

    public static bool IsAccepted(string? path) =>
        !string.IsNullOrWhiteSpace(path)
        && (path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) || IsIif(path)
            || ReportExtensions.Any(e => path.EndsWith(e, StringComparison.OrdinalIgnoreCase)));

    /// <summary>An IIF export from QuickBooks Desktop or Reckon Accounts, which is read as it is rather than as a report.</summary>
    public static bool IsIif(string? path) =>
        path?.EndsWith(".iif", StringComparison.OrdinalIgnoreCase) == true;

    /// <summary>Files the window takes so it can explain them, though they are never imported.</summary>
    public static bool IsExplained(string? path) =>
        !string.IsNullOrWhiteSpace(path)
        && UnreadableExtensions.Any(e => path.EndsWith(e, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Lists first, so transactions find their customers and suppliers instead of creating them, and
    /// open invoices last, so they find the sales they belong to. Choosing a folder gives alphabetical order.
    /// </summary>
    public static List<string> ImportOrder(IEnumerable<string> paths) =>
        paths.OrderBy(path =>
        {
            var name = Path.GetFileNameWithoutExtension(path).ToLowerInvariant();
            if (IsIif(path)) return -1;
            if (name.Contains("invoice")) return 2;
            string[] transactions = ["detail", "transaction", "profit", "sales", "expense"];
            string[] lists = ["customer", "vendor", "supplier", "employee", "item", "product", "list"];
            return lists.Any(name.Contains) && !transactions.Any(name.Contains) ? 0 : 1;
        }).ToList();

    /// <summary>Deletes the reports unpacked from zips. Call once the import has finished with them.</summary>
    public void DiscardUnpacked()
    {
        foreach (var folder in _unpacked)
        {
            try
            {
                Directory.Delete(folder, recursive: true);
            }
            catch (Exception)
            {
                // Left for the system's temp cleanup.
            }
        }

        _unpacked.Clear();
        _zips.Clear();
    }

    [RelayCommand]
    private void Open()
    {
        DiscardUnpacked();
        Files.Clear();
        Notice = null;
        IsOnlineSelected = true;
        IsOpen = true;
    }

    [RelayCommand]
    private void Close() => IsOpen = false;

    [RelayCommand]
    private void ShowOnline() => IsOnlineSelected = true;

    [RelayCommand]
    private void ShowDesktop() => IsOnlineSelected = false;

    [RelayCommand]
    private void ChooseFiles() => FilesRequested?.Invoke(this, EventArgs.Empty);

    /// <summary>Adds one batch of chosen or dropped files, and says which of them can't be imported.</summary>
    public void AddFiles(IEnumerable<string> paths)
    {
        var notices = new List<string>();
        foreach (var path in paths)
        {
            if (IsExplained(path))
                notices.Add(Explain(path));
            else
                AddFile(path);
        }

        Notice = notices.Count > 0 ? string.Join(Environment.NewLine, notices) : null;
    }

    private static string Explain(string path) =>
        "{0} is a QuickBooks company file, which only QuickBooks can open. Open it in QuickBooks and export the reports in the steps above.".TranslateFormat(Path.GetFileName(path));

    /// <summary>
    /// Adds a chosen export, ignoring one that is already in the list. Picking the
    /// same folder twice is easy to do when the files were exported one at a time.
    /// </summary>
    private void AddFile(string path)
    {
        if (!IsAccepted(path)) return;

        // QuickBooks Online hands over its lists as one zip, so take the reports out of it.
        if (path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
        {
            AddZip(path);
            return;
        }

        if (Files.Any(f => string.Equals(f.Path, path, StringComparison.OrdinalIgnoreCase)))
        {
            return;
        }

        Files.Add(new QuickBooksFileRow(Path.GetFileName(path), Describe(path), path));
    }

    /// <summary>
    /// QuickBooks puts these in its export zip unless they are switched off. They repeat the same
    /// transactions by account, so importing them beside the detail reports would count everything again.
    /// </summary>
    public static bool IsAccountingSummary(string fileName) =>
        Path.GetFileNameWithoutExtension(fileName).ToLowerInvariant() is "balance_sheet" or "general_ledger" or "journal" or "profit_and_loss" or "trial_balance";

    private void AddZip(string zipPath)
    {
        if (!_zips.Add(Path.GetFullPath(zipPath))) return;

        try
        {
            var folder = Path.Combine(Path.GetTempPath(), "ArgoBooks-quickbooks-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            _unpacked.Add(folder);

            using var zip = ZipFile.OpenRead(zipPath);
            foreach (var entry in zip.Entries)
            {
                // Name only, so an entry cannot write outside the folder.
                var name = Path.GetFileName(entry.FullName);
                if (!ReportExtensions.Any(e => name.EndsWith(e, StringComparison.OrdinalIgnoreCase)) || IsAccountingSummary(name))
                    continue;

                // Two folders in the zip can hold a report of the same name.
                var target = UnusedPath.ForFile(Path.Combine(folder, name));
                entry.ExtractToFile(target);
                AddFile(target);
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            App.ErrorLogger?.LogWarning($"Could not open a QuickBooks zip: {ex.Message}", "Import");
        }
    }

    /// <summary>
    /// The line under a file name. CSV carries a caution, because QuickBooks reports
    /// keep their heading and subtotal rows in a CSV and those can be read as data.
    /// </summary>
    private static string Describe(string path)
    {
        var detail = string.Empty;

        try
        {
            var bytes = new FileInfo(path).Length;
            detail = bytes >= 1024 * 1024
                ? "{0} MB".TranslateFormat(Math.Round(bytes / 1024d / 1024d, 1))
                : "{0} KB".TranslateFormat(Math.Max(1, bytes / 1024));
        }
        catch (Exception)
        {
            // A size is decoration; a file we cannot stat can still be imported.
        }

        if (path.EndsWith(".csv", StringComparison.OrdinalIgnoreCase))
        {
            var caution = "An Excel export of this report reads more reliably".Translate();
            detail = detail.Length > 0 ? $"{detail} · {caution}" : caution;
        }
        else if (IsIif(path))
        {
            var note = "IIF file, shown to you before anything is saved".Translate();
            detail = detail.Length > 0 ? $"{detail} · {note}" : note;
        }

        return detail;
    }

    [RelayCommand]
    private void RemoveFile(QuickBooksFileRow? row)
    {
        if (row is not null)
        {
            Files.Remove(row);
        }
    }

    [RelayCommand]
    private void Continue() => ImportRequested?.Invoke(this, EventArgs.Empty);

    /// <summary>The offer under the drop zone, repeated beside a QuickBooks import that fails.</summary>
    public static string HelpOffer => "Stuck? Email us your QuickBooks exports and we'll move your books over for you, free.".Translate();

    /// <summary>Opens a new email to Argo Books, so someone stuck partway off QuickBooks can send their exports in.</summary>
    public static void EmailForHelp() =>
        UrlHelper.SafeOpenUrl("mailto:contact@argorobots.com?subject=" + Uri.EscapeDataString("QuickBooks import"));

    [RelayCommand]
    private void EmailUs() => EmailForHelp();

    #region Events

    /// <summary>Raised when the person asks to pick files.</summary>
    public event EventHandler? FilesRequested;

    /// <summary>Raised when the person is ready to import.</summary>
    public event EventHandler? ImportRequested;

    #endregion
}

/// <summary>One chosen export file, as the list shows it.</summary>
public sealed class QuickBooksFileRow(string name, string detail, string path)
{
    public string Name { get; } = name;

    public string Detail { get; } = detail;

    public string Path { get; } = path;
}
