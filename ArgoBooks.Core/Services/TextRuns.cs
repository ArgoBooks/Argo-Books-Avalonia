using System.Globalization;
using System.Text;

namespace ArgoBooks.Core.Services;

/// <summary>A writing system, as far as picking a font needs to tell them apart; Chinese characters and kana share one font.</summary>
public enum TextScript
{
    Common,
    Latin,
    Greek,
    Cyrillic,
    Armenian,
    Hebrew,
    Arabic,
    Syriac,
    Thaana,
    Devanagari,
    Bengali,
    Gurmukhi,
    Gujarati,
    Oriya,
    Tamil,
    Telugu,
    Kannada,
    Malayalam,
    Sinhala,
    Thai,
    Lao,
    Tibetan,
    Myanmar,
    Georgian,
    Hangul,
    Ethiopic,
    Khmer,
    Mongolian,
    Cjk,
    Other
}

/// <summary>A stretch of text in one writing system and one direction, given as positions in the original string.</summary>
/// <param name="Level">The direction depth: even reads left to right, odd reads right to left, and 2 is left-to-right text such as a number inside right-to-left text.</param>
public readonly record struct TextRun(int Start, int Length, TextScript Script, int Level)
{
    public bool IsRightToLeft => (Level & 1) == 1;
}

/// <summary>Cuts one line into runs of one writing system and direction, following the Unicode bidirectional rules for a line without embedding controls.</summary>
public static class TextRuns
{
    private enum Bidi : byte { L, R, AL, EN, ES, ET, AN, CS, NSM, BN, B, S, WS, ON }

    /// <summary>Whether a line reads right to left as a whole, which is so when its first letter is from a right-to-left script.</summary>
    public static bool StartsRightToLeft(string text)
    {
        foreach (var rune in text.EnumerateRunes())
        {
            switch (Classify(rune.Value))
            {
                case Bidi.L:
                    return false;
                case Bidi.R or Bidi.AL:
                    return true;
            }
        }
        return false;
    }

    /// <summary>The runs of a line in reading order. The line's direction comes from its first letter unless <paramref name="rightToLeft"/> is given.</summary>
    public static IReadOnlyList<TextRun> Split(string text, bool? rightToLeft = null)
    {
        if (string.IsNullOrEmpty(text))
            return [];

        var length = text.Length;
        var types = new Bidi[length];
        var scripts = new TextScript[length];
        var attached = new bool[length];
        for (var i = 0; i < length;)
        {
            Rune.DecodeFromUtf16(text.AsSpan(i), out var rune, out var used);
            var type = Classify(rune.Value);
            var (script, isAttached) = ScriptOf(rune.Value);
            for (var k = i; k < i + used; k++)
            {
                types[k] = type;
                scripts[k] = script;
                attached[k] = isAttached;
            }
            i += used;
        }

        var levels = ResolveLevels(types, (rightToLeft ?? StartsRightToLeft(text)) ? 1 : 0);
        AssignCommonScripts(scripts, attached, levels);

        var runs = new List<TextRun>();
        var start = 0;
        for (var i = 1; i <= length; i++)
        {
            if (i < length && levels[i] == levels[start] && scripts[i] == scripts[start])
                continue;
            runs.Add(new TextRun(start, i - start, scripts[start], levels[start]));
            start = i;
        }
        return runs;
    }

    /// <summary>The order runs are drawn in from left to right, as indexes into the runs.</summary>
    public static int[] VisualOrder(IReadOnlyList<TextRun> runs) => VisualOrder(runs.Select(r => r.Level).ToArray());

