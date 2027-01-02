using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Settings;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.India;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.Transactions;

namespace ArgoBooks.Core.Services;

/// <summary>Why a number pattern, or the number a series should give next, can't be saved.</summary>
public enum SeriesProblemKind
{
    /// <summary>The pattern has no {0000}, or more than one.</summary>
    NoRunningNumber,
    /// <summary>The number has a character GST doesn't allow: only letters, digits, / and - are allowed.</summary>
    BadCharacters,
    /// <summary>The number is longer than GST's 16 characters.</summary>
    TooLong,
    /// <summary>Numbers start again each April but the pattern has no year, so they would repeat.</summary>
    NeedsYear,
    /// <summary>The next number is below 1.</summary>
    NumberTooSmall,
    /// <summary>The next number is already on a document.</summary>
    AlreadyUsed,
    /// <summary>The next number comes before a number already used this financial year.</summary>
    BeforeLastUsed
}

/// <summary>A problem with a pattern or a next number.</summary>
/// <param name="Number">The number the problem is about: the number the pattern would print, the one already used, or the last one used.</param>
/// <param name="Length">How many characters the number has, for <see cref="SeriesProblemKind.TooLong"/>.</param>
public sealed record SeriesProblem(SeriesProblemKind Kind, string Number = "", int Length = 0);

/// <summary>A number a series gave out, and where it sits in the series.</summary>
public sealed record ClaimedNumber(string Number, SeriesNumber Series);

/// <summary>A document numbered from a series.</summary>
public sealed record NumberedDocument(string Id, string Number, DateTime Date, SeriesNumber Series, bool IsCancelled);

/// <summary>
/// Numbers an Indian business's GST documents, one series for each kind, from patterns such as
/// INV/{FY}/{0000} that start again at 1 each April (CGST Rule 46(b): consecutive, unique in the
/// financial year, at most 16 letters, digits, / and -). In an e-invoicing country it numbers the
/// invoices and corrective documents that go to the tax system, one gapless series a calendar year.
/// </summary>
/// <remarks>The next number follows both the last one given out and the highest on a document, so a number held by an invoice still being sent is never given out twice.</remarks>
public sealed partial class DocumentNumbering(CompanyData data)
{
    private readonly EInvoiceCountry? _country;

    /// <summary>Numbers an e-invoicing company's invoices and corrective documents with its country's default patterns.</summary>
    public DocumentNumbering(CompanyData data, EInvoiceCountry country) : this(data) => _country = country;

    /// <summary>The e-invoicing country this numbers for, or null for India's GST numbering.</summary>
    public EInvoiceCountry? Country => _country;

    /// <summary>The numbering for a company whose e-invoicing country is switched on, or null for any other company.</summary>
    public static DocumentNumbering? ForEInvoicing(CompanyData data) =>
        EInvoiceCountries.For(data) is { } country ? new DocumentNumbering(data, country) : null;

    /// <summary>
    /// The pattern an e-invoicing country's series starts with. Croatia prints the three-part number
    /// its Fiscalisation Act asks for (article 9): running number, premises mark, device mark.
    /// </summary>
    public static string DefaultPattern(EInvoiceCountry country, DocumentKind kind)
    {
        if (country == EInvoiceCountry.Croatia)
            return "{0}/{PREMISES}/{DEVICE}";
        // DIAN numbers each kind of note on its own internal consecutive, and invoices from the prefix of their resolution.
        if (country == EInvoiceCountry.Colombia)
            return kind switch
            {
                DocumentKind.CreditNote => "NC{0}",
                DocumentKind.DebitNote => "ND{0}",
                _ => "FE{0}"
            };
        if (kind == DocumentKind.CorrectiveInvoice)
            return country switch
            {
                EInvoiceCountry.Poland => "KOR/{YYYY}/{0000}",
                EInvoiceCountry.Mexico => "NC-{0000}",
                EInvoiceCountry.Peru => "FC01-{0}",
                EInvoiceCountry.Chile => "NC {0}",
                EInvoiceCountry.Spain => "R{YYYY}-{0000}",
                EInvoiceCountry.Pakistan => "DN-{YYYY}-{0000}",
                _ => "CN/{YYYY}/{0000}"
            };
        if (kind == DocumentKind.SelfInvoice)
            return "AF/{YYYY}/{0000}";
        return country switch
        {
            EInvoiceCountry.Poland => "FV/{YYYY}/{0000}",
            EInvoiceCountry.Hungary => "SZ/{YYYY}/{0000}",
            EInvoiceCountry.Italy => "FT/{YYYY}/{0000}",
            EInvoiceCountry.Romania => "FCT/{YYYY}/{0000}",
            EInvoiceCountry.Slovakia => "FA/{YYYY}/{0000}",
            EInvoiceCountry.Germany => "RE-{YYYY}-{0000}",
            EInvoiceCountry.Mexico => "A-{0000}",
            EInvoiceCountry.Singapore => "INV-{YYYY}-{0000}",
            EInvoiceCountry.France => "FA-{YYYY}-{0000}",
            EInvoiceCountry.Peru => "F001-{0}",
            EInvoiceCountry.Chile => "FE {0}",
            EInvoiceCountry.Spain => "F{YYYY}-{0000}",
            // The DPS number is numeric only, so a Brazilian invoice's number is the plain running count.
            EInvoiceCountry.Brazil => "{0}",
            EInvoiceCountry.Pakistan => "STI-{YYYY}-{0000}",
            _ => "INV/{YYYY}/{0000}"
        };
    }

