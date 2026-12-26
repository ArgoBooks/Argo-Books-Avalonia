using ArgoBooks.Mobile.UI.Controls;
using ArgoBooks.Mobile.UI.Features.Capture.Flow;
using ArgoBooks.Mobile.UI.Features.Capture.Model;
using ArgoBooks.Mobile.UI.Navigation;
using ArgoBooks.Shared.Mobile.V2;

namespace ArgoBooks.Mobile.UI.Features.SampleBooks;

/// <summary>Opening and leaving the sample books from the screens, and where the app goes after each.</summary>
public static class SampleBooksActions
{
    public static SampleBooksHub? Hub => MobileApp.Hub as SampleBooksHub;

    /// <summary>True when no company is paired, so the welcome and empty screens offer the sample books.</summary>
    public static bool CanExplore => Hub?.CanExploreSample == true;

    public static bool IsSample(IBooks? books) => books is SampleCompanyBooks;

    public static ConfirmRequest LeaveConfirmation { get; } = new(SampleBooksText.LeaveTitle, SampleBooksText.LeaveMessage, SampleBooksText.LeaveConfirm);

    /// <summary>The engine for paired companies wrapped so the sample books can stand in for them, with the receipt reads kept for the sample company deleted when it goes.</summary>
    public static SampleBooksHub ForApp(IBooksHub engine) =>
        new(engine, MobileApp.Storage.DataPath, uid => CaptureStore.ForApp().DeleteCompanyAsync(uid));

    /// <summary>The scanner's services for the sample books: receipts are read on the phone, so nothing reaches the AI or uses up free reads.</summary>
    public static CaptureDeps ForSample(CaptureDeps deps) =>
        deps with { Reader = new SampleReceiptReader(), Allowance = new SampleReadAllowance(), Connectivity = new SampleConnectivity() };

    /// <summary>Opens the sample books and shows Home; true when they opened.</summary>
    public static async Task<bool> ExploreAsync()
    {
        if (Hub is not { } hub)
            return false;
        bool opened;
        try
        {
            opened = await hub.EnterSampleAsync();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or System.Text.Json.JsonException)
        {
            System.Diagnostics.Debug.WriteLine($"The sample books couldn't open: {ex}");
            opened = false;
        }
        if (!MobileApp.HasRoot)
            return opened;
        if (opened)
            MobileApp.Navigator.ShowShell(Routes.Home);
        else
            MobileApp.Snackbars.Show(SampleBooksText.CantEnter, icon: Icons.InfoOutline);
        return opened;
    }

    /// <summary>Asks first, then deletes the sample books and goes back to the welcome screen.</summary>
    public static async Task LeaveAsync()
    {
        if (Hub is not { IsSampleActive: true } hub)
            return;
        if (MobileApp.HasRoot && !await ConfirmSheet.AskAsync(LeaveConfirmation))
            return;
        await hub.LeaveSampleAsync();
        if (MobileApp.HasRoot)
            MobileApp.Navigator.ShowRoot(Routes.Onboarding);
    }
}
