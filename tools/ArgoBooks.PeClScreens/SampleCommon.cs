using ArgoBooks.Core.Data;
using SkiaSharp;
using ZXing;
using ZXing.PDF417;
using ZXing.PDF417.Internal;

namespace ArgoBooks.PeClScreens;

/// <summary>What both sample businesses need: an empty company to fill, and the timbre's PDF417 picture.</summary>
internal static class SampleCommon
{
    public static void Clear(CompanyData data)
    {
        data.Customers.Clear();
        data.Suppliers.Clear();
        data.Products.Clear();
        data.Invoices.Clear();
        data.Revenues.Clear();
        data.Expenses.Clear();
        data.Payments.Clear();
        data.Quotes.Clear();
        data.RecurringInvoices.Clear();
        data.RecurringTransactions.Clear();
        data.Receipts.Clear();
        data.Returns.Clear();
        data.LostDamaged.Clear();
        data.BankImportSessions.Clear();
        data.Employees.Clear();
        data.PayRuns.Clear();
        data.Rentals.Clear();
        data.RentalInventory.Clear();
        data.Inventory.Clear();
        data.StockAdjustments.Clear();
        data.StockTransfers.Clear();
        data.PurchaseOrders.Clear();
        data.Loans.Clear();
        data.LoanEntries.Clear();
        data.OwnerMoney.Clear();
        data.Assets.Clear();
        data.Trips.Clear();
        data.Cars.Clear();
        data.CorrectionNotes = [];
        data.EInvoiceOutbox = [];
        data.IncomingEInvoices = [];
    }

    /// <summary>The timbre electrónico as SimpleAPI returns it: the TED drawn as PDF417 at the SII's error correction level 5, black on white.</summary>
    public static byte[] Pdf417(string ted)
    {
        var hints = new Dictionary<EncodeHintType, object>
        {
            [EncodeHintType.ERROR_CORRECTION] = PDF417ErrorCorrectionLevel.L5,
            [EncodeHintType.PDF417_COMPACTION] = Compaction.BYTE,
            [EncodeHintType.CHARACTER_SET] = "ISO-8859-1",
            [EncodeHintType.MARGIN] = 0,
            // Fewer, taller columns give the timbre the shape of the SII's examples, about two and a half times as wide as it is tall.
            [EncodeHintType.PDF417_DIMENSIONS] = new Dimensions(15, 18, 3, 90)
        };
        var matrix = new PDF417Writer().encode(ted, BarcodeFormat.PDF_417, 0, 0, hints);
        const int scale = 3;
        const int quiet = 6;
        using var bitmap = new SKBitmap(matrix.Width * scale + quiet * 2, matrix.Height * scale + quiet * 2);
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(SKColors.White);
            using var black = new SKPaint { Color = SKColors.Black, IsAntialias = false };
            for (var y = 0; y < matrix.Height; y++)
                for (var x = 0; x < matrix.Width; x++)
                    if (matrix[x, y])
                        canvas.DrawRect(quiet + x * scale, quiet + y * scale, scale, scale, black);
        }
        using var image = SKImage.FromBitmap(bitmap);
        using var png = image.Encode(SKEncodedImageFormat.Png, 100);
        return png.ToArray();
    }
}