    /// <summary>
    /// The number an e-invoicing pattern prints: what <see cref="Format(string, int, int)"/> prints,
    /// with {MM} the document's month and {PREMISES} and {DEVICE} the marks of the place it is issued.
    /// </summary>
    public static string Format(string pattern, int year, int number, DateTime date, SeriesPlace? place)
    {
        var text = MonthPlaceholder().Replace(pattern, date.Month.ToString("D2", CultureInfo.InvariantCulture));
        text = PremisesPlaceholder().Replace(text, place?.Premises ?? string.Empty);
        text = DevicePlaceholder().Replace(text, place?.Device ?? string.Empty);
        return Format(text, year, number);
    }
    /// <summary>The most characters a GST document number may have.</summary>
    public const int MaxLength = 16;

    /// <summary>The agency id of a GST registration in the sales tax rules.</summary>
    public const string GstAgencyId = "in-gst";

    /// <summary>The kinds of document with a series of their own, in the order the Document numbers window lists them.</summary>
    public static IReadOnlyList<DocumentKind> SeriesKinds { get; } =
    [
        DocumentKind.TaxInvoice,
        DocumentKind.BillOfSupply,
        DocumentKind.CreditNote,
        DocumentKind.DebitNote,
        DocumentKind.SelfInvoice,
        DocumentKind.PaymentVoucher
    ];

    /// <summary>The numbering for a company whose documents are numbered from series, or null for one whose aren't.</summary>
    public static DocumentNumbering? For(CompanyData data) => UsesSeries(data) ? new DocumentNumbering(data) : null;

    /// <summary>Whether the company numbers its documents from series, which an Indian business does.</summary>
    public static bool UsesSeries(CompanyData data) =>
        Countries.NormalizeCountry(data.Settings.Company.Country) == "India";

    /// <summary>The series a kind of document is numbered from. An invoice from a business with no GST registration uses the tax invoice series.</summary>
    public static DocumentKind SeriesOf(DocumentKind kind) =>
        kind == DocumentKind.Invoice ? DocumentKind.TaxInvoice : kind;

    /// <summary>The pattern a series starts with.</summary>
    public static string DefaultPattern(DocumentKind kind) => SeriesOf(kind) switch
    {
        DocumentKind.BillOfSupply => "BOS/{FY}/{0000}",
        DocumentKind.CreditNote => "CN/{FY}/{0000}",
        DocumentKind.DebitNote => "DN/{FY}/{0000}",
        DocumentKind.SelfInvoice => "SI/{FY}/{0000}",
        DocumentKind.PaymentVoucher => "PV/{FY}/{0000}",
        _ => "INV/{FY}/{0000}"
    };

    /// <summary>The year the financial year holding <paramref name="date"/> starts in. India's runs from April to March, so 15 January 2027 is in 2026.</summary>
    public static int FinancialYearOf(DateTime date) => date.Month >= 4 ? date.Year : date.Year - 1;

    /// <summary>
    /// The number <paramref name="pattern"/> prints: {FY} is the financial year as 26-27, {YYYY} the
    /// year it starts in, and {0000} the running number with at least that many digits.
    /// </summary>
    public static string Format(string pattern, int year, int number)
    {
        var text = FyPlaceholder().Replace(pattern, $"{year % 100:D2}-{(year + 1) % 100:D2}");
        text = YearPlaceholder().Replace(text, year.ToString("D4", CultureInfo.InvariantCulture));
        return RunningPlaceholder().Replace(text, m => number.ToString(CultureInfo.InvariantCulture).PadLeft(m.Length - 2, '0'));
    }

