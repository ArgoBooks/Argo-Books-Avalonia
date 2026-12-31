using ArgoBooks.Core.Services.Accountants;

namespace ArgoBooks.Services;

/// <summary>Giving an accountant the books and accepting their changes are Premium; a free client sees the upgrade window with their accountant's code filled in.</summary>
public static class AccountantPremiumGate
{
    /// <summary>True when the client may go on; otherwise opens the upgrade window and returns false.</summary>
    public static bool TryPass()
    {
        if (App.HasPremiumFeatures)
            return true;

        var code = App.CompanyManager?.CompanyData?.Settings.Company.AccountantCode;
        App.OpenUpgradeModalForAccountant(AccountantCodes.IsValid(code) ? code : null);
        return false;
    }
}
