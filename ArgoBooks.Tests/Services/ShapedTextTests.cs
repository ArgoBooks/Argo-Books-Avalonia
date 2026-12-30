using System.Globalization;
using ArgoBooks.Core.Services;
using SkiaSharp;
using Xunit;

namespace ArgoBooks.Tests.Services;

/// <summary>How report text in any writing system is cut into runs, given fonts, shaped and drawn.</summary>
public class ShapedTextTests
{
    private static SKFont NewFont() => new(PlatformTypefaces.Default, 24);

    private static string[] Pieces(string text, IReadOnlyList<TextRun> runs) =>
        runs.Select(r => text.Substring(r.Start, r.Length)).ToArray();

    [Fact]
    public void ArabicSentence_ReadsRightToLeft_WithTheCodeAndDateLeftToRight()
    {
        const string text = "فاتورة INV-2026-0042 بتاريخ 15/03/2026";

        var runs = TextRuns.Split(text);

        Assert.True(TextRuns.StartsRightToLeft(text));
        Assert.Equal(new[] { "فاتورة ", "INV-2026-0042", " بتاريخ ", "15/03/2026" }, Pieces(text, runs));
        Assert.Equal(new[] { 1, 2, 1, 2 }, runs.Select(r => r.Level));
        Assert.Equal(new[] { 3, 2, 1, 0 }, TextRuns.VisualOrder(runs));
    }

    [Fact]
    public void EnglishSentence_KeepsAHebrewNameReadingRightToLeft()
    {
        const string text = "Customer דוד כהן paid $750.00";

        var runs = TextRuns.Split(text);

        Assert.False(TextRuns.StartsRightToLeft(text));
        Assert.Equal(new[] { "Customer ", "דוד כהן", " paid $750.00" }, Pieces(text, runs));
        Assert.Equal(new[] { 0, 1, 0 }, runs.Select(r => r.Level));
        Assert.Equal(TextScript.Hebrew, runs[1].Script);
    }

    [Fact]
    public void EachWritingSystem_GetsItsOwnRun()
    {
        const string text = "राजेश 山田 สมชาย রাজেশ";

        var runs = TextRuns.Split(text);

        Assert.Equal(new[] { TextScript.Devanagari, TextScript.Cjk, TextScript.Thai, TextScript.Bengali }, runs.Select(r => r.Script));
        Assert.Equal(text, string.Concat(Pieces(text, runs)));
        Assert.All(runs, r => Assert.Equal(0, r.Level));
    }

    [Theory]
    [InlineData("क्षत्रिय", TextScript.Devanagari)]
    [InlineData("भारत 2026", TextScript.Devanagari)]
    [InlineData("প্রতিবেদন", TextScript.Bengali)]
    [InlineData("ประเทศไทย", TextScript.Thai)]
    [InlineData("株式会社サクラ商事", TextScript.Cjk)]
    public void AWordWithItsSignsAndDigits_StaysInOneRun(string text, TextScript script)
    {
        var run = Assert.Single(TextRuns.Split(text));

        Assert.Equal(script, run.Script);
        Assert.Equal(text.Length, run.Length);
    }

    [Theory]
    [InlineData(new[] { 0, 1, 1, 0 }, new[] { 0, 2, 1, 3 })]
    [InlineData(new[] { 1, 2, 1 }, new[] { 2, 1, 0 })]
    [InlineData(new[] { 0, 1, 2, 1, 0 }, new[] { 0, 3, 2, 1, 4 })]
    public void VisualOrder_ReversesEachRightToLeftStretch(int[] levels, int[] expected)
    {
        Assert.Equal(expected, TextRuns.VisualOrder(levels));
    }

    [Theory]
    [InlineData("Total Revenue: $2,250.00")]
    [InlineData("Émile Côté – Shop 24/7")]
    public void LatinText_TakesSkiasOwnPath(string text)
    {
        using var font = NewFont();

        Assert.False(ShapedText.NeedsShaping(text, font));
        Assert.Equal(font.MeasureText(text), font.MeasureShaped(text));
    }

    [Theory]
    [InlineData("مرحبا")]
    [InlineData("שלום")]
    [InlineData("नमस्ते")]
    [InlineData("สวัสดี")]
    public void JoiningAndRightToLeftText_IsShaped(string text)
    {
        using var font = NewFont();

        Assert.True(ShapedText.NeedsShaping(text, font));
    }