    /// <summary>Whether <paramref name="number"/> fits GST's rule: 1 to 16 letters, digits, / and -.</summary>
    public static bool IsValidNumber(string number) => number.Length is > 0 and <= MaxLength && AllowedNumber().IsMatch(number);

    /// <summary>What stops <paramref name="pattern"/> being saved when its next running number is <paramref name="next"/> in the financial year starting in <paramref name="year"/>, or null when nothing does.</summary>
    public static SeriesProblem? PatternProblem(string pattern, bool restartEachApril, int year, int next)
    {
        if (RunningPlaceholder().Count(pattern) != 1)
            return new SeriesProblem(SeriesProblemKind.NoRunningNumber);

        var number = Format(pattern, year, Math.Max(next, 1));
        if (!AllowedNumber().IsMatch(number))
            return new SeriesProblem(SeriesProblemKind.BadCharacters, number);
        if (number.Length > MaxLength)
            return new SeriesProblem(SeriesProblemKind.TooLong, number, number.Length);
        if (restartEachApril && !FyPlaceholder().IsMatch(pattern) && !YearPlaceholder().IsMatch(pattern))
            return new SeriesProblem(SeriesProblemKind.NeedsYear, number);
        return null;
    }

    /// <summary>Whether a document is kept and cancelled rather than deleted, so its series has no gap.</summary>
    public static bool CancelsInsteadOfDeleting(Invoice invoice) => invoice.Series != null;

    /// <summary>Marks a numbered document cancelled, keeping it and its number, and returns what puts it back as it was.</summary>
    public static Action Cancel(Invoice invoice)
    {
        var status = invoice.Status;
        var updated = invoice.UpdatedAt;
        var entry = new InvoiceHistoryEntry { Action = "Cancelled", Timestamp = DateTime.UtcNow };

        invoice.Status = InvoiceStatus.Cancelled;
        invoice.History.Add(entry);
        invoice.UpdatedAt = entry.Timestamp;

        return () =>
        {
            invoice.Status = status;
            invoice.History.Remove(entry);
            invoice.UpdatedAt = updated;
        };
    }

    /// <summary>Files a draft under a new record ID and points everything that refers to it at the new ID, so the number it was filed under is free again.</summary>
    public static void ChangeDraftId(CompanyData data, Invoice draft, string id)
    {
        var old = draft.Id;
        if (old == id) return;

        foreach (var rental in data.Rentals)
        {
            var at = rental.InvoiceIds.IndexOf(old);
            if (at >= 0) rental.InvoiceIds[at] = id;
        }
        foreach (var schedule in data.RecurringInvoices.Where(s => s.SourceInvoiceId == old))
            schedule.SourceInvoiceId = id;
        foreach (var quote in data.Quotes.Where(q => q.ConvertedInvoiceId == old))
            quote.ConvertedInvoiceId = id;
        foreach (var payment in data.Payments.Where(p => p.InvoiceId == old))
            payment.InvoiceId = id;
        foreach (var revenue in data.Revenues.Where(r => r.InvoiceId == old))
            revenue.InvoiceId = id;
        foreach (var queued in data.PendingConversions.Where(p => p.Key == UsdConversion.KeyOf(draft)))
            queued.TransactionId = id;
        draft.Id = id;
    }

    /// <summary>True when every series starts again at 1 on 1 April.</summary>
    public bool RestartEachApril => _country != EInvoiceCountry.Colombia && (data.Settings.DocumentSeries?.RestartEachApril ?? true);

    /// <summary>The pattern a kind of document is numbered with.</summary>
    public string PatternOf(DocumentKind kind, SeriesPlace? place = null) =>
        (Stored(kind, place?.Scope) ?? Stored(kind, null))?.Pattern is { } pattern && RunningPlaceholder().Count(pattern) == 1 ? pattern : DefaultFor(kind);

    private string DefaultFor(DocumentKind kind) =>
        InvoiceResolution(kind) is { } resolution ? resolution.Prefix + "{0}"
        : _country is { } country ? DefaultPattern(country, StoredKind(kind)) : DefaultPattern(kind);

