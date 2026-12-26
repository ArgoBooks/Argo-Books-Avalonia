using Android.App;
using Android.Content;
using ArgoBooks.Mobile.UI.Platform;

namespace ArgoBooks.Mobile;

/// <summary>The argobooks:// links that shortcuts, the tile, widgets and the share screen open the app with.</summary>
public static class AppLinks
{
    public const string Home = ExternalLinks.Home;
    public const string Scan = ExternalLinks.Scan;
    public const string SharedFiles = ExternalLinks.SharedFiles;
    public const string NewExpense = ExternalLinks.NewExpense;
    public const string NewRevenue = ExternalLinks.NewRevenue;
    public const string NewInvoice = ExternalLinks.NewInvoice;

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
