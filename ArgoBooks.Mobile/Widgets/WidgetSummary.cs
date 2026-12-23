using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using Android.Content;
using ArgoBooks.Mobile.UI;
using ArgoBooks.Mobile.UI.Formatting;
using ArgoBooks.Shared.Mobile.V2;
using ArgoBooks.Shared.Sync.V2;

namespace ArgoBooks.Mobile.Widgets;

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

    /// <summary>The summary file in the app's private storage; widgets read it and the app rewrites it.</summary>
    public static string FilePath(string dataPath) => Path.Combine(dataPath, "widgets", "summary.json");

    public static WidgetSummary Read(string dataPath)
    {
        try
        {
            var path = FilePath(dataPath);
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
            hideAmounts ? Money.HiddenText : pending ? "Pending" : sign + currency.Format(value);

        var receivables = snapshot.Figures.Receivables;
        var owedNote = receivables.OutstandingCount switch
        {
            0 => "Nothing outstanding",
            1 => "1 invoice",
            var n => $"{n} invoices",
        };
        if (receivables.OverdueCount > 0)
            owedNote += $", {receivables.OverdueCount} overdue";

        var month = snapshot.Figures.Periods.FirstOrDefault(p => p.Key == SnapPeriodKeys.ThisMonth);
        var moneyIn = month is null ? null : Amount(month.Revenue, month.RevenuePending, month.Revenue > 0 ? "+" : "");
        var monthName = month is null ? null : month.From.ToString("MMMM", System.Globalization.CultureInfo.InvariantCulture);

        return new WidgetSummary(true, snapshot.Company.Name.Length > 0 ? snapshot.Company.Name : books.CompanyName,
            Amount(receivables.Outstanding, receivables.Pending), owedNote, moneyIn, monthName, updated);
    }
}

/// <summary>Rewrites the summary file whenever the books, the company shown or the hide-amounts setting change, then refreshes the widgets.</summary>
public sealed class WidgetSummaryWriter
{
    private readonly Context _context;
    private readonly IBooksHub _hub;
    private readonly string _dataPath;
    private readonly Timer _timer;
    private readonly object _gate = new();
    private IBooks? _followed;
    private string? _lastJson;

    public WidgetSummaryWriter(Context context, IBooksHub hub, string dataPath)
    {
        _context = context;
        _hub = hub;
        _dataPath = dataPath;
        // Changes come in bursts during a refresh, so the file is written once things settle for a second.
        _timer = new Timer(_ => Write(), null, Timeout.Infinite, Timeout.Infinite);
    }

    public void Start()
    {
        _hub.Changed += (_, _) => Follow();
        DisplaySettings.Current.Changed += (_, _) => Schedule();
        Follow();
    }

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

            var path = WidgetSummary.FilePath(_dataPath);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var temp = path + ".tmp";
            File.WriteAllText(temp, json);
            File.Move(temp, path, overwrite: true);
            GlanceWidget.UpdateAll(_context);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Java.Lang.Exception)
        {
            Android.Util.Log.Warn("ArgoBooks", $"The widget summary could not be written: {ex.Message}");
        }
    }
}