    /// <summary>The DIAN numbering resolution a Colombian invoice takes its number from: one with numbers left, in force on the day when one is, valid the longest.</summary>
    private DianResolution? InvoiceResolution(DocumentKind kind, DateTime? date = null) =>
        _country == EInvoiceCountry.Colombia && StoredKind(kind) == DocumentKind.Invoice
            ? data.Settings.EInvoicing?.Colombia?.Resolutions.Where(r => r.Document == DianResolutionKind.Invoice && r.Left > 0)
                .OrderByDescending(r => date is { } day && r.ValidOn(day)).ThenByDescending(r => r.ValidTo).FirstOrDefault()
            : null;

    /// <summary>The year a document dated <paramref name="date"/> is numbered in: India's financial year, or the calendar year in an e-invoicing country.</summary>
    public int YearOf(DateTime date) => _country == null ? FinancialYearOf(date) : date.Year;

    /// <summary>
    /// The series a kind of document takes its number from. In an e-invoicing country a corrective
    /// document takes the next invoice number, unless the business keeps a corrective series.
    /// </summary>
    public DocumentKind StoredKind(DocumentKind kind)
    {
        if (_country == null)
            return SeriesOf(kind);
        if (_country == EInvoiceCountry.Colombia && kind is DocumentKind.CreditNote or DocumentKind.DebitNote)
            return kind;
        // An FBR debit note takes value off an invoice and has a series of its own, while more value goes on a new sales tax invoice.
        if (_country == EInvoiceCountry.Pakistan && kind is DocumentKind.CreditNote or DocumentKind.DebitNote or DocumentKind.CorrectiveInvoice)
            return kind == DocumentKind.DebitNote ? DocumentKind.Invoice : DocumentKind.CorrectiveInvoice;
        // Spain asks for rectifying invoices in a series of their own (RD 1619/2012 article 6.1.a).
        if (kind is DocumentKind.CreditNote or DocumentKind.DebitNote or DocumentKind.CorrectiveInvoice)
            return _country == EInvoiceCountry.Spain || data.Settings.DocumentSeries?.Series.Any(s => s.Kind == DocumentKind.CorrectiveInvoice) == true
                ? DocumentKind.CorrectiveInvoice
                : DocumentKind.Invoice;
        // Italy's guide to TD17 to TD19 advises a series of their own for self-invoices.
        return kind == DocumentKind.SelfInvoice ? DocumentKind.SelfInvoice : DocumentKind.Invoice;
    }

    /// <summary>The kind of document a new invoice is: a bill of supply under the composition scheme, a plain invoice without a GST registration, and otherwise a tax invoice.</summary>
    public DocumentKind KindForNewInvoice()
    {
        if (_country != null) return DocumentKind.Invoice;
        var gst = data.Settings.Company.SalesTaxRegistrations.FirstOrDefault(r => r.AgencyId == GstAgencyId);
        if (gst == null) return DocumentKind.Invoice;
        return gst.FilingMethodId == "composition" ? DocumentKind.BillOfSupply : DocumentKind.TaxInvoice;
    }

    /// <summary>Every document numbered from a series, with its number and whether it was cancelled. An expense's self-invoice and payment voucher carry the expense's id.</summary>
    public IEnumerable<NumberedDocument> NumberedDocuments() =>
        data.Invoices.Where(i => i.Series != null)
            .Select(i => new NumberedDocument(i.Id, i.InvoiceNumber, i.IssueDate, i.Series!, i.Status == InvoiceStatus.Cancelled))
            .Concat(ExpenseDocuments())
            .Concat(NoteDocuments());

    private IEnumerable<NumberedDocument> NoteDocuments() =>
        (data.CorrectionNotes ?? []).Where(n => n.Series != null)
            .Select(n => new NumberedDocument(n.Id, n.Number, n.Date, n.Series!, n.Status == CorrectionNoteStatus.Cancelled));

    private IEnumerable<NumberedDocument> ExpenseDocuments() =>
        data.Expenses.Where(e => e.Gst != null)
            .SelectMany(e => new[] { e.Gst!.SelfInvoice, e.Gst.PaymentVoucher }.OfType<GstDocument>()
                .Select(d => new NumberedDocument(e.Id, d.Number, d.Date, d.Series, false)))
            .Concat(data.Expenses.Where(e => e.SelfInvoice is { Series: not null })
                .Select(e => new NumberedDocument(e.Id, e.SelfInvoice!.Number, e.SelfInvoice.IssueDate, e.SelfInvoice.Series!, false)));

    /// <summary>The running number a kind of document dated <paramref name="date"/> would take next, with numbers starting again each April or not as <paramref name="restartEachApril"/> says (as saved when null).</summary>
    public int NextRunningNumber(DocumentKind kind, DateTime date, bool? restartEachApril = null, SeriesPlace? place = null) =>
        Free(kind, date, null, restartEachApril ?? RestartEachApril, place).Running;

