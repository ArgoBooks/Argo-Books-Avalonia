using SkiaSharp;

namespace ArgoBooks.Mobile.UI.Features.Capture.Screens;

/// <summary>Draws receipt pictures that match the sample books, so screen renders show real-looking scans with the right dates and totals.</summary>
internal static class SampleReceipts
{
    private static readonly string Folder = Path.Combine(Path.GetTempPath(), "argo-capture-screens");

    public static string Bistro => Draw("bistro", new Spec(
        ["HARBOURFRONT BISTRO", "212 Queens Quay W", "Toronto ON M5J 2Y3", "HST # 81442 7719 RT0001"],
        "12/21/2026  12:48", "Table 7   Server: Dana   Chk 4471",
        [("2  Lunch special", "37.00"), ("2  Sparkling water", "7.90")],
        "44.90", [("HST 13%", "5.84")], "50.74",
        ["VISA ************4421", "APPROVED  AUTH 08812", "", "Thank you!"]));

    public static string Hardware => Draw("hardware", new Spec(
        ["KINGSWAY HARDWARE", "1880 Kingsway", "Vancouver BC"],
        "12/1?/2026  16:05", "Store 12  Reg 3  Trans 50217",
        [("Deck screws 2in", "24.97"), ("Exterior stain 3.7L", "64.99"), ("Brush set", "18.49"), ("Drop cloth", "21.99")],
        "130.44", [("GST 5%", "6.52"), ("PST 7%", "9.13")], "146.09",
        ["DEBIT ************0187", "", "RETURNS WITHIN 30 DAYS"]), faint: true);

    public static string Northline => Draw("northline", new Spec(
        ["NORTHLINE IT SERVICES", "Managed IT support", "Ottawa ON"],
        "11/19/2026", "Invoice NL-20261119",
        [("Monthly support plan", "300.00")],
        "300.00", [("HST 13%", "39.00")], "339.00",
        ["Paid by credit card", "Thank you for your business"]));

    public static string ComputeHub => Draw("computehub", new Spec(
        ["COMPUTEHUB DISTRIBUTORS", "45 Industrial Pkwy", "Markham ON"],
        "12/17/2026", "Order CH-88213",
        [("USB-C dock", "131.86")],
        "131.86", [("HST 13%", "17.14")], "149.00",
        ["MASTERCARD ****2290"]));

    public static string Coffee => Draw("coffee", new Spec(
        ["UNION STATION COFFEE", "65 Front St W", "Toronto ON"],
        "12/22/2026  08:12", "Order 211",
        [("Latte large", "5.65"), ("Croissant", "3.95")],
        "9.60", [("HST 13%", "1.25")], "10.85",
        ["DEBIT ****0187"]));

    public static string Fuel => Draw("fuel", new Spec(
        ["PETRO STATION 0457", "Hwy 401 Eastbound", "Mississauga ON"],
        "12/20/2026  17:31", "Pump 6",
        [("Regular 41.207 L", "62.22")],
        "55.06", [("HST 13%", "7.16")], "62.22",
        ["VISA ****4421"]));

    private sealed record Spec(string[] Header, string Date, string Meta, (string Text, string Amount)[] Lines, string Subtotal,
        (string Name, string Amount)[] Taxes, string Total, string[] Footer);

    private static string Draw(string name, Spec spec, bool faint = false)
    {
        Directory.CreateDirectory(Folder);
        var path = Path.Combine(Folder, name + (faint ? "-faint" : string.Empty) + ".jpg");
        if (File.Exists(path))
            return path;

        const int width = 1100;
        const int height = 3000;
        using var surface = SKSurface.Create(new SKImageInfo(width, height));
        var canvas = surface.Canvas;
        canvas.Clear(new SKColor(0xFA, 0xF8, 0xF2));

        var ink = faint ? new SKColor(0x9C, 0x98, 0x92) : new SKColor(0x2B, 0x2A, 0x28);
        using var typeface = SKTypeface.FromFamilyName("Consolas") ?? SKTypeface.Default;
        using var bold = SKTypeface.FromFamilyName("Consolas", SKFontStyle.Bold) ?? typeface;
        using var font = new SKFont(typeface, 38);
        using var big = new SKFont(bold, 50);
        using var paint = new SKPaint { Color = ink, IsAntialias = true };
        if (faint)
            paint.MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, 1.4f);

        var y = 130f;
        const float left = 90, right = width - 90;
        void Center(string text, SKFont f)
        {
            canvas.DrawText(text, width / 2f, y, SKTextAlign.Center, f, paint);
            y += f.Size + 22;
        }
        void Pair(string text, string amount, SKFont f)
        {
            canvas.DrawText(text, left, y, SKTextAlign.Left, f, paint);
            canvas.DrawText(amount, right, y, SKTextAlign.Right, f, paint);
            y += f.Size + 24;
        }
        void Rule()
        {
            using var dash = new SKPaint { Color = ink, StrokeWidth = 3, PathEffect = SKPathEffect.CreateDash([14, 10], 0), IsAntialias = true };
            canvas.DrawLine(left, y - 16, right, y - 16, dash);
            y += 28;
        }

        Center(spec.Header[0], big);
        foreach (var line in spec.Header.Skip(1))
            Center(line, font);
        y += 20;
        Pair(spec.Date, string.Empty, font);
        Pair(spec.Meta, string.Empty, font);
        Rule();
        foreach (var (text, amount) in spec.Lines)
            Pair(text, amount, font);
        Rule();
        Pair("SUBTOTAL", spec.Subtotal, font);
        foreach (var (taxName, amount) in spec.Taxes)
            Pair(taxName, amount, font);
        Pair("TOTAL", spec.Total, big);
        Rule();
        foreach (var line in spec.Footer)
            Center(line, font);

        using var image = surface.Snapshot(new SKRectI(0, 0, width, (int)y + 80));
        using var data = image.Encode(SKEncodedImageFormat.Jpeg, 88);
        var temp = path + ".tmp";
        using (var stream = File.Create(temp))
            data.SaveTo(stream);
        File.Move(temp, path, overwrite: true);
        return path;
    }
}
