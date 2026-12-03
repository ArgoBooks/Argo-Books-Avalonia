using ArgoBooks.Core.Data;
using SkiaSharp;

namespace ArgoBooks.Core.Services;

/// <summary>
/// Draws a shop receipt as a PNG, for the sample company's receipts and the sample receipt scan.
/// </summary>
public static class ReceiptImage
{
    /// <summary>What a receipt prints. Amounts lists the lines between the items and the total, such as the subtotal and the tax.</summary>
    public sealed record Content(
        string Shop,
        string AddressLine,
        string CityLine,
        DateTime Date,
        string Time,
        IReadOnlyList<(string Name, decimal Price)> Items,
        IReadOnlyList<(string Label, decimal Amount)> Amounts,
        decimal Total,
        string? Footnote = null);

    /// <summary>The receipt as a PNG, or null when it could not be drawn.</summary>
    public static byte[]? TryDraw(Content content)
    {
        try
        {
            const int width = 720;
            const int margin = 56;
            const float lineGap = 42f;

            var height = (int)(560 + (content.Items.Count + content.Amounts.Count) * lineGap + (content.Footnote == null ? 0 : lineGap));

            using var surface = SKSurface.Create(new SKImageInfo(width, height));
            var canvas = surface.Canvas;
            canvas.Clear(SKColors.White);

            using var ink = new SKPaint { Color = new SKColor(0x22, 0x22, 0x22), IsAntialias = true };
            using var rule = new SKPaint
            {
                Color = new SKColor(0xBB, 0xBB, 0xBB),
                IsAntialias = true,
                StrokeWidth = 2,
                Style = SKPaintStyle.Stroke
            };

            using var headerFont = new SKFont(PlatformTypefaces.Resolve("Arial", SKFontStyle.Bold), 42f);
            using var bodyFont = new SKFont(PlatformTypefaces.Resolve("Arial", SKFontStyle.Normal), 26f);
            using var totalFont = new SKFont(PlatformTypefaces.Resolve("Arial", SKFontStyle.Bold), 34f);

            var mid = width / 2f;
            const float left = margin;
            const float right = width - margin;
            var y = margin + 42f;

            canvas.DrawText(Fit(content.Shop.ToUpperInvariant(), headerFont, right - left), mid, y, SKTextAlign.Center, headerFont, ink);
            y += lineGap;
            canvas.DrawText(content.AddressLine, mid, y, SKTextAlign.Center, bodyFont, ink);
            y += lineGap * 0.8f;
            canvas.DrawText(content.CityLine, mid, y, SKTextAlign.Center, bodyFont, ink);
            y += lineGap * 0.9f;

            canvas.DrawLine(left, y, right, y, rule);
            y += lineGap;

            canvas.DrawText(content.Date.ToString(DateFormats.Short), left, y, SKTextAlign.Left, bodyFont, ink);
            canvas.DrawText(content.Time, right, y, SKTextAlign.Right, bodyFont, ink);
            y += lineGap * 0.5f;
            canvas.DrawLine(left, y, right, y, rule);
            y += lineGap;

            foreach (var (name, price) in content.Items)
            {
                var amount = price.ToString("#,##0.00");
                canvas.DrawText(Fit(name, bodyFont, right - left - bodyFont.MeasureText(amount) - 24f), left, y, SKTextAlign.Left, bodyFont, ink);
                canvas.DrawText(amount, right, y, SKTextAlign.Right, bodyFont, ink);
                y += lineGap;
            }

            canvas.DrawLine(left, y - lineGap * 0.55f, right, y - lineGap * 0.55f, rule);

            foreach (var (label, amount) in content.Amounts)
            {
                canvas.DrawText(label, left, y, SKTextAlign.Left, bodyFont, ink);
                canvas.DrawText(amount.ToString("#,##0.00"), right, y, SKTextAlign.Right, bodyFont, ink);
                y += lineGap * 0.9f;
            }

            canvas.DrawLine(left, y, right, y, rule);
            y += lineGap;

            canvas.DrawText("TOTAL", left, y, SKTextAlign.Left, totalFont, ink);
            canvas.DrawText($"${content.Total:#,##0.00}", right, y, SKTextAlign.Right, totalFont, ink);
            y += lineGap * 1.3f;

            if (content.Footnote != null)
            {
                canvas.DrawText(content.Footnote, mid, y, SKTextAlign.Center, bodyFont, ink);
                y += lineGap;
            }

            canvas.DrawText("Thank you for your business", mid, y, SKTextAlign.Center, bodyFont, ink);

            using var image = surface.Snapshot(new SKRectI(0, 0, width, Math.Min(height, (int)(y + margin))));
            using var encoded = image.Encode(SKEncodedImageFormat.Png, 100);
            return encoded?.ToArray();
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Shortens text with an ellipsis until it fits the width.</summary>
    private static string Fit(string text, SKFont font, float width)
    {
        if (font.MeasureText(text) <= width)
            return text;
        while (text.Length > 1 && font.MeasureText(text + "…") > width)
            text = text[..^1];
        return text.TrimEnd() + "…";
    }
}
