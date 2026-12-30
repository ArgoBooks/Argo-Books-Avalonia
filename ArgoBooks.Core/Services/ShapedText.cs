using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using HarfBuzzSharp;
using SkiaSharp;
using SkiaSharp.HarfBuzz;
using Buffer = HarfBuzzSharp.Buffer;

namespace ArgoBooks.Core.Services;

/// <summary>Draws and measures text in any writing system, giving each run a font that has its letters and shaping it with HarfBuzz.</summary>
public static class ShapedText
{
    private const int LayoutCacheLimit = 4096;

    private static readonly ConcurrentDictionary<LayoutKey, TextLayout> Layouts = new();
    private static readonly ConcurrentDictionary<FaceKey, SKShaper> Shapers = new();
    private static readonly ConcurrentDictionary<(FaceKey Face, string? Language), List<SKTypeface>> Fallbacks = new();
    private static readonly ConcurrentDictionary<FaceKey, bool> CollectionFaces = new();
    private static readonly AsyncLocal<bool> PdfDrawing = new();
    private static readonly Lock ShapeLock = new();

    /// <summary>The app's language code, such as "ja", which decides how Chinese characters are drawn when the text itself does not show it.</summary>
    public static string? Language { get; set; }

    /// <summary>Whether text drawn on this thread of work goes into a PDF.</summary>
    public static bool DrawingPdf
    {
        get => PdfDrawing.Value;
        set => PdfDrawing.Value = value;
    }

    /// <summary>Draws text like <see cref="SKCanvas.DrawText(string, float, float, SKTextAlign, SKFont, SKPaint)"/>, in any writing system.</summary>
    public static void DrawShaped(this SKCanvas canvas, string text, float x, float y, SKTextAlign align, SKFont font, SKPaint paint)
    {
        if (!NeedsShaping(text, font))
        {
            canvas.DrawText(text, x, y, align, font, paint);
            return;
        }

        var layout = LayOut(text, font);
        var left = align switch
        {
            SKTextAlign.Center => x - layout.Width / 2,
            SKTextAlign.Right => x - layout.Width,
            _ => x
        };
        layout.Draw(canvas, left, y, font, paint, DrawingPdf);
    }

    /// <summary>Draws left-aligned text in any writing system.</summary>
    public static void DrawShaped(this SKCanvas canvas, string text, float x, float y, SKFont font, SKPaint paint) =>
        canvas.DrawShaped(text, x, y, SKTextAlign.Left, font, paint);

    /// <summary>The width text takes when drawn with <see cref="DrawShaped(SKCanvas, string, float, float, SKTextAlign, SKFont, SKPaint)"/>.</summary>
    public static float MeasureShaped(this SKFont font, string text) =>
        NeedsShaping(text, font) ? LayOut(text, font).Width : font.MeasureText(text);

    /// <summary>The width text takes when drawn with this paint, in any writing system.</summary>
    public static float MeasureShaped(this SKFont font, string text, SKPaint paint) =>
        NeedsShaping(text, font) ? LayOut(text, font).Width : font.MeasureText(text, paint);

    /// <summary>Cuts text down to fit a width by dropping whole letters from the end of its reading order and adding the ellipsis.</summary>
    public static string TruncateShaped(this SKFont font, string text, float maxWidth, string ellipsis)
    {
        if (string.IsNullOrEmpty(text) || font.MeasureShaped(text) <= maxWidth)
            return text;

        var ellipsisWidth = font.MeasureShaped(ellipsis);
        if (maxWidth <= ellipsisWidth)
            return ellipsis;

        // Cuts fall between whole letters, so a letter is never parted from its accent or vowel sign.
        var cuts = new List<int>();
        for (var i = 0; i < text.Length; i += StringInfo.GetNextTextElementLength(text.AsSpan(i)))
            cuts.Add(i);
        var available = maxWidth - ellipsisWidth;
        int low = 1, high = cuts.Count - 1, best = 0;
        while (low <= high)
        {
            var middle = (low + high) / 2;
            if (font.MeasureShaped(text[..cuts[middle]]) <= available)
            {
                best = cuts[middle];
                low = middle + 1;
            }
            else
            {
                high = middle - 1;
            }
        }
        return best == 0 ? ellipsis : text[..best] + ellipsis;
    }