    /// <summary>The order pieces of text at these direction levels are drawn in from left to right.</summary>
    public static int[] VisualOrder(IReadOnlyList<int> levels)
    {
        var order = Enumerable.Range(0, levels.Count).ToArray();
        if (levels.Count == 0)
            return order;

        var highest = levels.Max();
        var lowestOdd = levels.Min() | 1;
        for (var level = highest; level >= lowestOdd; level--)
        {
            for (var i = 0; i < order.Length; i++)
            {
                if (levels[order[i]] < level)
                    continue;
                var end = i;
                while (end < order.Length && levels[order[end]] >= level)
                    end++;
                Array.Reverse(order, i, end - i);
                i = end;
            }
        }
        return order;
    }

    private static int[] ResolveLevels(Bidi[] original, int paragraphLevel)
    {
        var length = original.Length;
        var types = (Bidi[])original.Clone();
        var edge = paragraphLevel == 1 ? Bidi.R : Bidi.L;

        // A combining mark takes the direction of the letter it sits on.
        for (var i = 0; i < length; i++)
        {
            if (types[i] == Bidi.NSM)
                types[i] = i == 0 ? edge : types[i - 1];
        }

        // Digits after Arabic letters are Arabic numbers, which order like right-to-left text does.
        var lastStrong = edge;
        for (var i = 0; i < length; i++)
        {
            if (types[i] is Bidi.L or Bidi.R or Bidi.AL)
                lastStrong = types[i];
            else if (types[i] == Bidi.EN && lastStrong == Bidi.AL)
                types[i] = Bidi.AN;
        }
        for (var i = 0; i < length; i++)
        {
            if (types[i] == Bidi.AL)
                types[i] = Bidi.R;
        }

        // One separator between two numbers belongs to the number, so 1,250.00 and 15/03/2026 stay whole.
        for (var i = 1; i < length - 1; i++)
        {
            if (types[i] is Bidi.ES or Bidi.CS && types[i - 1] == Bidi.EN && types[i + 1] == Bidi.EN)
                types[i] = Bidi.EN;
            else if (types[i] == Bidi.CS && types[i - 1] == Bidi.AN && types[i + 1] == Bidi.AN)
                types[i] = Bidi.AN;
        }

        // Currency and percent signs next to a number belong to it.
        for (var i = 0; i < length; i++)
        {
            if (types[i] != Bidi.ET)
                continue;
            var end = i;
            while (end < length && types[end] == Bidi.ET)
                end++;
            if ((i > 0 && types[i - 1] == Bidi.EN) || (end < length && types[end] == Bidi.EN))
                Array.Fill(types, Bidi.EN, i, end - i);
            i = end - 1;
        }
        for (var i = 0; i < length; i++)
        {
            if (types[i] is Bidi.ES or Bidi.ET or Bidi.CS)
                types[i] = Bidi.ON;
        }

        // A number after left-to-right letters is part of that left-to-right text, as in INV-2026.
        lastStrong = edge;
        for (var i = 0; i < length; i++)
        {
            if (types[i] is Bidi.L or Bidi.R)
                lastStrong = types[i];
            else if (types[i] == Bidi.EN && lastStrong == Bidi.L)
                types[i] = Bidi.L;
        }

        // Spaces and punctuation take the direction around them, or the line's own when the two sides differ.
        for (var i = 0; i < length; i++)
        {
            if (!IsNeutral(types[i]))
                continue;
            var end = i;
            while (end < length && IsNeutral(types[end]))
                end++;
            var before = i == 0 ? edge : StrongDirection(types[i - 1]);
            var after = end == length ? edge : StrongDirection(types[end]);
            Array.Fill(types, before == after ? before : edge, i, end - i);
            i = end - 1;
        }

        var levels = new int[length];
        for (var i = 0; i < length; i++)
        {
            levels[i] = (paragraphLevel, types[i]) switch
            {
                (0, Bidi.R) => 1,
                (0, Bidi.AN or Bidi.EN) => 2,
                (0, _) => 0,
                (_, Bidi.L or Bidi.AN or Bidi.EN) => 2,
                _ => 1
            };
        }

        // Spaces at the end of the line, and tabs, sit at the line's own level.
        for (var i = length - 1; i >= 0 && original[i] is Bidi.WS or Bidi.BN or Bidi.S or Bidi.B; i--)
            levels[i] = paragraphLevel;
        for (var i = 0; i < length; i++)
        {
            if (original[i] is not (Bidi.S or Bidi.B))
                continue;
            levels[i] = paragraphLevel;
            for (var k = i - 1; k >= 0 && original[k] is Bidi.WS or Bidi.BN; k--)
                levels[k] = paragraphLevel;
        }
        return levels;
    }

