using System.IO.Compression;
using System.Reflection;
using ArgoBooks.Core.Models.SalesTax;

namespace ArgoBooks.Core.Services.SalesTax;

/// <summary>
/// The HSN codes for goods and SAC codes for services that GST invoices and returns use, searchable by code or by
/// everyday word, so typing "chair" or "940" both find 9401. The files it reads explain their own layout.
/// </summary>
public sealed class HsnCatalog
{
    /// <summary>How long a description GSTR-1's HSN summary takes.</summary>
    public const int ReturnDescriptionLength = 30;

    /// <summary>The fewest digits any invoice may show.</summary>
    public const int FewestDigits = 4;

    /// <summary>Turnover above which invoices need six-digit codes rather than four (Notification 78/2020-Central Tax).</summary>
    public const decimal SixDigitTurnover = 5_00_00_000m;

    private const string CodesFile = "hsn-sac.tsv";
    private const string WordsFile = "hsn-words.tsv";

    private static readonly Lazy<HsnCatalog> BuiltInCatalog = new(LoadBuiltIn);

    private static readonly HashSet<string> LinkingWords = ["a", "an", "and", "for", "in", "of", "or", "the", "to", "with"];

    private readonly Dictionary<string, HsnCode> _byCode;
    private readonly List<Entry> _entries;

    private HsnCatalog(List<HsnCode> codes, List<string> skipped)
    {
        All = codes;
        Skipped = skipped;
        _byCode = codes.ToDictionary(c => c.Code);
        _entries = codes.Select(c => new Entry(c, WordsOf(c.Description), WordsOf(c.ShortName ?? ""), PhrasesOf(c.Words),
            PhrasesOf(Ancestors(c.Code).SelectMany(a => a.Words)))).ToList();
    }

    /// <summary>The list built into the app.</summary>
    public static HsnCatalog BuiltIn => BuiltInCatalog.Value;

    /// <summary>Every code, in the order the file lists them.</summary>
    public IReadOnlyList<HsnCode> All { get; }

    /// <summary>The lines that could not be read, each with the reason, so a bad file shows up in tests rather than as missing codes.</summary>
    public IReadOnlyList<string> Skipped { get; }

    /// <summary>The code, however it was typed ("9401.61" finds 940161), or null when it is not on the list.</summary>
    public HsnCode? Find(string? code) => Normalize(code) is { } digits ? _byCode.GetValueOrDefault(digits) : null;

    /// <summary>Six digits for a business whose turnover last year was more than ₹5 crore, otherwise four.</summary>
    public static int RequiredDigits(decimal turnoverLastYear) => turnoverLastYear > SixDigitTurnover ? 6 : FewestDigits;

    /// <summary>Whether a product's code can go on a GST invoice: on the list, of the product's kind, and long enough.</summary>
    public HsnCodeCheck Check(string? code, HsnKind kind, int minimumDigits)
    {
        if (string.IsNullOrWhiteSpace(code))
            return HsnCodeCheck.Missing;
        if (Find(code) is not { } found)
            return HsnCodeCheck.NotInList;
        if (found.Kind != kind)
            return HsnCodeCheck.WrongKind;
        return found.Code.Length < minimumDigits ? HsnCodeCheck.TooFewDigits : HsnCodeCheck.Ok;
    }