    /// <summary>Whether text holds letters that join, read right to left or are missing from the font, so it cannot be drawn one letter at a time.</summary>
    internal static bool NeedsShaping(string text, SKFont font)
    {
        var checkFont = false;
        foreach (var c in text)
        {
            if (c < 0x80)
                continue;
            if (!IsDrawnLetterByLetter(c))
                return true;
            checkFont = true;
        }
        return checkFont && !font.ContainsGlyphs(text);
    }

    /// <summary>Lays text out in runs of shaped letters, left to right as drawn.</summary>
    internal static TextLayout LayOut(string text, SKFont font)
    {
        var primary = font.Typeface ?? SKTypeface.Default;
        var key = new LayoutKey(text, FaceKey.Of(primary), font.Size, font.ScaleX, Language);
        if (Layouts.TryGetValue(key, out var cached) && !cached.UsesClosedTypeface)
            return cached;

        var layout = Build(text, primary, font);
        if (Layouts.Count >= LayoutCacheLimit)
            Layouts.Clear();
        Layouts[key] = layout;
        return layout;
    }

    // Latin, Greek, Cyrillic, punctuation, currency signs, symbols and Chinese, Japanese and Korean characters need only a font that has them.
    private static bool IsDrawnLetterByLetter(char c) => c switch
    {
        < '\u0590' => true,
        >= '\u1E00' and < '\u200B' => true,
        >= '\u2010' and < '\u2028' => true,
        >= '\u2030' and < '\u2066' => true,
        >= '\u2070' and < '\uA000' => true,
        >= '\uAC00' and < '\uD800' => true,
        >= '\uF900' and < '\uFB00' => true,
        >= '\uFE30' and < '\uFE70' => true,
        >= '\uFF00' and < '\uFFF0' => true,
        _ => false
    };

    private static TextLayout Build(string text, SKTypeface primary, SKFont font)
    {
        var language = LanguageFor(text);
        var pieces = new List<Piece>();
        foreach (var run in TextRuns.Split(text))
            AddPieces(text, run, primary, language, pieces);

        var order = TextRuns.VisualOrder(pieces.Select(p => p.Level).ToArray());
        var runs = new TextLayout.Run[order.Length];
        var width = 0f;
        for (var i = 0; i < order.Length; i++)
        {
            runs[i] = Shape(text, pieces[order[i]], primary, font);
            width += runs[i].Width;
        }
        return new TextLayout(runs, width);
    }

    // A letter uses the text's own font when it has the letter; spaces, digits and marks stay in the font of the letters before them so a Hindi or Japanese phrase is not broken up.
    private static void AddPieces(string text, TextRun run, SKTypeface primary, string? language, List<Piece> pieces)
    {
        var end = run.Start + run.Length;
        var pieceStart = run.Start;
        SKTypeface? current = null;
        var started = false;
        for (var i = run.Start; i < end;)
        {
            Rune.DecodeFromUtf16(text.AsSpan(i, end - i), out var rune, out var used);
            var codepoint = rune.Value;
            SKTypeface? choice;
            if (started && IsAttached(codepoint))
                choice = current;
            else if (current != null && !Rune.IsLetter(rune) && current.ContainsGlyph(codepoint))
                choice = current;
            else if (primary.ContainsGlyph(codepoint))
                choice = null;
            else if (current != null && current.ContainsGlyph(codepoint))
                choice = current;
            else
                choice = FallbackFor(primary, language, codepoint);

            if (started && !ReferenceEquals(choice, current))
            {
                pieces.Add(new Piece(pieceStart, i - pieceStart, run.Level, current));
                pieceStart = i;
            }
            current = choice;
            started = true;
            i += used;
        }
        if (end > pieceStart)
            pieces.Add(new Piece(pieceStart, end - pieceStart, run.Level, current));
    }

