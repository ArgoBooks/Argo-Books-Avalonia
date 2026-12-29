using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.RegularExpressions;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Services.India;
using ArgoBooks.Localization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace ArgoBooks.ViewModels;

/// <summary>One kind of document in the Document numbers window: its pattern, the number it gives next, and why it can't be saved.</summary>
public sealed partial class DocumentSeriesRow : ObservableObject
{
    private readonly DocumentNumbersEditor _editor;

    // What the person typed in the next number box, kept as typed until they leave the box so the text doesn't change under them.
    private string? _typedNext;
    private string? _shownError;

    internal DocumentSeriesRow(DocumentNumbersEditor editor, IndiaDocumentKind kind, string pattern, int next)
    {
        _editor = editor;
        Kind = kind;
        _pattern = pattern;
        _next = next;
        SavedPattern = pattern;
        SuggestedNext = next;
    }

    public IndiaDocumentKind Kind { get; }

    public string Document => DocumentNumbersEditor.NameOf(Kind);

    /// <summary>The number pattern, such as INV/{FY}/{0000}.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NextNumber))]
    [NotifyPropertyChangedFor(nameof(NextText))]
    private string _pattern;

    /// <summary>The running number the series gives next.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NextNumber))]
    [NotifyPropertyChangedFor(nameof(NextText))]
    private int _next;

    /// <summary>The next number as it prints, such as INV/26-27/0462.</summary>
    public string NextNumber => DocumentNumbering.Format(Pattern, _editor.Year, Math.Max(Next, 1));

    /// <summary>The next number box: the next number in full, or what the person is typing there, which may be the whole number or only its running number.</summary>
    public string NextText
    {
        get => _typedNext ?? NextNumber;
        set
        {
            if (value == NextText) return;
            _typedNext = value;
            if (DocumentNumbersEditor.RunningNumberIn(value, Pattern, _editor.Year) is { } running)
                Next = running;
            _editor.Refresh();
        }
    }

    /// <summary>True while the next number box holds text that reads as no number in this pattern.</summary>
    public bool NextUnreadable => _typedNext != null && DocumentNumbersEditor.RunningNumberIn(_typedNext, Pattern, _editor.Year) == null;

    /// <summary>Why the row can't be saved, or null when it can.</summary>
    public SeriesProblem? Problem { get; private set; }

    /// <summary>The problem in words, or null when there is none.</summary>
    public string? Error => DocumentNumbersEditor.Describe(Problem)
                            ?? (NextUnreadable ? "Type the next number like {0}, or only its running number.".TranslateFormat(NextNumber) : null);

    public bool HasError => Error != null;

    /// <summary>True when the problem is with the pattern itself.</summary>
    public bool PatternHasError => Problem != null && DocumentNumbersEditor.IsPatternProblem(Problem.Kind);

    /// <summary>True when the problem is with the next number.</summary>
    public bool NextHasError => HasError && !PatternHasError;

    internal string SavedPattern { get; }

    /// <summary>The next number the series would give by itself, which saving leaves alone unless it was typed over.</summary>
    internal int SuggestedNext { get; set; }

    /// <summary>Shows the next number in full once the person leaves its box, when what they typed reads as a number.</summary>
    public void ShowNextInFull()
    {
        if (_typedNext == null || NextUnreadable) return;
        _typedNext = null;
        OnPropertyChanged(nameof(NextText));
    }

    partial void OnPatternChanged(string value)
    {
        _typedNext = null;
        _editor.Refresh();
    }

    partial void OnNextChanged(int value) => _editor.Refresh();

    internal void SetProblem(SeriesProblem? problem)
    {
        Problem = problem;
        if (Error == _shownError) return;
        _shownError = Error;
        OnPropertyChanged(nameof(Problem));
        OnPropertyChanged(nameof(Error));
        OnPropertyChanged(nameof(HasError));
        OnPropertyChanged(nameof(PatternHasError));
        OnPropertyChanged(nameof(NextHasError));
    }
}

/// <summary>
/// What the Document numbers window edits: one row for each kind of GST document, and whether numbers
/// start again each April. Nothing changes in the company until <see cref="Save"/>.
/// </summary>
public sealed partial class DocumentNumbersEditor : ObservableObject
{
    private readonly CompanyData _data;
    private readonly DocumentNumbering _numbering;
    private readonly DateTime _today;
    private readonly bool _savedRestart;
    private bool _loading = true;