    private static bool IsNeutral(Bidi type) => type is Bidi.ON or Bidi.WS or Bidi.B or Bidi.S or Bidi.BN;

    private static Bidi StrongDirection(Bidi type) => type == Bidi.L ? Bidi.L : Bidi.R;

    // Spaces, digits and punctuation join the run before them at the same level, or else the one after, so they share its font.
    private static void AssignCommonScripts(TextScript[] scripts, bool[] attached, int[] levels)
    {
        for (var i = 1; i < scripts.Length; i++)
        {
            if (attached[i] || (scripts[i] == TextScript.Common && levels[i] == levels[i - 1]))
                scripts[i] = scripts[i - 1];
        }
        for (var i = scripts.Length - 2; i >= 0; i--)
        {
            if (scripts[i] == TextScript.Common && (attached[i] || levels[i] == levels[i + 1]))
                scripts[i] = scripts[i + 1];
        }
    }

    private static Bidi Classify(int codepoint)
    {
        switch (codepoint)
        {
            case 0x200E:
                return Bidi.L;
            case 0x200F:
                return Bidi.R;
            case 0x061C:
                return Bidi.AL;
            case '\n' or '\r' or 0x1C or 0x1D or 0x1E or 0x85 or 0x2029:
                return Bidi.B;
            case '\t' or 0x0B or 0x1F:
                return Bidi.S;
            case ' ' or 0x0C or 0x1680 or (>= 0x2000 and <= 0x200A) or 0x2028 or 0x205F or 0x3000:
                return Bidi.WS;
            case (>= '0' and <= '9') or 0xB2 or 0xB3 or 0xB9 or (>= 0x06F0 and <= 0x06F9) or 0x2070
                or (>= 0x2074 and <= 0x2079) or (>= 0x2080 and <= 0x2089) or (>= 0xFF10 and <= 0xFF19):
                return Bidi.EN;
            case (>= 0x0600 and <= 0x0605) or (>= 0x0660 and <= 0x0669) or 0x066B or 0x066C or 0x06DD
                or 0x0890 or 0x0891 or 0x08E2 or (>= 0x10E60 and <= 0x10E7E):
                return Bidi.AN;
            case '+' or '-' or 0x207A or 0x207B or 0x208A or 0x208B or 0x2212 or 0xFB29 or 0xFE62 or 0xFE63
                or 0xFF0B or 0xFF0D:
                return Bidi.ES;
            case '#' or '$' or '%' or (>= 0xA2 and <= 0xA5) or 0xB0 or 0xB1 or 0x0609 or 0x060A or 0x066A
                or 0x09F2 or 0x09F3 or 0x09FB or 0x0AF1 or 0x0BF9 or 0x0E3F or 0x17DB or (>= 0x2030 and <= 0x2034)
                or (>= 0x20A0 and <= 0x20CF) or 0x212E or 0x2213 or 0xFE5F or 0xFE69 or 0xFE6A
                or (>= 0xFF03 and <= 0xFF05) or 0xFFE0 or 0xFFE1 or 0xFFE5 or 0xFFE6:
                return Bidi.ET;
            case ',' or '.' or '/' or ':' or 0xA0 or 0x060C or 0x202F or 0x2044 or 0xFE50 or 0xFE52 or 0xFE55
                or 0xFF0C or 0xFF0E or 0xFF0F or 0xFF1A:
                return Bidi.CS;
        }

        var category = CharUnicodeInfo.GetUnicodeCategory(codepoint);
        switch (category)
        {
            case UnicodeCategory.NonSpacingMark or UnicodeCategory.EnclosingMark:
                return Bidi.NSM;
            case UnicodeCategory.Format or UnicodeCategory.Control:
                return Bidi.BN;
        }

        if (codepoint is (>= 0x0590 and <= 0x05FF) or (>= 0x07C0 and <= 0x085F) or (>= 0xFB1D and <= 0xFB4F)
            or (>= 0x10800 and <= 0x10FFF) or (>= 0x1E800 and <= 0x1EDFF))
            return Bidi.R;
        if (codepoint is (>= 0x0600 and <= 0x07BF) or (>= 0x0860 and <= 0x08FF) or (>= 0xFB50 and <= 0xFD3D)
            or (>= 0xFD40 and <= 0xFDFF) or (>= 0xFE70 and <= 0xFEFE) or (>= 0x1EE00 and <= 0x1EEFF))
            return Bidi.AL;

        return category switch
        {
            UnicodeCategory.SpaceSeparator => Bidi.WS,
            UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator => Bidi.B,
            UnicodeCategory.ConnectorPunctuation or UnicodeCategory.DashPunctuation or UnicodeCategory.OpenPunctuation
                or UnicodeCategory.ClosePunctuation or UnicodeCategory.InitialQuotePunctuation
                or UnicodeCategory.FinalQuotePunctuation or UnicodeCategory.OtherPunctuation
                or UnicodeCategory.MathSymbol or UnicodeCategory.CurrencySymbol or UnicodeCategory.ModifierSymbol
                or UnicodeCategory.OtherSymbol or UnicodeCategory.OtherNumber => Bidi.ON,
            _ => Bidi.L
        };
    }