    /// <summary>
    /// The codes of one kind that match the text, best first. Digits match the start of a code; words match a code's
    /// search words, short name or description, and a code matching more of the words ranks higher.
    /// </summary>
    public IReadOnlyList<HsnCode> Search(string? text, HsnKind kind, int minimumDigits = FewestDigits, int limit = 50)
    {
        if (string.IsNullOrWhiteSpace(text))
            return [];

        var candidates = _entries.Where(e => e.Code.Kind == kind && e.Code.Code.Length >= Math.Max(minimumDigits, FewestDigits));

        if (DigitsOf(text) is { } digits)
        {
            return candidates.Where(e => e.Code.Code.StartsWith(digits, StringComparison.Ordinal))
                .OrderBy(e => e.Code.Code.Length).ThenBy(e => e.Code.Code, StringComparer.Ordinal)
                .Take(limit).Select(e => e.Code).ToList();
        }

        var tokens = WordsOf(text);
        var meaningful = tokens.Where(t => !LinkingWords.Contains(t)).ToList();
        if (meaningful.Count > 0)
            tokens = meaningful;
        if (tokens.Count == 0)
            return [];

        return candidates
            .Select(e => (Entry: e, Score: Score(e, tokens)))
            .Where(x => x.Score > 0)
            .OrderByDescending(x => x.Score).ThenBy(x => x.Entry.Code.Code.Length).ThenBy(x => x.Entry.Code.Code, StringComparer.Ordinal)
            .Take(limit).Select(x => x.Entry.Code).ToList();
    }

    /// <summary>Text cut to 30 characters at the end of a word, as GSTR-1's HSN summary needs.</summary>
    public static string CutForReturn(string text)
    {
        var trimmed = text.Trim();
        if (trimmed.Length <= ReturnDescriptionLength)
            return trimmed;

        var lastSpace = trimmed.LastIndexOf(' ', ReturnDescriptionLength);
        var cut = lastSpace > 0 ? trimmed[..lastSpace] : trimmed[..ReturnDescriptionLength];
        return cut.TrimEnd(' ', ',', ';', ':', '-', '(');
    }

    /// <summary>Reads the list from the codes file and, if there is one, the words file.</summary>
    public static HsnCatalog Parse(TextReader codes, TextReader? words = null)
    {
        var skipped = new List<string>();
        var read = new List<HsnCode>();
        var seen = new HashSet<string>();

        foreach (var (lineNumber, fields) in Lines(codes))
        {
            var code = Normalize(fields[0]);
            if (code == null || code.Length > 8)
                skipped.Add($"{CodesFile} line {lineNumber}: \"{fields[0]}\" is not a code of 4 to 8 digits.");
            else if (fields.Length < 2 || string.IsNullOrWhiteSpace(fields[1]))
                skipped.Add($"{CodesFile} line {lineNumber}: {code} has no description.");
            else if (!seen.Add(code))
                skipped.Add($"{CodesFile} line {lineNumber}: {code} is listed twice.");
            else
                read.Add(new HsnCode(code, fields[1].Trim()));
        }

        if (words != null)
        {
            var index = read.Select((c, i) => (c.Code, i)).ToDictionary(x => x.Code, x => x.i);
            foreach (var (lineNumber, fields) in Lines(words))
            {
                var code = Normalize(fields[0]);
                if (code == null || !index.TryGetValue(code, out var at))
                {
                    skipped.Add($"{WordsFile} line {lineNumber}: \"{fields[0]}\" is not on the list.");
                    continue;
                }

                var shortName = fields.Length > 1 && !string.IsNullOrWhiteSpace(fields[1]) ? CutForReturn(fields[1]) : null;
                var searchWords = fields.Length > 2
                    ? fields[2].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(w => w.ToLowerInvariant()).ToList()
                    : [];
                read[at] = read[at] with { ShortName = shortName, Words = searchWords };
            }
        }

        return new HsnCatalog(read, skipped);
    }

    /// <summary>The digits of a code typed with or without dots and spaces, or null when it is not a code of at least four digits.</summary>
    public static string? Normalize(string? code)
    {
        if (string.IsNullOrWhiteSpace(code))
            return null;

        return DigitsOf(code) is { Length: >= FewestDigits } digits ? digits : null;
    }

    private static string? DigitsOf(string text)
    {
        var digits = new string(text.Where(c => c != ' ' && c != '.').ToArray());
        return digits.Length > 0 && digits.All(char.IsAsciiDigit) ? digits : null;
    }

    private IEnumerable<HsnCode> Ancestors(string code)
    {
        for (var length = FewestDigits; length < code.Length; length++)
        {
            if (_byCode.GetValueOrDefault(code[..length]) is { } ancestor)
                yield return ancestor;
        }
    }