    [Fact]
    public void ChineseText_IsShapedOnlyWhenTheFontLacksIt()
    {
        using var font = NewFont();

        Assert.Equal(!font.ContainsGlyphs("山田太郎"), ShapedText.NeedsShaping("山田太郎", font));
    }

    [Fact]
    public void ArabicWord_JoinsItsLetters_WithNoneMissing()
    {
        if (SKFontManager.Default.MatchCharacter('ب') == null)
            return;
        using var font = NewFont();
        const string text = "مرحبا";

        var layout = ShapedText.LayOut(text, font);

        Assert.True(layout.Width > 0);
        Assert.Equal(0, layout.MissingGlyphs);
        var shaped = layout.Runs.SelectMany(r => r.Glyphs).Reverse().ToArray();
        using var unshaped = new SKFont(layout.Runs[0].Typeface ?? font.Typeface, font.Size);
        Assert.NotEqual(unshaped.GetGlyphs(text), shaped);
    }

    [Fact]
    public void HindiWord_FormsConjuncts_WithNoneMissing()
    {
        if (SKFontManager.Default.MatchCharacter('क') == null)
            return;
        using var font = NewFont();
        const string text = "क्षत्रिय";

        var layout = ShapedText.LayOut(text, font);

        Assert.True(layout.Width > 0);
        Assert.Equal(0, layout.MissingGlyphs);
        Assert.True(layout.Runs.Sum(r => r.Glyphs.Length) < text.Length);
    }

    [Fact]
    public void TruncatedText_KeepsWholeLetters_AndFitsWithTheEllipsis()
    {
        using var font = NewFont();
        const string text = "क्षत्रिय हस्तशिल्प प्राइवेट लिमिटेड";
        var maxWidth = font.MeasureShaped(text) / 2;

        var truncated = font.TruncateShaped(text, maxWidth, "...");

        Assert.EndsWith("...", truncated);
        var kept = truncated[..^3];
        Assert.StartsWith(kept, text);
        var letterStarts = new List<int>();
        var letters = StringInfo.GetTextElementEnumerator(text);
        while (letters.MoveNext())
            letterStarts.Add(letters.ElementIndex);
        Assert.Contains(kept.Length, letterStarts);
        Assert.True(font.MeasureShaped(truncated) <= maxWidth);
    }

    [Fact]
    public void EnglishText_DrawsExactlyAsSkiaDoes()
    {
        using var font = NewFont();
        using var paint = new SKPaint { Color = SKColors.Black, IsAntialias = true };
        using var expected = new SKBitmap(400, 60);
        using var actual = new SKBitmap(400, 60);

        using (var canvas = new SKCanvas(expected))
        {
            canvas.Clear(SKColors.White);
            canvas.DrawText("Annual Sales Report 2026", 200, 40, SKTextAlign.Center, font, paint);
        }
        using (var canvas = new SKCanvas(actual))
        {
            canvas.Clear(SKColors.White);
            canvas.DrawShaped("Annual Sales Report 2026", 200, 40, SKTextAlign.Center, font, paint);
        }

        Assert.Equal(expected.Bytes, actual.Bytes);
    }

    // Skia would copy the whole font collection into the file, which for Japanese is over ten megabytes.
    [Fact]
    public void PdfWithJapaneseText_StaysSmall()
    {
        var japanese = SKFontManager.Default.MatchCharacter("Segoe UI", SKFontStyleWeight.Normal, SKFontStyleWidth.Normal, SKFontStyleSlant.Upright, ["ja"], 'サ');
        if (japanese == null || !ShapedText.IsInCollection(japanese))
            return;
        using var stream = new MemoryStream();

        using (var document = SKDocument.CreatePdf(stream))
        {
            using var canvas = document.BeginPage(600, 200);
            using var font = NewFont();
            using var paint = new SKPaint { Color = SKColors.Black };
            ShapedText.DrawingPdf = true;
            try
            {
                canvas.DrawShaped("株式会社サクラ商事 年間売上レポート", 20, 100, font, paint);
            }
            finally
            {
                ShapedText.DrawingPdf = false;
            }
            document.EndPage();
            document.Close();
        }

        Assert.InRange(stream.Length, 1, 2_000_000);
    }
}
