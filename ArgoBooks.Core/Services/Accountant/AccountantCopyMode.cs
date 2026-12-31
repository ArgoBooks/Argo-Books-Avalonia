using ArgoBooks.Core.Models;

namespace ArgoBooks.Core.Services.Accountant;

/// <summary>Whether the open company is an accountant's copy, so the features that reach outside the file stay off while it is open.</summary>
public static class AccountantCopyMode
{
    private static volatile bool _isActive;

    /// <summary>Set by the app as each company opens and closes.</summary>
    public static bool IsActive
    {
        get => _isActive;
        set => _isActive = value;
    }

    /// <summary>The code an email refused in a copy fails with.</summary>
    public const string EmailOffCode = "ACCOUNTANT_COPY";
}

/// <summary>The GUID that names a company's books, made the first time something needs it.</summary>
public static class CompanyIdentity
{
    /// <summary>The company's ID, made and stored in <paramref name="settings"/> when it has none yet.</summary>
    public static string Ensure(CompanySettings settings)
    {
        if (string.IsNullOrEmpty(settings.CompanyId))
        {
            settings.CompanyId = Guid.NewGuid().ToString("D");
            settings.ChangesMade = true;
        }
        return settings.CompanyId;
    }
}