    // Marks, joiners and variation selectors belong with the letter before them, whatever font that letter is in.
    private static bool IsAttached(int codepoint) => CharUnicodeInfo.GetUnicodeCategory(codepoint) is
        UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark or UnicodeCategory.Format;

    private static SKTypeface? FallbackFor(SKTypeface primary, string? language, int codepoint)
    {
        var known = Fallbacks.GetOrAdd((FaceKey.Of(primary), language), _ => []);
        lock (known)
        {
            known.RemoveAll(t => t.Handle == IntPtr.Zero);
            foreach (var typeface in known)
            {
                if (typeface.ContainsGlyph(codepoint))
                    return typeface;
            }

            var found = SKFontManager.Default.MatchCharacter(
                primary.FamilyName, primary.FontWeight, primary.FontWidth, primary.FontSlant,
                language == null ? [] : [language], codepoint);
            if (found == null || !found.ContainsGlyph(codepoint))
                return null;
            known.Add(found);
            return found;
        }
    }

    // Chinese characters are drawn differently in Japan, China and Korea, so kana or hangul beside them, the app's language or the computer's picks the font, and Chinese is the likeliest otherwise.
    private static string? LanguageFor(string text)
    {
        var hasHan = false;
        foreach (var c in text)
        {
            if (c is (>= '\u3040' and <= '\u30FF') or (>= '\u31F0' and <= '\u31FF') or (>= '\uFF66' and <= '\uFF9F'))
                return "ja";
            if (c is (>= '\uAC00' and <= '\uD7AF') or (>= '\u1100' and <= '\u11FF') or (>= '\u3130' and <= '\u318F'))
                return "ko";
            hasHan |= c is (>= '\u3400' and <= '\u9FFF') or (>= '\uF900' and <= '\uFAFF') or (>= '\uD840' and <= '\uD87F');
        }
        if (!hasHan)
            return null;
        if (IsEastAsian(Language))
            return Language;
        foreach (var culture in new[] { CultureInfo.CurrentUICulture, CultureInfo.InstalledUICulture })
        {
            if (IsEastAsian(culture.Name))
                return culture.Name;
        }
        return "zh-Hans";
    }

    private static bool IsEastAsian(string? language) =>
        language != null && (language.StartsWith("zh", StringComparison.OrdinalIgnoreCase)
            || language.StartsWith("ja", StringComparison.OrdinalIgnoreCase)
            || language.StartsWith("ko", StringComparison.OrdinalIgnoreCase));

    private static TextLayout.Run Shape(string text, Piece piece, SKTypeface primary, SKFont font)
    {
        var typeface = piece.Typeface ?? primary;
        using var buffer = new Buffer();
        buffer.AddUtf16(text, piece.Start, piece.Length);
        buffer.Direction = (piece.Level & 1) == 1 ? Direction.RightToLeft : Direction.LeftToRight;
        buffer.GuessSegmentProperties();

        SKShaper.Result shaped;
        lock (ShapeLock)
        {
            var key = FaceKey.Of(typeface);
            if (!Shapers.TryGetValue(key, out var shaper))
                Shapers[key] = shaper = new SKShaper(typeface);
            shaped = shaper.Shape(buffer, 0, 0, font);
        }

        var glyphs = Array.ConvertAll(shaped.Codepoints, glyph => (ushort)glyph);
        // A PDF reader copies and searches the letters behind each group of glyphs, which joined Arabic and Hindi glyphs do not show on their own.
        var letters = text.Substring(piece.Start, piece.Length);
        var clusters = new uint[shaped.Clusters.Length];
        for (var i = 0; i < clusters.Length; i++)
            clusters[i] = (uint)Encoding.UTF8.GetByteCount(letters.AsSpan(0, Math.Clamp((int)shaped.Clusters[i] - piece.Start, 0, piece.Length)));
        return new TextLayout.Run(piece.Typeface, glyphs, shaped.Points, shaped.Width, Encoding.UTF8.GetBytes(letters), clusters);
    }

