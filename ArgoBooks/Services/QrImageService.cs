using ArgoBooks.Core.Services;
using Avalonia.Media.Imaging;

namespace ArgoBooks.Services;

public class QrImageService
{
    public byte[] RenderPng(string payload) => QrCodes.Png(payload);

    public Bitmap RenderBitmap(string payload)
    {
        return new Bitmap(new MemoryStream(RenderPng(payload)));
    }
}
