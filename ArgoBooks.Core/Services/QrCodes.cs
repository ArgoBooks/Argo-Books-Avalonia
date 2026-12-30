using QRCoder;

namespace ArgoBooks.Core.Services;

/// <summary>Draws QR codes as PNG images, for the phone pairing window and for the UPI code an invoice prints.</summary>
public static class QrCodes
{
    public static byte[] Png(string payload, int pixelsPerModule = 10)
    {
        using var generator = new QRCodeGenerator();
        using var data = generator.CreateQrCode(payload, QRCodeGenerator.ECCLevel.M);
        return new PngByteQRCode(data).GetGraphic(pixelsPerModule);
    }
}
