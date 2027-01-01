using ArgoBooks.Core.Data;

namespace ArgoBooks.Services;

/// <summary>Reads the signature picture a nonprofit's receipts and reports print, which is kept with the company file.</summary>
public static class NonprofitSignature
{
    public static byte[]? Load(CompanyData data) =>
        data.Settings.Company.Nonprofit?.SignatureFileName is { } name && App.CompanyManager?.CompanyFilePath(name) is { } path
            ? File.ReadAllBytes(path)
            : null;
}
