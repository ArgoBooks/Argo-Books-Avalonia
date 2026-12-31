using System.Security.Cryptography;
using System.Text;
using ArgoBooks.Core.Models;

namespace ArgoBooks.Core.Services.Accountants;

/// <summary>The ID that tells one company apart from every other, and the hashed form the website keeps.</summary>
public static class CompanyIdentity
{
    /// <summary>The company's ID, given one now when it has none; the caller saves the company for a new ID to last.</summary>
    public static string Ensure(CompanySettings settings)
    {
        if (string.IsNullOrWhiteSpace(settings.CompanyId))
            settings.CompanyId = Guid.NewGuid().ToString("N");
        return settings.CompanyId;
    }

    /// <summary>The ID as the website stores it, so the server can match a company without holding its ID.</summary>
    public static string Hash(string companyId) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(companyId)));
}