    // Skia copies a font file whole into a PDF, and a file holding several fonts, as Windows ships its Indian and East Asian fonts, is one PDF readers misread.
    internal static bool IsInCollection(SKTypeface typeface) => CollectionFaces.GetOrAdd(FaceKey.Of(typeface), key =>
    {
        using var stream = typeface.OpenStream(out _);
        var tag = new byte[4];
        return stream != null && stream.Read(tag, tag.Length) == tag.Length && tag is [(byte)'t', (byte)'t', (byte)'c', (byte)'f'];
    });

    private readonly record struct Piece(int Start, int Length, int Level, SKTypeface? Typeface);

    private readonly record struct LayoutKey(string Text, FaceKey Face, float Size, float ScaleX, string? Language);

    // The glyph count tells apart two files of one family and style, such as a real italic and a regular face the system slants.
    private readonly record struct FaceKey(string Family, int Weight, int Width, SKFontStyleSlant Slant, int GlyphCount)
    {
        public static FaceKey Of(SKTypeface typeface) =>
            new(typeface.FamilyName, typeface.FontWeight, typeface.FontWidth, typeface.FontSlant, typeface.GlyphCount);
    }
}

/// <summary>Shaped text, as runs of glyphs in the order they are drawn from left to right.</summary>
internal sealed class TextLayout(TextLayout.Run[] runs, float width)
{
    /// <param name="Typeface">The font the run is drawn in, or null for the font the text was laid out with.</param>
    /// <param name="Clusters">For each glyph, where its letters start in <paramref name="Text"/>, in bytes.</param>
    internal sealed record Run(SKTypeface? Typeface, ushort[] Glyphs, SKPoint[] Positions, float Width, byte[] Text, uint[] Clusters);

    public Run[] Runs { get; } = runs;

    public float Width { get; } = width;

    /// <summary>How many letters no installed font could draw, which show as empty boxes.</summary>
    public int MissingGlyphs => Runs.Sum(r => r.Glyphs.Count(g => g == 0));

    /// <summary>Whether a fallback font has been closed since the layout was made, so its glyphs can no longer be drawn.</summary>
    public bool UsesClosedTypeface => Runs.Any(r => r.Typeface is { Handle: 0 });

    /// <summary>Draws the runs with their left edge at x and their baseline at y.</summary>
    public void Draw(SKCanvas canvas, float x, float y, SKFont font, SKPaint paint, bool intoPdf)
    {
        using var builder = new SKTextBlobBuilder();
        var hasText = false;
        var offset = 0f;
        foreach (var run in Runs)
        {
            if (run.Glyphs.Length > 0)
            {
                // Shaped letters sit at fractional positions, so the font keeps them there instead of rounding each to a whole pixel.
                using var runFont = new SKFont(run.Typeface ?? font.Typeface, font.Size, font.ScaleX, font.SkewX)
                {
                    Edging = font.Edging,
                    Hinting = font.Hinting,
                    Embolden = font.Embolden,
                    Subpixel = true
                };
                var positions = new SKPoint[run.Positions.Length];
                for (var i = 0; i < positions.Length; i++)
                    positions[i] = new SKPoint(run.Positions[i].X + offset, run.Positions[i].Y);

                if (intoPdf && run.Typeface != null && ShapedText.IsInCollection(run.Typeface))
                {
                    using var outline = new SKPath();
                    for (var i = 0; i < run.Glyphs.Length; i++)
                    {
                        using var glyph = runFont.GetGlyphPath(run.Glyphs[i]);
                        if (glyph != null)
                            outline.AddPath(glyph, x + positions[i].X, y + positions[i].Y);
                    }
                    canvas.DrawPath(outline, paint);
                }
                else
                {
                    var buffer = builder.AllocatePositionedTextRun(runFont, run.Glyphs.Length, run.Text.Length);
                    buffer.SetGlyphs(run.Glyphs);
                    buffer.SetPositions(positions);
                    buffer.SetText(run.Text);
                    buffer.SetClusters(run.Clusters);
                    hasText = true;
                }
            }
            offset += run.Width;
        }

        if (!hasText)
            return;
        using var blob = builder.Build();
        if (blob != null)
            canvas.DrawText(blob, x, y, paint);
    }
}
