using System.Text.Json;
using ArgoBooks.Mobile.UI.Formatting;
using ArgoBooks.Shared.Mobile.V2;
using ArgoBooks.Shared.Sync.V2;
using ArgoBooks.Mobile.UI.Localization;

namespace ArgoBooks.Mobile.UI.Platform;

/// <summary>What the home-screen widgets show, already worded, so they never open the encrypted books themselves.</summary>
public sealed record WidgetSummary(
    bool Paired,
    string? Company,
    string? Owed,
    string? OwedNote,
    string? MoneyIn,
    string? MoneyInNote,
    DateTime? UpdatedAtUtc)
{
    public static WidgetSummary NotPaired { get; } = new(false, null, null, null, null, null, null);

    /// <summary>The summary file under a folder only this app (and on iPhone its widgets) can read.</summary>
    public static string FilePath(string folder) => Path.Combine(folder, "widgets", "summary.json");

    public static WidgetSummary Read(string folder)
    {
        try
        {
            var path = FilePath(folder);
            return File.Exists(path) ? JsonSerializer.Deserialize<WidgetSummary>(File.ReadAllText(path)) ?? NotPaired : NotPaired;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return NotPaired;
        }
    }

    /// <summary>Words the shown company's figures, with every amount replaced by dots when amounts are hidden.</summary>
    public static WidgetSummary From(IBooks? books, bool hideAmounts)
    {
        if (books is null)
            return NotPaired;
        var snapshot = books.Snapshot;
        var updated = books.Status.BooksUpdatedAt ?? books.Status.SnapshotGeneratedAt;
        if (snapshot is null)
            return new WidgetSummary(true, books.CompanyName, null, null, null, null, null);

        var currency = snapshot.Company.Currency;
        string Amount(decimal value, bool pending, string sign = "") =>
            hideAmounts ? Money.HiddenText : pending ? "Pending".Translate() : sign + currency.Format(value);

        var receivables = snapshot.Figures.Receivables;
        var owedNote = receivables.OutstandingCount switch
        {
            0 => "Nothing outstanding".Translate(),
            1 => "1 invoice".Translate(),
            var n => "{0} invoices".TranslateFormat(n),
        };
        if (receivables.OverdueCount > 0)
            owedNote = "{0}, {1} overdue".TranslateFormat(owedNote, receivables.OverdueCount);

        var month = snapshot.Figures.Periods.FirstOrDefault(p => p.Key == SnapPeriodKeys.ThisMonth);
        var moneyIn = month is null ? null : Amount(month.Revenue, month.RevenuePending, month.Revenue > 0 ? "+" : "");
        var monthName = month is null ? null : month.From.ToString("MMMM", System.Globalization.CultureInfo.InvariantCulture);

        return new WidgetSummary(true, snapshot.Company.Name.Length > 0 ? snapshot.Company.Name : books.CompanyName,
            Amount(receivables.Outstanding, receivables.Pending), owedNote, moneyIn, monthName, updated);
    }
}

/// <summary>Rewrites the summary file whenever the books, the company shown or the hide-amounts setting change, then tells the widgets.</summary>
public sealed class WidgetSummaryWriter
{
    private readonly IBooksHub _hub;
    private readonly string _filePath;
    private readonly Action? _written;
    private readonly Action<string>? _warn;
    private readonly Timer _timer;
    private readonly object _gate = new();
    private readonly object _writing = new();
    private IBooks? _followed;
    private string? _lastJson;

    public WidgetSummaryWriter(IBooksHub hub, string filePath, Action? written = null, Action<string>? warn = null)
    {
        _hub = hub;
        _filePath = filePath;
        _written = written;
        _warn = warn;
        // Changes come in bursts during a refresh, so the file is written once things settle for a second.
        _timer = new Timer(_ => Write(), null, Timeout.Infinite, Timeout.Infinite);
    }

    public void Start()
    {
        _hub.Changed += (_, _) => Follow();
        DisplaySettings.Current.Changed += (_, _) => Schedule();
        Follow();
    }

    /// <summary>Writes the file now when it is out of date, such as just before the app leaves the screen.</summary>
    public void WriteNow() => Write();

    private void Follow()
    {
        lock (_gate)
        {
            if (!ReferenceEquals(_followed, _hub.Current))
            {
                if (_followed is not null)
                    _followed.Changed -= OnBooksChanged;
                _followed = _hub.Current;
                if (_followed is not null)
                    _followed.Changed += OnBooksChanged;
            }
        }
        Schedule();
    }

    private void OnBooksChanged(object? sender, EventArgs e) => Schedule();

    private void Schedule() => _timer.Change(1000, Timeout.Infinite);

    private void Write()
    {
        lock (_writing)
            WriteLocked();
    }

    private void WriteLocked()
    {
        try
        {
            // Before the engine has read its list of companies, an empty hub says nothing about pairing, so the old file stays.
            if (!_hub.IsInitialized)
                return;
            var summary = WidgetSummary.From(_hub.Current, DisplaySettings.Current.HideAmounts);
            var json = JsonSerializer.Serialize(summary);
            lock (_gate)
            {
                if (json == _lastJson)
                    return;
                _lastJson = json;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(_filePath)!);
            var temp = _filePath + ".tmp";
            File.WriteAllText(temp, json);
            File.Move(temp, _filePath, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _warn?.Invoke($"The widget summary could not be written: {ex.Message}");
            return;
        }

        try
        {
            _written?.Invoke();
        }
        catch (Exception ex)
        {
            _warn?.Invoke($"The widgets could not be refreshed: {ex.Message}");
        }
    }
}
