using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Telemetry;
using ArgoBooks.Core.Services.Philippines;

namespace ArgoBooks;

/// <summary>Sign-in for a Philippine company whose BIR books have a user per person: asked once the company opens, and ended when it closes.</summary>
public partial class App
{
    private static void WireBirSignIn()
    {
        if (CompanyManager == null)
            return;
        CompanyManager.CompanyOpened += (_, _) => AskForBirSignIn();
        CompanyManager.BeforeClose = SignOutOfBirAsync;
        CompanyManager.CompanyClosed += (_, _) =>
        {
            BirSignIn.Current = null;
            _mainWindowViewModel?.BirSignInModal.Dismiss();
        };
    }

    // The sign-in covers the window before the dashboard first paints, so nobody sees the books without signing in.
    private static void AskForBirSignIn()
    {
        BirSignIn.Current = null;
        if (EventLogService != null)
        {
            EventLogService.Author = () => BirSignIn.Stamp(CompanyManager?.CompanyData, SettingsService?.GlobalSettings.BirUserName);
            EventLogService.VoidsAreDeletions = () => BirPack.IsOn(CompanyManager?.CompanyData);
        }
        if (CompanyManager?.CompanyData is not { } data || !BirSignIn.IsRequired(data) || _mainWindowViewModel == null)
            return;
        _mainWindowViewModel.BirSignInModal.Open(data, CompanyManager.CurrentCompanyName ?? string.Empty, CompanyManager.CurrentFilePath);
    }

    /// <summary>Puts a change to who may use a Philippine company's books on the audit trail, by the admin who made it, as RMC 112-2026 asks.</summary>
    internal static void AuditBirUser(AuditAction action, string user, string description, Dictionary<string, FieldChange>? changes = null, string? by = null) =>
        EventLogService?.AddExternalEvents([new AuditEvent
        {
            Id = $"evt_{Guid.NewGuid():N}", Timestamp = DateTime.UtcNow, Action = action, EntityType = "User", EntityName = user, Description = description,
            Changes = changes, By = by ?? BirSignIn.Current?.Name ?? EventLogService.Author?.Invoke()
        }]);

    /// <summary>Writes what the sign-in changed to the company file at once, so a lock or a session holds even if the company is never saved.</summary>
    internal static async Task SaveBirSignInAsync()
    {
        if (CompanyManager?.IsCompanyOpen != true || CompanyManager.IsSampleCompany)
            return;
        try
        {
            _suppressSavedFeedback = true;
            await CompanyManager.SaveCompanyAsync(kind: "sign-in");
        }
        catch (Exception ex)
        {
            _suppressSavedFeedback = false;
            ErrorLogger?.LogError(ex, ErrorCategory.FileSystem, "Failed to save the BIR sign-in");
        }
    }

    /// <summary>Closes the company after the person chose not to sign in, keeping any wrong passwords they typed.</summary>
    internal static async Task CloseAfterBirSignInCancelledAsync(bool saveFirst)
    {
        if (CompanyManager?.IsCompanyOpen != true)
            return;
        if (saveFirst)
            await SaveBirSignInAsync();
        await CompanyManager.CloseCompanyAsync();
    }

    /// <summary>Ends the signed-in person's session, taking it out of the file unless the person chose not to save their changes.</summary>
    internal static async Task SignOutOfBirAsync()
    {
        if (BirSignIn.Current is not { } signedIn || CompanyManager?.CompanyData is not { } data)
            return;
        BirSignIn.Current = null;
        if (!BirSignIn.SignOut(data, signedIn.SessionId) || CompanyManager.HasUnsavedChanges)
            return;
        await SaveBirSignInAsync();
    }
}
