using Android.App;
using Android.Content;

namespace ArgoBooks.Mobile;

/// <summary>The argobooks:// links that shortcuts, the tile, widgets and the share screen open the app with.</summary>
public static class AppLinks
{
    public const string Home = "argobooks://home";
    public const string Scan = "argobooks://capture/scan";
    public const string SharedFiles = "argobooks://capture/shared";
    public const string NewExpense = "argobooks://transaction/new?kind=expense";
    public const string NewRevenue = "argobooks://transaction/new?kind=revenue";
    public const string NewInvoice = "argobooks://invoice/new";

    /// <summary>Opens the app at a link, reusing the running app and closing anything shown over it.</summary>
    public static Intent Intent(Context context, string link) =>
        new Intent(context, typeof(MainActivity))
            .SetAction(Android.Content.Intent.ActionView)
            .SetData(Android.Net.Uri.Parse(link))
            .AddFlags(ActivityFlags.NewTask | ActivityFlags.ClearTop | ActivityFlags.SingleTop);

    /// <summary>The same as <see cref="Intent"/>, for a widget button or the tile; the request code keeps each link's intent separate.</summary>
    public static PendingIntent PendingIntent(Context context, string link, int requestCode) =>
        Android.App.PendingIntent.GetActivity(context, requestCode, Intent(context, link),
            PendingIntentFlags.UpdateCurrent | PendingIntentFlags.Immutable)!;
}
