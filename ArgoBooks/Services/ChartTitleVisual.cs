using System.Text;
using LiveChartsCore.Drawing;
using LiveChartsCore.SkiaSharpView.Drawing;
using LiveChartsCore.SkiaSharpView.Drawing.Geometries;
using LiveChartsCore.SkiaSharpView.Painting;
using LiveChartsCore.VisualElements;
using SkiaSharp;
using SkiaSharp.HarfBuzz;

namespace ArgoBooks.Services;

/// <summary>A chart title, drawn by <see cref="ChartTitleGeometry"/>.</summary>
public class ChartTitleVisual : BaseLabelVisual<ChartTitleGeometry>;

/// <summary>Lays out and draws a chart title the way LiveCharts draws a label, shaping the text with the title's own font.</summary>
public class ChartTitleGeometry : LabelGeometry
{
    // LiveCharts keeps one shaper per font family, so a semibold title gets the regular font's letter numbers and shows ₹, ₺, Arabic and Hebrew as other letters.
    private static readonly Dictionary<(string Family, int Weight, int Width, SKFontStyleSlant Slant), SKShaper> Shapers = [];
    private static readonly Lock ShapersLock = new();

    private TitleLayout? _layout;
    private (string Text, float Size, Padding Padding, float MaxWidth, SKTypeface Typeface) _layoutKey;

    public override LvcSize Measure() => GetLayout().Size.GetRotatedSize(RotateTransform);

    public override void Draw(SkiaSharpDrawingContext context)
    {
        var layout = GetLayout();
        var left = X + AlignOffset(HorizontalAlign, layout.Size.Width);
        var top = Y + AlignOffset(VerticalAlign, layout.Size.Height);
        foreach (var run in layout.Runs)
            context.Canvas.DrawText(run.Blob, (int)(left + run.X), (int)(top + run.Y), context.ActiveSkiaPaint);
    }

    private TitleLayout GetLayout()
    {
        var typeface = (Paint as SkiaPaint)?.SKTypeface ?? SKTypeface.Default;
        var key = (Text, TextSize, Padding, MaxWidth, typeface);
        if (_layout != null && _layoutKey == key)
            return _layout;

        _layout?.Dispose();
        _layout = TitleLayout.Create(Text, typeface, TextSize, Padding, MaxWidth);
        _layoutKey = key;
        return _layout;
    }

    private static float AlignOffset(Align align, float size) => align switch
    {
        Align.Middle => -size / 2,
        Align.End => -size,
        _ => 0
    };

    private static SKShaper ShaperFor(SKTypeface typeface)
    {
        var key = (typeface.FamilyName, typeface.FontWeight, typeface.FontWidth, typeface.FontSlant);
        if (!Shapers.TryGetValue(key, out var shaper))
            Shapers[key] = shaper = new SKShaper(typeface);
        return shaper;
    }

    private sealed class TitleLayout : IDisposable
    {
        private TitleLayout(List<(SKTextBlob Blob, float X, float Y)> runs, LvcSize size)
        {
            Runs = runs;
            Size = size;
        }

        public List<(SKTextBlob Blob, float X, float Y)> Runs { get; }

        public LvcSize Size { get; }

        public static TitleLayout Create(string text, SKTypeface typeface, float textSize, Padding padding, float maxWidth)
        {
            var (tokens, isRightToLeft, fallback) = Tokenize(text, typeface);
            typeface = fallback ?? typeface;
            using var font = new SKFont(typeface, textSize) { Edging = SKFontEdging.SubpixelAntialias, Hinting = SKFontHinting.Normal };
#pragma warning disable CS0618 // The shaper reads the text size from the paint.
            using var shapingPaint = new SKPaint { Typeface = typeface, TextSize = textSize };
#pragma warning restore CS0618
            var metrics = font.Metrics;
            var lineHeight = metrics.Descent - metrics.Ascent + metrics.Leading;
            var lineLimit = maxWidth - padding.Left - padding.Right;

            var placed = new List<(SKTextBlob Blob, float X, float Y, int Line)>();
            var lineWidths = new List<float>();
            float x = 0, y = 0, widest = 0;
            foreach (var token in isRightToLeft ? Enumerable.Reverse(tokens) : tokens)
            {
                if (token == "\n")
                {
                    lineWidths.Add(x);
                    (x, y) = (0, y + lineHeight);
                    continue;
                }

                SKShaper.Result shaped;
                lock (ShapersLock)
                    shaped = ShaperFor(typeface).Shape(token, shapingPaint);
                if (BuildBlob(font, shaped) is not { } blob)
                    continue;
                if (x > 0 && x + shaped.Width > lineLimit)
                {
                    lineWidths.Add(x);
                    (x, y) = (0, y + lineHeight);
                }

                placed.Add((blob, x + padding.Left, y + padding.Top - metrics.Ascent, lineWidths.Count));
                x += shaped.Width;
                widest = Math.Max(widest, x);
            }
            lineWidths.Add(x);

            // Right-to-left lines sit against the right edge, as LiveCharts places them.
            var runs = placed
                .Select(p => (p.Blob, isRightToLeft ? p.X + widest - lineWidths[p.Line] : p.X, p.Y))
                .ToList();
            return new TitleLayout(runs, new LvcSize(widest + padding.Left + padding.Right, y + lineHeight + padding.Top + padding.Bottom));
        }

        public void Dispose()
        {
            foreach (var run in Runs)
                run.Blob.Dispose();
        }

        private static (List<string> Tokens, bool IsRightToLeft, SKTypeface? Fallback) Tokenize(string text, SKTypeface typeface)
        {
            var tokens = new List<string>();
            var current = new StringBuilder();
            var isRightToLeft = false;
            SKTypeface? fallback = null;
            foreach (var rune in text.EnumerateRunes())
            {
                if (rune.Value == '\r')
                    continue;
                if (rune.Value == '\n')
                {
                    if (current.Length > 0)
                        tokens.Add(current.ToString());
                    current.Clear();
                    tokens.Add("\n");
                    continue;
                }

                current.Append(rune.ToString());
                isRightToLeft |= IsRightToLeft(rune.Value);
                if (fallback == null && !typeface.ContainsGlyph(rune.Value))
                    fallback = SKFontManager.Default.MatchCharacter(rune.Value);
                if (Rune.IsWhiteSpace(rune))
                {
                    tokens.Add(current.ToString());
                    current.Clear();
                }
            }
            if (current.Length > 0)
                tokens.Add(current.ToString());
            return (tokens, isRightToLeft, fallback);
        }

        private static bool IsRightToLeft(int codepoint) => codepoint is
            >= 0x0590 and <= 0x085F or >= 0x08A0 and <= 0x08FF or 0x200F or 0x202B or 0x202E
            or >= 0xFB1D and <= 0xFDFF or >= 0xFE70 and <= 0xFEFC or >= 0x10E60 and <= 0x10E7F;

        private static SKTextBlob? BuildBlob(SKFont font, SKShaper.Result shaped)
        {
            if (shaped.Codepoints.Length == 0)
                return null;
            var glyphs = Array.ConvertAll(shaped.Codepoints, codepoint => (ushort)codepoint);
            using var builder = new SKTextBlobBuilder();
            var run = builder.AllocatePositionedRun(font, glyphs.Length);
            run.SetGlyphs(glyphs);
            run.SetPositions(shaped.Points);
            return builder.Build();
        }
    }
}