    /// <summary>The number a kind of document dated <paramref name="date"/> would take next, without taking it.</summary>
    public string Peek(DocumentKind kind, DateTime date, SeriesPlace? place = null) => Free(kind, date, null, RestartEachApril, place).Number;

    /// <summary>
    /// Takes the next number for a kind of document dated <paramref name="date"/>. A <paramref name="taken"/>
    /// set, given when many documents are numbered before any is added, must hold every number and
    /// id the company already has; the number taken is added to it.
    /// </summary>
    public ClaimedNumber Claim(DocumentKind kind, DateTime date, ISet<string>? taken = null, SeriesPlace? place = null)
    {
        var year = YearOf(date);
        var (number, running) = Free(kind, date, taken, RestartEachApril, place);
        Series(kind, place).Last[KeyFor(year, RestartEachApril)] = running;
        if (InvoiceResolution(kind, date) is { Confirmed: true } resolution)
            resolution.Next = running + 1;
        taken?.Add(number);
        return new ClaimedNumber(number, new SeriesNumber { Kind = StoredKind(kind), Year = year, Number = running, Scope = place?.Scope });
    }

    /// <summary>Gives back a number no document went out with, when it is the last one its series gave out, so the next document takes it instead of leaving a gap.</summary>
    public void Release(SeriesNumber number)
    {
        if (PeruChileNumbers.Release(data, number))
            return;
        var key = KeyFor(number.Year, RestartEachApril);
        var all = data.Settings.DocumentSeries?.Series ?? [];
        var series = all.FirstOrDefault(s => s.Kind == number.Kind && s.Scope == number.Scope)
                     ?? (number.Scope == null ? all.FirstOrDefault(s => s.Kind == SeriesOf(number.Kind) && s.Scope == null) : null);
        if (series != null && series.Last.TryGetValue(key, out var last) && last == number.Number)
        {
            series.Last[key] = last - 1;
            if (InvoiceResolution(number.Kind) is { Confirmed: true } resolution && resolution.Next == number.Number + 1)
                resolution.Next = number.Number;
        }
    }

    /// <summary>Whether an invoice's id or number, or a note's or expense document's number, is <paramref name="number"/> already.</summary>
    public bool IsTaken(string number) => UsedNumbers().Contains(number);

    /// <summary>What stops the series giving <paramref name="next"/> next in the financial year holding <paramref name="date"/>, printed with <paramref name="pattern"/> (the series' own when null), or null when nothing does.</summary>
    public SeriesProblem? NextNumberProblem(DocumentKind kind, DateTime date, int next, string? pattern = null, bool? restartEachApril = null)
    {
        if (next < 1)
            return new SeriesProblem(SeriesProblemKind.NumberTooSmall);

        var year = YearOf(date);
        var number = Print(pattern ?? PatternOf(kind), year, next, date, null);
        if (UsedNumbers().Contains(number))
            return new SeriesProblem(SeriesProblemKind.AlreadyUsed, number);
        if (HighestUsed(kind, year, restartEachApril ?? RestartEachApril) is { } last && next <= last.Series.Number)
            return new SeriesProblem(SeriesProblemKind.BeforeLastUsed, last.Number);
        return null;
    }

    /// <summary>Gives an e-invoicing company's corrective documents a series of their own, apart from its invoices.</summary>
    public void KeepCorrectiveSeries(string? pattern = null)
    {
        if (_country is not { } country || data.Settings.DocumentSeries?.Series.Any(s => s.Kind == DocumentKind.CorrectiveInvoice) == true)
            return;
        Settings().Series.Add(new DocumentSeries { Kind = DocumentKind.CorrectiveInvoice, Pattern = pattern ?? DefaultPattern(country, DocumentKind.CorrectiveInvoice) });
    }

    /// <summary>Changes the pattern a kind of document is numbered with. Documents already numbered keep their numbers.</summary>
    public void SetPattern(DocumentKind kind, string pattern) => Series(kind).Pattern = pattern;

    /// <summary>Makes <paramref name="next"/> the running number the series gives next in the financial year holding <paramref name="date"/>.</summary>
    public void SetNextNumber(DocumentKind kind, DateTime date, int next, SeriesPlace? place = null) =>
        Series(kind, place).Last[KeyFor(YearOf(date), RestartEachApril)] = next - 1;

    /// <summary>Sets whether every series starts again at 1 on 1 April.</summary>
    public void SetRestartEachApril(bool restart) => Settings().RestartEachApril = restart;