    private static (TextScript Script, bool Attached) ScriptOf(int codepoint)
    {
        var category = CharUnicodeInfo.GetUnicodeCategory(codepoint);
        if (category is UnicodeCategory.NonSpacingMark or UnicodeCategory.EnclosingMark or UnicodeCategory.SpacingCombiningMark
            || codepoint is 0x200C or 0x200D)
        {
            // Marks inside a script's own block still name it, so a Devanagari vowel sign at the start of a cell finds the Devanagari font.
            var own = BlockScript(codepoint);
            return (own, own == TextScript.Common);
        }

        var script = BlockScript(codepoint);
        if (script != TextScript.Common)
            return (script, false);
        return (IsLetter(category) ? TextScript.Other : TextScript.Common, false);
    }

    private static bool IsLetter(UnicodeCategory category) => category is UnicodeCategory.UppercaseLetter
        or UnicodeCategory.LowercaseLetter or UnicodeCategory.TitlecaseLetter or UnicodeCategory.ModifierLetter
        or UnicodeCategory.OtherLetter;

    private static TextScript BlockScript(int c) => c switch
    {
        (>= 'A' and <= 'Z') or (>= 'a' and <= 'z') or 0xAA or 0xBA or (>= 0xC0 and <= 0xD6) or (>= 0xD8 and <= 0xF6)
            or (>= 0xF8 and <= 0x02AF) or (>= 0x1D00 and <= 0x1DBF) or (>= 0x1E00 and <= 0x1EFF)
            or (>= 0x2C60 and <= 0x2C7F) or (>= 0xA720 and <= 0xA7FF) or (>= 0xAB30 and <= 0xAB6F)
            or (>= 0xFB00 and <= 0xFB06) or (>= 0xFF21 and <= 0xFF3A) or (>= 0xFF41 and <= 0xFF5A) => TextScript.Latin,
        (>= 0x0370 and <= 0x03FF) or (>= 0x1F00 and <= 0x1FFF) => TextScript.Greek,
        (>= 0x0400 and <= 0x052F) or (>= 0x1C80 and <= 0x1C8F) or (>= 0x2DE0 and <= 0x2DFF) or (>= 0xA640 and <= 0xA69F) => TextScript.Cyrillic,
        (>= 0x0531 and <= 0x058F) or (>= 0xFB13 and <= 0xFB17) => TextScript.Armenian,
        (>= 0x0591 and <= 0x05FF) or (>= 0xFB1D and <= 0xFB4F) => TextScript.Hebrew,
        (>= 0x0606 and <= 0x065F) or (>= 0x066A and <= 0x06FF) or (>= 0x0750 and <= 0x077F) or (>= 0x0870 and <= 0x08FF)
            or (>= 0xFB50 and <= 0xFDFF) or (>= 0xFE70 and <= 0xFEFE) or (>= 0x1EE00 and <= 0x1EEFF) => TextScript.Arabic,
        >= 0x0700 and <= 0x074F => TextScript.Syriac,
        >= 0x0780 and <= 0x07BF => TextScript.Thaana,
        (>= 0x0900 and <= 0x0963) or (>= 0x0966 and <= 0x097F) or (>= 0xA8E0 and <= 0xA8FF) => TextScript.Devanagari,
        >= 0x0980 and <= 0x09FF => TextScript.Bengali,
        >= 0x0A00 and <= 0x0A7F => TextScript.Gurmukhi,
        >= 0x0A80 and <= 0x0AFF => TextScript.Gujarati,
        >= 0x0B00 and <= 0x0B7F => TextScript.Oriya,
        >= 0x0B80 and <= 0x0BFF => TextScript.Tamil,
        >= 0x0C00 and <= 0x0C7F => TextScript.Telugu,
        >= 0x0C80 and <= 0x0CFF => TextScript.Kannada,
        >= 0x0D00 and <= 0x0D7F => TextScript.Malayalam,
        >= 0x0D80 and <= 0x0DFF => TextScript.Sinhala,
        (>= 0x0E01 and <= 0x0E3A) or (>= 0x0E40 and <= 0x0E7F) => TextScript.Thai,
        >= 0x0E80 and <= 0x0EFF => TextScript.Lao,
        >= 0x0F00 and <= 0x0FFF => TextScript.Tibetan,
        >= 0x1000 and <= 0x109F => TextScript.Myanmar,
        (>= 0x10A0 and <= 0x10FF) or (>= 0x2D00 and <= 0x2D2F) => TextScript.Georgian,
        (>= 0x1100 and <= 0x11FF) or (>= 0x3131 and <= 0x318E) or (>= 0xA960 and <= 0xA97F) or (>= 0xAC00 and <= 0xD7FF)
            or (>= 0xFFA0 and <= 0xFFDC) => TextScript.Hangul,
        (>= 0x1200 and <= 0x139F) or (>= 0x2D80 and <= 0x2DDF) => TextScript.Ethiopic,
        (>= 0x1780 and <= 0x17FF) or (>= 0x19E0 and <= 0x19FF) => TextScript.Khmer,
        >= 0x1800 and <= 0x18AF => TextScript.Mongolian,
        (>= 0x2E80 and <= 0x2FDF) or (>= 0x3005 and <= 0x3007) or (>= 0x3021 and <= 0x3029) or (>= 0x3031 and <= 0x3035)
            or (>= 0x3038 and <= 0x303C) or (>= 0x3041 and <= 0x30FF) or (>= 0x3105 and <= 0x312F)
            or (>= 0x31A0 and <= 0x31FF) or (>= 0x3400 and <= 0x4DBF) or (>= 0x4E00 and <= 0x9FFF)
            or (>= 0xF900 and <= 0xFAFF) or (>= 0xFF66 and <= 0xFF9F) or (>= 0x20000 and <= 0x3FFFF) => TextScript.Cjk,
        _ => TextScript.Common
    };
}
