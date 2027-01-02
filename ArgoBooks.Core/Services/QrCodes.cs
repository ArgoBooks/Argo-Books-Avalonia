using QRCoder;

namespace ArgoBooks.Core.Services;

/// <summary>Draws QR codes as PNG images, for the phone pairing window and for the UPI code an invoice prints.</summary>
public static class QrCodes
{
    /// <param name="level">How much of the code can be damaged and still read; Peru's SUNAT asks for Q.</param>
    public static byte[] Png(string payload, int pixelsPerModule = 10, QRCodeGenerator.ECCLevel level = QRCodeGenerator.ECCLevel.M)
    {
        using var generator = new QRCodeGenerator();
        using var data = generator.CreateQrCode(payload, level);
        return new PngByteQRCode(data).GetGraphic(pixelsPerModule);
    }
}
