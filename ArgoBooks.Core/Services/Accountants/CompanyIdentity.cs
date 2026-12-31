using System.Security.Cryptography;
using System.Text;
using ArgoBooks.Core.Models;

namespace ArgoBooks.Core.Services.Accountants;

/// <summary>The GUID that names a company's books, made the first time something needs it, and the hashed form the website keeps.</summary>
public static class CompanyIdentity
{
    /// <summary>The company's ID, made and stored in <paramref name="settings"/> when it has none yet.</summary>
    public static string Ensure(CompanySettings settings)
    {
        if (string.IsNullOrWhiteSpace(settings.CompanyId))
        {
            settings.CompanyId = Guid.NewGuid().ToString("D");
            settings.ChangesMade = true;
        }
        return settings.CompanyId;
    }

    /// <summary>The ID as the website stores it, so the server can match a company without holding its ID.</summary>
    public static string Hash(string companyId) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(companyId)));
}
