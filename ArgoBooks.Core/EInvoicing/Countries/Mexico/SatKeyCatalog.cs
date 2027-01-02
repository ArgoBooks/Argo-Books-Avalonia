using System.Globalization;
using System.IO.Compression;
using System.Text;

namespace ArgoBooks.Core.EInvoicing.Mexican;

/// <summary>A large SAT catalogue shipped as a compressed file of keys, official names and similar words, searchable by key or by words.</summary>
internal sealed class SatKeyCatalog
{
    private static readonly HashSet<string> LinkingWords =
        ["a", "al", "con", "de", "del", "e", "el", "en", "la", "las", "los", "o", "para", "por", "sin", "su", "sus", "u", "un", "una", "y"];

    private readonly Dictionary<string, SatCode> _byCode;
    private readonly string[] _similarWords;
    private readonly Lazy<Entry[]> _entries;

    private SatKeyCatalog(List<SatCode> codes, List<string> similarWords)
    {
        Codes = codes;
        _similarWords = [.. similarWords];
        _byCode = codes.ToDictionary(c => c.Code, StringComparer.Ordinal);
        _entries = new Lazy<Entry[]>(Index);
    }

    /// <summary>Every key, in the catalogue's order.</summary>
    public IReadOnlyList<SatCode> Codes { get; }

    public SatCode? Find(string? code) => code != null && _byCode.TryGetValue(code.Trim(), out var found) ? found : null;

    /// <summary>The keys matching the text, best first: digits match the start of a key, words the official name and then the SAT's similar words.</summary>
    public IReadOnlyList<SatCode> Search(string? text, int limit)
    {
        if (string.IsNullOrWhiteSpace(text))
            return [];

        var digits = text.Replace(" ", "").Replace(".", "");
        if (digits.Length > 0 && digits.All(char.IsAsciiDigit))
            return Codes.Where(c => c.Code.StartsWith(digits, StringComparison.Ordinal)).Take(limit).ToList();

        var typed = WordsOf(Fold(text));
        var tokens = typed.Where(t => !LinkingWords.Contains(t)).Distinct().Select(t => new Token(t)).ToList();
        if (tokens.Count == 0)
            tokens = typed.Distinct().Select(t => new Token(t)).ToList();
        if (tokens.Count == 0)
            return [];

        var entries = _entries.Value;
        var found = new List<(int At, int Matched, double Score)>();
        for (var i = 0; i < entries.Length; i++)
        {
            var matched = 0;
            double score = 0;
            foreach (var token in tokens)
            {
                var best = Score(entries[i], token);
                if (best > 0)
                {
                    matched++;
                    score += best;
                }
            }
            if (matched > 0)
                found.Add((i, matched, score));
        }

        // A shorter name is the more general key, which is usually the one a small business wants.
        return found
            .OrderByDescending(f => f.Matched).ThenByDescending(f => f.Score).ThenBy(f => Codes[f.At].Name.Length).ThenBy(f => f.At)
            .Take(limit).Select(f => Codes[f.At]).ToList();
    }

    /// <summary>Reads a catalogue file built into the app, or an empty catalogue when the app was built without it.</summary>
    public static SatKeyCatalog Load(string fileName)
    {
        var assembly = typeof(SatKeyCatalog).Assembly;
        var name = assembly.GetManifestResourceNames().FirstOrDefault(n => n.EndsWith("." + fileName, StringComparison.Ordinal));
        if (name == null)
            return new SatKeyCatalog([], []);
        using var reader = new StreamReader(new GZipStream(assembly.GetManifestResourceStream(name)!, CompressionMode.Decompress), Encoding.UTF8);
        return Read(reader);
    }

    /// <summary>Reads lines of key, name and optional similar words separated by tabs, skipping the lines that start with # and describe the file.</summary>
    public static SatKeyCatalog Read(TextReader reader)
    {
        var codes = new List<SatCode>();
        var words = new List<string>();
        while (reader.ReadLine() is { } line)
        {
            if (line.Length == 0 || line[0] == '#')
                continue;
            var parts = line.Split('\t');
            if (parts.Length < 2)
                continue;
            codes.Add(new SatCode(parts[0], parts[1]));
            words.Add(parts.Length > 2 ? parts[2] : string.Empty);
        }
        return new SatKeyCatalog(codes, words);
    }

    private Entry[] Index()
    {
        var entries = new Entry[Codes.Count];
        for (var i = 0; i < entries.Length; i++)
            entries[i] = new Entry(Codes[i].Code, Haystack(Codes[i].Name), Haystack(_similarWords[i]));
        return entries;
    }

    // A word typed in full scores above one that only starts a longer word, and the official name above the SAT's similar words.
    private static double Score(Entry entry, Token token)
    {
        if (token.IsDigits)
            return entry.Code.StartsWith(token.Text, StringComparison.Ordinal) ? 5 : 0;
        if (entry.Name.Contains(token.Whole, StringComparison.Ordinal))
            return 4;
        if (entry.Name.Contains(token.Start, StringComparison.Ordinal))
            return 3;
        if (entry.Similar.Length == 0)
            return 0;
        if (entry.Similar.Contains(token.Whole, StringComparison.Ordinal))
            return 2;
        return entry.Similar.Contains(token.Start, StringComparison.Ordinal) ? 1.5 : 0;
    }

    // Each word set off by spaces, so a search for " pan " finds the word pan and not empanada.
    private static string Haystack(string text) => text.Length == 0 ? string.Empty : " " + string.Join(' ', WordsOf(Fold(text))) + " ";

    /// <summary>Text in lower case without accents, so "computo" finds "cómputo" and "senal" finds "señal".</summary>
    internal static string Fold(string text)
    {
        var builder = new StringBuilder(text.Length);
        foreach (var c in text.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
                builder.Append(char.ToLowerInvariant(c));
        }
        return builder.ToString();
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
                words.Add(text[start..i]);
                start = -1;
            }
        }
        return words;
    }

    private sealed record Entry(string Code, string Name, string Similar);

    /// <summary>A typed word, with the forms it is looked for in: whole, and as the start of a word once its plural and gender ending are cut.</summary>
    private sealed class Token
    {
        public Token(string text)
        {
            Text = text;
            IsDigits = text.All(char.IsAsciiDigit);
            Whole = " " + text + " ";
            Start = " " + Stem(text);
        }

        public string Text { get; }
        public bool IsDigits { get; }
        public string Whole { get; }
        public string Start { get; }

        // Computadora, computadoras and computadores all start with computador.
        private static string Stem(string word)
        {
            var stem = word.Length > 4 && word.EndsWith("es", StringComparison.Ordinal) ? word[..^2]
                : word.Length > 3 && word.EndsWith('s') ? word[..^1]
                : word;
            return stem.Length > 5 && stem[^1] is 'a' or 'o' or 'e' ? stem[..^1] : stem;
        }
    }
}