    public DocumentNumbersEditor(CompanyData data, DateTime today)
    {
        _data = data;
        _numbering = new DocumentNumbering(data);
        _today = today.Date;
        Year = DocumentNumbering.FinancialYearOf(_today);
        _savedRestart = _restartEachApril = _numbering.RestartEachApril;

        foreach (var kind in DocumentNumbering.SeriesKinds)
            Rows.Add(new DocumentSeriesRow(this, kind, _numbering.PatternOf(kind), _numbering.NextRunningNumber(kind, _today)));

        _loading = false;
        Refresh();
    }

    /// <summary>The year the financial year the window shows numbers for starts in.</summary>
    public int Year { get; }

    public ObservableCollection<DocumentSeriesRow> Rows { get; } = [];

    /// <summary>True when every series starts again at 1 on 1 April.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Intro))]
    private bool _restartEachApril;

    /// <summary>The line at the top of the window, which says whether numbers start again each April.</summary>
    public string Intro => RestartEachApril
        ? "Each kind of document has its own series. Numbers start again at 1 every April.".Translate()
        : "Each kind of document has its own series. Numbers carry on from one year to the next.".Translate();

    public bool CanSave => Rows.All(r => !r.HasError);

    partial void OnRestartEachAprilChanged(bool value)
    {
        // A next number nobody typed follows the choice, since the series counts from a different place with it.
        foreach (var row in Rows)
        {
            var suggested = _numbering.NextRunningNumber(row.Kind, _today, value);
            var typed = row.Next != row.SuggestedNext;
            row.SuggestedNext = suggested;
            if (!typed) row.Next = suggested;
        }
        Refresh();
    }

    /// <summary>Works out every row's problem again, after a pattern, a next number or the April choice changes.</summary>
    internal void Refresh()
    {
        if (_loading) return;
        foreach (var row in Rows)
            row.SetProblem(ProblemOf(row));
        OnPropertyChanged(nameof(CanSave));
    }

    // A next number the series worked out itself with the saved pattern is free, so only a change is checked against the numbers in use.
    private SeriesProblem? ProblemOf(DocumentSeriesRow row) =>
        DocumentNumbering.PatternProblem(row.Pattern, RestartEachApril, Year, row.Next)
        ?? (row.NextUnreadable || (row.Next == row.SuggestedNext && row.Pattern == row.SavedPattern)
            ? null
            : _numbering.NextNumberProblem(row.Kind, _today, row.Next, row.Pattern, RestartEachApril));

    /// <summary>
    /// Writes the patterns, next numbers and April choice to the company, and returns what undoes and
    /// redoes the change. Returns null when a row has a problem or nothing changed.
    /// </summary>
    public DocumentNumbersChange? Save()
    {
        Refresh();
        if (!CanSave) return null;

        var change = new DocumentNumbersChange(
            _data,
            _today,
            RestartEachApril != _savedRestart ? RestartEachApril : null,
            Rows.Where(r => r.Pattern != r.SavedPattern).Select(r => (r.Kind, r.SavedPattern, r.Pattern)).ToList(),
            Rows.Where(r => r.Next != r.SuggestedNext).Select(r => (r.Kind, r.SuggestedNext, r.Next)).ToList());
        if (change.IsEmpty) return null;

        change.Apply();
        _data.MarkAsModified();
        return change;
    }

    /// <summary>The running number in what was typed as a next number: only the number, or the whole number in the pattern's form. Null when it reads as neither.</summary>
    internal static int? RunningNumberIn(string? typed, string pattern, int year)
    {
        var text = (typed ?? "").Trim();
        var parts = RunningPlaceholder().Split(pattern);
        if (parts.Length == 2)
        {
            var before = DocumentNumbering.Format(parts[0], year, 0);
            var after = DocumentNumbering.Format(parts[1], year, 0);
            if (text.Length > before.Length + after.Length
                && text.StartsWith(before, StringComparison.OrdinalIgnoreCase)
                && text.EndsWith(after, StringComparison.OrdinalIgnoreCase))
                text = text[before.Length..^after.Length];
        }
        return text.Length is > 0 and <= 9 && text.All(char.IsAsciiDigit) ? int.Parse(text, CultureInfo.InvariantCulture) : null;
    }

