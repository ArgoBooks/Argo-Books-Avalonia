using ArgoBooks.Mobile.UI.Controls;
using ArgoBooks.Mobile.UI.Features.Capture.Model;
using ArgoBooks.Mobile.UI.Features.SampleBooks;
using ArgoBooks.Mobile.UI.Navigation;
using ArgoBooks.Shared.Mobile.V2;
using ArgoBooks.Mobile.UI.Localization;

namespace ArgoBooks.Mobile.UI.Features.More;

/// <summary>Removing a company from this phone: what the confirmation says, then the removal and where the app goes next.</summary>
public static class CompanyRemoval
{
    /// <summary>The confirmation, warning about items that exist only on this phone because removing deletes them with the books.</summary>
    public static ConfirmRequest Confirmation(IBooks books, bool isCurrent)
    {
        ArgumentNullException.ThrowIfNull(books);
        if (SampleBooksActions.IsSample(books))
            return SampleBooksActions.LeaveConfirmation;
        var request = new ConfirmRequest(
            "Remove {0}?".TranslateFormat(books.CompanyName),
            "Its books leave this phone. Your computer keeps everything, and you can pair this phone again any time.".Translate(),
            "Remove this phone".Translate());
        var onlyHere = books.Pending.Count(p => p.IsOnlyOnPhone);
        if (onlyHere == 0)
            return request;
        var warning = onlyHere == 1
            ? "1 thing you made on this phone hasn't reached your computer yet. It waits here until it's sent or you discard it, and removing the phone deletes it.".Translate()
            : "{0} things you made on this phone haven't reached your computer yet. They wait here until they're sent or you discard them, and removing the phone deletes them.".TranslateFormat(onlyHere);
        return request with
        {
            Warning = warning,
            ConfirmText = "Remove anyway".Translate(),
            ExtraText = isCurrent ? (onlyHere == 1 ? "See the item".Translate() : "See the {0} items".TranslateFormat(onlyHere)) : null
        };
    }

    /// <summary>Asks first, then removes the company; true when it was removed.</summary>
    public static async Task<bool> ConfirmAndRemoveAsync(IBooksHub hub, IBooks books)
    {
        var isCurrent = ReferenceEquals(hub.Current, books) || hub.Current?.CompanyUid == books.CompanyUid;
        var choice = await ConfirmSheet.ShowAsync(Confirmation(books, isCurrent));
        if (choice == ConfirmChoice.Extra)
        {
            MobileApp.Navigator.Open(MoreRoutes.Activity);
            return false;
        }
        if (choice != ConfirmChoice.Confirm)
            return false;

        var name = books.CompanyName;
        try
        {
            await RemoveAsync(hub, books.CompanyUid, CaptureStore.ForApp());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            MobileApp.Snackbars.Show("This phone couldn't remove it just now. Try again.".Translate(), icon: Icons.InfoOutline);
            return false;
        }

        if (hub.Companies.Count == 0)
            MobileApp.Navigator.ShowRoot(Routes.Onboarding);
        else
            MobileApp.Snackbars.Show("Removed {0} from this phone.".TranslateFormat(name), icon: Icons.Check);
        return true;
    }

    /// <summary>Takes the company off the phone with the receipt reads kept beside its books.</summary>
    internal static async Task RemoveAsync(IBooksHub hub, string companyUid, CaptureStore store)
    {
        await hub.UnpairAsync(companyUid);
        await store.DeleteCompanyAsync(companyUid);
    }
}
