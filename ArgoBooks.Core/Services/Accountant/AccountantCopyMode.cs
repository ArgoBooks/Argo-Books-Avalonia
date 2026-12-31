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