    /// <summary>Whether a problem is with the pattern itself rather than with the next number.</summary>
    internal static bool IsPatternProblem(SeriesProblemKind kind) => kind is SeriesProblemKind.NoRunningNumber
        or SeriesProblemKind.BadCharacters or SeriesProblemKind.TooLong or SeriesProblemKind.NeedsYear;

    /// <summary>The name the window shows for a kind of document.</summary>
    public static string NameOf(IndiaDocumentKind kind) => DocumentNumbering.SeriesOf(kind) switch
    {
        IndiaDocumentKind.BillOfSupply => "Bill of supply".Translate(),
        IndiaDocumentKind.CreditNote => "Credit note".Translate(),
        IndiaDocumentKind.DebitNote => "Debit note".Translate(),
        IndiaDocumentKind.SelfInvoice => "Self-invoice".Translate(),
        IndiaDocumentKind.PaymentVoucher => "Payment voucher".Translate(),
        _ => "Tax invoice".Translate()
    };

    /// <summary>A pattern or next number problem in words, or null for none.</summary>
    public static string? Describe(SeriesProblem? problem) => problem == null ? null : problem.Kind switch
    {
        SeriesProblemKind.NoRunningNumber => "Put {0000} in the pattern where the running number goes.".Translate(),
        SeriesProblemKind.BadCharacters => "Use only letters, digits, / and - in the pattern.".Translate(),
        SeriesProblemKind.TooLong => "{0} would be {1} characters. GST allows 16.".TranslateFormat(problem.Number, problem.Length),
        SeriesProblemKind.NeedsYear => "Add {FY} or {YYYY} so numbers don't repeat after they start again in April.".Translate(),
        SeriesProblemKind.NumberTooSmall => "The next number has to be 1 or more.".Translate(),
        SeriesProblemKind.AlreadyUsed => "{0} is already used.".TranslateFormat(problem.Number),
        _ => "{0} is the last number used, so the next one has to come after it.".TranslateFormat(problem.Number)
    };

    [GeneratedRegex(@"\{0+\}")]
    private static partial Regex RunningPlaceholder();
}

/// <summary>What one save of the Document numbers window changed, which undo puts back and redo makes again.</summary>
public sealed class DocumentNumbersChange
{
    private readonly CompanyData _data;
    private readonly DateTime _today;
    private readonly bool? _restartEachApril;
    private readonly IReadOnlyList<(IndiaDocumentKind Kind, string Before, string After)> _patterns;
    private readonly IReadOnlyList<(IndiaDocumentKind Kind, int Before, int After)> _nextNumbers;

    internal DocumentNumbersChange(CompanyData data, DateTime today, bool? restartEachApril,
        IReadOnlyList<(IndiaDocumentKind, string, string)> patterns, IReadOnlyList<(IndiaDocumentKind, int, int)> nextNumbers)
    {
        _data = data;
        _today = today;
        _restartEachApril = restartEachApril;
        _patterns = patterns;
        _nextNumbers = nextNumbers;
    }

    internal bool IsEmpty => _restartEachApril == null && _patterns.Count == 0 && _nextNumbers.Count == 0;

    internal void Apply() => Apply(onlyIfUnmoved: false);

    public void Redo() => Apply(onlyIfUnmoved: true);

    public void Undo()
    {
        var numbering = new DocumentNumbering(_data);
        // A series that has numbered a document since keeps its place, so a number already given out is never given out again.
        foreach (var (kind, before, after) in _nextNumbers)
            if (numbering.NextRunningNumber(kind, _today) == after)
                numbering.SetNextNumber(kind, _today, before);
        foreach (var (kind, before, _) in _patterns)
            numbering.SetPattern(kind, before);
        if (_restartEachApril is { } restart)
            numbering.SetRestartEachApril(!restart);
    }

    private void Apply(bool onlyIfUnmoved)
    {
        var numbering = new DocumentNumbering(_data);
        if (_restartEachApril is { } restart)
            numbering.SetRestartEachApril(restart);
        foreach (var (kind, _, after) in _patterns)
            numbering.SetPattern(kind, after);
        foreach (var (kind, before, after) in _nextNumbers)
            if (!onlyIfUnmoved || numbering.NextRunningNumber(kind, _today) == before)
                numbering.SetNextNumber(kind, _today, after);
    }
}
