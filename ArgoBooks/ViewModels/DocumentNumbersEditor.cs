using System.Collections.ObjectModel;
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
    private string _pattern;

    /// <summary>The running number the series gives next.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NextNumber))]
    private int _next;

    /// <summary>The next number as it prints, such as INV/26-27/0462.</summary>
    public string NextNumber => DocumentNumbering.Format(Pattern, _editor.Year, Math.Max(Next, 1));

    /// <summary>Why the row can't be saved, or null when it can.</summary>
    public SeriesProblem? Problem { get; private set; }

    /// <summary>The problem in words, or null when there is none.</summary>
    public string? Error => DocumentNumbersEditor.Describe(Problem);

    public bool HasError => Problem != null;

    internal string SavedPattern { get; }

    /// <summary>The next number the series would give by itself, which saving leaves alone unless it was typed over.</summary>
    internal int SuggestedNext { get; set; }

    partial void OnPatternChanged(string value) => _editor.Refresh();

    partial void OnNextChanged(int value) => _editor.Refresh();

    internal void SetProblem(SeriesProblem? problem)
    {
        if (problem == Problem) return;
        Problem = problem;
        OnPropertyChanged(nameof(Problem));
        OnPropertyChanged(nameof(Error));
        OnPropertyChanged(nameof(HasError));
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
    private bool _restartEachApril;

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
        ?? (row.Next == row.SuggestedNext && row.Pattern == row.SavedPattern
            ? null
            : _numbering.NextNumberProblem(row.Kind, _today, row.Next, row.Pattern, RestartEachApril));

    /// <summary>Writes the patterns, next numbers and April choice to the company. Returns false when a row has a problem or nothing changed.</summary>
    public bool Save()
    {
        Refresh();
        if (!CanSave) return false;

        var changed = false;
        if (RestartEachApril != _savedRestart)
        {
            _numbering.SetRestartEachApril(RestartEachApril);
            changed = true;
        }

        foreach (var row in Rows)
        {
            if (row.Pattern != row.SavedPattern)
            {
                _numbering.SetPattern(row.Kind, row.Pattern);
                changed = true;
            }
            if (row.Next != row.SuggestedNext)
            {
                _numbering.SetNextNumber(row.Kind, _today, row.Next);
                changed = true;
            }
        }

        if (changed) _data.MarkAsModified();
        return changed;
    }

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
}
