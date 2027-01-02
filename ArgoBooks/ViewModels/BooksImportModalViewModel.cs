using System.Collections.ObjectModel;
using ArgoBooks.Core.Platform;
using ArgoBooks.Core.Services.BooksImport;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>The window that explains which files to export from Xero or MYOB AccountRight and takes them in.</summary>
public partial class BooksImportModalViewModel : ViewModelBase
{
    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsXero), nameof(IsMyob), nameof(Title), nameof(Subtitle), nameof(DropTitle), nameof(HelpText))]
    private BooksSource _source;

    public bool IsXero => Source == BooksSource.Xero;

    public bool IsMyob => Source == BooksSource.Myob;

    public string Title => "Import from {0}".TranslateFormat(BooksImportRows.SourceName(Source));

    public string Subtitle => "Export these files from {0}, then bring them over together".TranslateFormat(BooksImportRows.ShortName(Source));

    public string DropTitle => "Drop your {0} exports here".TranslateFormat(BooksImportRows.ShortName(Source));

    public string HelpText => "Stuck? Email us your {0} exports and we'll move your books over for you, free.".TranslateFormat(BooksImportRows.ShortName(Source));

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasFiles), nameof(FileSummary))]
    private int _fileCount;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanContinue))]
    private int _readableCount;

    public bool HasFiles => FileCount > 0;

    public bool CanContinue => ReadableCount > 0;

    public string FileSummary => FileCount == 1
        ? "1 file ready".Translate()
        : "{0} files ready".TranslateFormat(FileCount);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNotice))]
    private string? _notice;

    public bool HasNotice => !string.IsNullOrEmpty(Notice);

    public ObservableCollection<BooksFileRow> Files { get; } = [];

    /// <summary>MYOB company and backup files, which people often pick before they find File, Export Data.</summary>
    public static readonly string[] MyobCompanyExtensions = [".myox", ".myo", ".box"];

    public static string[] Extensions(BooksSource source) =>
        source == BooksSource.Xero ? [".csv", ".xlsx", ".xls"] : [".txt", ".csv", ".tsv"];

    public bool IsAccepted(string? path) =>
        !string.IsNullOrWhiteSpace(path) && Extensions(Source).Any(e => path.EndsWith(e, StringComparison.OrdinalIgnoreCase));

    public bool IsExplained(string? path) =>
        IsMyob && !string.IsNullOrWhiteSpace(path) && MyobCompanyExtensions.Any(e => path.EndsWith(e, StringComparison.OrdinalIgnoreCase));

    [RelayCommand]
    private void OpenXero() => Open(BooksSource.Xero);

    [RelayCommand]
    private void OpenMyob() => Open(BooksSource.Myob);

    public void Open(BooksSource source)
    {
        Files.Clear();
        Count();
        Notice = null;
        Source = source;
        IsOpen = true;
    }

    [RelayCommand]
    private void Close() => IsOpen = false;

    [RelayCommand]
    private void ChooseFiles() => FilesRequested?.Invoke(this, EventArgs.Empty);

    /// <summary>Adds chosen or dropped files, reading each one to say what it holds.</summary>
    public async Task AddFilesAsync(IEnumerable<string> paths)
    {
        var source = Source;
        var notices = new List<string>();
        var fresh = new List<string>();
        foreach (var path in paths)
        {
            if (IsExplained(path))
                notices.Add("{0} is a MYOB company file, which only MYOB can open. Open it in AccountRight and export the files in the steps above.".TranslateFormat(Path.GetFileName(path)));
            else if (IsAccepted(path) && !fresh.Contains(path, StringComparer.OrdinalIgnoreCase)
                     && !Files.Any(f => string.Equals(f.Path, path, StringComparison.OrdinalIgnoreCase)))
                fresh.Add(path);
        }

        var kinds = await Task.Run(() => fresh.Select(path => Recognize(source, path)).ToList());
        if (Source != source || !IsOpen)
            return;

        for (var i = 0; i < fresh.Count; i++)
            Files.Add(new BooksFileRow(Path.GetFileName(fresh[i]), BooksImportRows.KindText(kinds[i], source), fresh[i], kinds[i] != BooksFileKind.Unknown));
        Count();
        Notice = notices.Count > 0 ? string.Join(Environment.NewLine, notices) : null;
    }

    private static BooksFileKind Recognize(BooksSource source, string path) =>
        source == BooksSource.Xero ? XeroExportReader.Recognize(path) : MyobExportReader.Recognize(path);

    [RelayCommand]
    private void RemoveFile(BooksFileRow? row)
    {
        if (row is not null && Files.Remove(row))
            Count();
    }

    private void Count()
    {
        FileCount = Files.Count;
        ReadableCount = Files.Count(f => f.IsReadable);
    }

    [RelayCommand]
    private void Continue() => ImportRequested?.Invoke(this, EventArgs.Empty);

    [RelayCommand]
    private void EmailUs() =>
        UrlHelper.SafeOpenUrl("mailto:contact@argorobots.com?subject=" + Uri.EscapeDataString(BooksImportRows.SourceName(Source) + " import"));

    /// <summary>Raised when the person asks to pick files.</summary>
    public event EventHandler? FilesRequested;

    /// <summary>Raised when the person is ready to see what the files bring in.</summary>
    public event EventHandler? ImportRequested;
}

/// <summary>One chosen export file, as the list shows it.</summary>
public sealed class BooksFileRow(string name, string detail, string path, bool isReadable)
{
    public string Name { get; } = name;

    public string Detail { get; } = detail;

    public string Path { get; } = path;

    /// <summary>False for a file that is not one of the program's exports, which the import leaves out.</summary>
    public bool IsReadable { get; } = isReadable;
}
