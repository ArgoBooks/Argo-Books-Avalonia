using System.Text;
using ArgoBooks.Mobile.UI.Platform;
using Xunit;

namespace ArgoBooks.Mobile.Tests.Platform;

public sealed class IncomingFileRulesTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "argo-incoming-" + Guid.NewGuid().ToString("N"));

    public IncomingFileRulesTests() => Directory.CreateDirectory(_folder);

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private string Temp(byte[] bytes)
    {
        var path = Path.Combine(_folder, ".incoming-" + Guid.NewGuid().ToString("N"));
        File.WriteAllBytes(path, bytes);
        return path;
    }

    private static bool NoConverter(string source, string target) => throw new InvalidOperationException("Only HEIC needs converting.");

    [Fact]
    public void A_pdf_is_kept_under_its_own_name_whatever_extension_it_came_with()
    {
        var file = IncomingFileRules.Keep(Temp(Encoding.ASCII.GetBytes("%PDF-1.7 body")), _folder, 1, "Hydro bill.jpg", NoConverter);

        Assert.NotNull(file);
        Assert.Equal("Hydro bill.pdf", file.FileName);
        Assert.Equal("application/pdf", file.MimeType);
        Assert.True(File.Exists(file.Path));
    }

    [Fact]
    public void Something_that_is_not_a_photo_or_pdf_is_deleted()
    {
        var temp = Temp(Encoding.ASCII.GetBytes("MZ this is a program"));

        Assert.Null(IncomingFileRules.Keep(temp, _folder, 1, "receipt.pdf", NoConverter));
        Assert.False(File.Exists(temp));
    }

    [Fact]
    public void A_heic_photo_is_handed_to_the_converter_and_kept_as_jpeg()
    {
        byte[] heic = [0, 0, 0, 24, (byte)'f', (byte)'t', (byte)'y', (byte)'p', (byte)'h', (byte)'e', (byte)'i', (byte)'c', 0, 0, 0, 0];
        var temp = Temp(heic);

        var file = IncomingFileRules.Keep(temp, _folder, 2, "IMG_0042.HEIC", (_, target) =>
        {
            File.WriteAllBytes(target, [0xFF, 0xD8, 0xFF, 0xE0]);
            return true;
        });

        Assert.NotNull(file);
        Assert.Equal("IMG_0042.jpg", file.FileName);
        Assert.Equal("image/jpeg", file.MimeType);
        Assert.False(File.Exists(temp));
    }

    [Fact]
    public void A_heic_photo_the_phone_cannot_convert_is_dropped()
    {
        byte[] heic = [0, 0, 0, 24, (byte)'f', (byte)'t', (byte)'y', (byte)'p', (byte)'m', (byte)'i', (byte)'f', (byte)'1', 0, 0, 0, 0];
        var temp = Temp(heic);

        Assert.Null(IncomingFileRules.Keep(temp, _folder, 1, null, (_, _) => false));
        Assert.False(File.Exists(temp));
    }

    [Fact]
    public void A_file_over_the_limit_is_not_copied()
    {
        var target = Path.Combine(_folder, "big");
        using var input = new MemoryStream(new byte[IncomingFileRules.MaxBytes + 1]);

        Assert.False(IncomingFileRules.CopyCapped(input, target));
        Assert.False(File.Exists(target));
    }

    [Fact]
    public void A_file_with_no_usable_name_gets_a_numbered_one()
    {
        Assert.Equal("file-3", IncomingFileRules.SafeBaseName("...", 3));
        Assert.Equal("file-1", IncomingFileRules.SafeBaseName(null, 1));
        Assert.Equal(60, IncomingFileRules.SafeBaseName(new string('a', 80) + ".png", 1).Length);
    }
}