    // Each typed word scores its best match, so a word people use for the code outranks one that only appears in the legal text.
    private static double Score(Entry entry, List<string> tokens)
    {
        double total = 0;
        foreach (var token in tokens)
        {
            var stem = token.Length > 3 && token.EndsWith('s') ? token[..^1] : token;
            var best = Math.Max(
                Math.Max(PhraseScore(entry.OwnWords, token, stem, single: 4, inPhrase: 3, prefix: 2.5),
                    PhraseScore(entry.InheritedWords, token, stem, single: 2.5, inPhrase: 1.5, prefix: 1)),
                Math.Max(WordScore(entry.ShortWords, token, stem, exact: 2.5, prefix: 2),
                    WordScore(entry.DescriptionWords, token, stem, exact: 1.5, prefix: 1)));
            total += best;
        }
        return total;
    }

    private static double PhraseScore(List<string[]> phrases, string token, string stem, double single, double inPhrase, double prefix)
    {
        double best = 0;
        foreach (var phrase in phrases)
        {
            foreach (var word in phrase)
            {
                if (word == token || word == stem)
                    best = Math.Max(best, phrase.Length == 1 ? single : inPhrase);
                else if (word.StartsWith(stem, StringComparison.Ordinal))
                    best = Math.Max(best, prefix);
            }
        }
        return best;
    }

    private static double WordScore(List<string> words, string token, string stem, double exact, double prefix)
    {
        double best = 0;
        foreach (var word in words)
        {
            if (word == token || word == stem)
                return exact;
            if (word.StartsWith(stem, StringComparison.Ordinal))
                best = prefix;
        }
        return best;
    }

    private static List<string> WordsOf(string text)
    {
        var words = new List<string>();
        var start = -1;
        for (var i = 0; i <= text.Length; i++)
        {
            var inWord = i < text.Length && char.IsLetterOrDigit(text[i]);
            if (inWord && start < 0)
                start = i;
            else if (!inWord && start >= 0)
            {
                words.Add(text[start..i].ToLowerInvariant());
                start = -1;
            }
        }
        return words;
    }

    private static List<string[]> PhrasesOf(IEnumerable<string> words) => words.Select(w => WordsOf(w).ToArray()).Where(p => p.Length > 0).ToList();

    private static IEnumerable<(int LineNumber, string[] Fields)> Lines(TextReader reader)
    {
        var lineNumber = 0;
        while (reader.ReadLine() is { } line)
        {
            lineNumber++;
            if (string.IsNullOrWhiteSpace(line) || line.TrimStart().StartsWith('#'))
                continue;
            yield return (lineNumber, line.TrimEnd('\r').Split('\t'));
        }
    }

    private static HsnCatalog LoadBuiltIn()
    {
        var assembly = Assembly.GetExecutingAssembly();
        using var codes = OpenResource(assembly, CodesFile);
        using var words = OpenResource(assembly, WordsFile);
        return codes == null
            ? new HsnCatalog([], [$"{CodesFile} is not built into the app."])
            : Parse(codes, words);
    }

    private static StreamReader? OpenResource(Assembly assembly, string fileName)
    {
        var names = assembly.GetManifestResourceNames();
        if (names.FirstOrDefault(n => n.EndsWith("." + fileName + ".gz", StringComparison.Ordinal)) is { } zipped)
            return new StreamReader(new GZipStream(assembly.GetManifestResourceStream(zipped)!, CompressionMode.Decompress));
        if (names.FirstOrDefault(n => n.EndsWith("." + fileName, StringComparison.Ordinal)) is { } plain)
            return new StreamReader(assembly.GetManifestResourceStream(plain)!);
        return null;
    }

    private sealed record Entry(HsnCode Code, List<string> DescriptionWords, List<string> ShortWords, List<string[]> OwnWords, List<string[]> InheritedWords);
}