    private static int KeyFor(int year, bool restart) => restart ? year : 0;

    private DocumentSeries? Stored(DocumentKind kind, string? scope = null)
    {
        var stored = StoredKind(kind);
        return data.Settings.DocumentSeries?.Series.FirstOrDefault(s => s.Kind == stored && s.Scope == scope);
    }

    private DocumentSeriesSettings Settings() => data.Settings.DocumentSeries ??= new DocumentSeriesSettings();

    private DocumentSeries Series(DocumentKind kind, SeriesPlace? place = null)
    {
        if (Stored(kind, place?.Scope) is { } series) return series;
        series = new DocumentSeries { Kind = StoredKind(kind), Scope = place?.Scope, Pattern = PatternOf(kind, place) };
        Settings().Series.Add(series);
        return series;
    }

    private string Print(string pattern, int year, int running, DateTime date, SeriesPlace? place) =>
        _country == null ? Format(pattern, year, running) : Format(pattern, year, running, date, place);

    private (string Number, int Running) Free(DocumentKind kind, DateTime date, ISet<string>? taken, bool restart, SeriesPlace? place)
    {
        var year = YearOf(date);
        var pattern = PatternOf(kind, place);
        var lastGiven = Stored(kind, place?.Scope)?.Last.GetValueOrDefault(KeyFor(year, restart)) ?? 0;
        var running = checked(Math.Max(lastGiven, Highest(kind, year, restart, taken, place?.Scope)) + 1);
        if (InvoiceResolution(kind, date) is { Confirmed: true, Next: { } next })
            running = (int)Math.Max(running, next);
        var used = taken ?? UsedNumbers();

        var number = Print(pattern, year, running, date, place);
        while (used.Contains(number))
            number = Print(pattern, year, running = checked(running + 1), date, place);
        return (number, running);
    }

    private static readonly ConditionalWeakTable<ISet<string>, Dictionary<(CompanyData, DocumentKind, string?, bool, int), int>> HighestWhileTaken = new();

    // Documents numbered with a taken set take numbers from these claims, so the books' highest can't pass the last number given while the set is in use.
    private int Highest(DocumentKind kind, int year, bool restart, ISet<string>? taken, string? scope = null)
    {
        if (taken == null)
            return HighestUsed(kind, year, restart, scope)?.Series.Number ?? 0;

        var known = HighestWhileTaken.GetOrCreateValue(taken);
        var key = (data, StoredKind(kind), scope, restart, KeyFor(year, restart));
        if (!known.TryGetValue(key, out int highest))
            known[key] = highest = HighestUsed(kind, year, restart, scope)?.Series.Number ?? 0;
        return highest;
    }

    // With numbers that don't start again each year, the whole series counts, whatever year each document is in.
    private NumberedDocument? HighestUsed(DocumentKind kind, int year, bool restart, string? scope = null)
    {
        var series = StoredKind(kind);
        return NumberedDocuments()
            .Where(d => d.Series.Kind == series && d.Series.Scope == scope && (!restart || d.Series.Year == year))
            .MaxBy(d => d.Series.Number);
    }

    // Every invoice's id and number and every expense document's and note's number, so no number is given out twice anywhere in the company, even in another year.
    private HashSet<string> UsedNumbers() =>
        IdGenerator.TakenSet(data.Invoices.SelectMany(i => new[] { i.Id, i.InvoiceNumber })
            .Concat(ExpenseDocuments().Select(d => d.Number)).Concat(NoteDocuments().Select(d => d.Number)));

    [GeneratedRegex(@"\{FY\}", RegexOptions.IgnoreCase)]
    private static partial Regex FyPlaceholder();

    [GeneratedRegex(@"\{YYYY\}", RegexOptions.IgnoreCase)]
    private static partial Regex YearPlaceholder();

    [GeneratedRegex(@"\{0+\}")]
    private static partial Regex RunningPlaceholder();

    [GeneratedRegex(@"\{MM\}", RegexOptions.IgnoreCase)]
    private static partial Regex MonthPlaceholder();

    [GeneratedRegex(@"\{PREMISES\}", RegexOptions.IgnoreCase)]
    private static partial Regex PremisesPlaceholder();

    [GeneratedRegex(@"\{DEVICE\}", RegexOptions.IgnoreCase)]
    private static partial Regex DevicePlaceholder();

    [GeneratedRegex(@"^[A-Za-z0-9/-]+$")]
    private static partial Regex AllowedNumber();
}
