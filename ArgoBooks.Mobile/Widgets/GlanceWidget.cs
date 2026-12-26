using System;
using Android.App;
using Android.Appwidget;
using Android.Content;
using Android.Views;
using Android.Widget;
using ArgoBooks.Mobile.UI.Platform;

namespace ArgoBooks.Mobile.Widgets;

/// <summary>The home-screen summary: what customers owe, the money in this month and when the books were last updated.</summary>
[BroadcastReceiver(Name = "com.argorobots.argobooks.GlanceWidget", Label = "@string/widget_glance_label", Exported = true)]
[IntentFilter(new[] { AppWidgetManager.ActionAppwidgetUpdate })]
[MetaData(AppWidgetManager.MetaDataAppwidgetProvider, Resource = "@xml/widget_glance_info")]
public class GlanceWidget : AppWidgetProvider
{
    public override void OnUpdate(Context? context, AppWidgetManager? appWidgetManager, int[]? appWidgetIds)
    {
        if (context is null || appWidgetManager is null || appWidgetIds is null)
            return;
        var views = Build(context);
        foreach (var id in appWidgetIds)
            appWidgetManager.UpdateAppWidget(id, views);
    }

    /// <summary>Redraws every summary widget from the summary file.</summary>
    public static void UpdateAll(Context context)
    {
        var manager = AppWidgetManager.GetInstance(context);
        var ids = manager?.GetAppWidgetIds(new ComponentName(context, Java.Lang.Class.FromType(typeof(GlanceWidget))));
        if (manager is null || ids is null || ids.Length == 0)
            return;
        var views = Build(context);
        foreach (var id in ids)
            manager.UpdateAppWidget(id, views);
    }

    private static RemoteViews Build(Context context)
    {
        var dataPath = context.FilesDir!.AbsolutePath;
        var summary = WidgetSummary.Read(dataPath);
        var views = new RemoteViews(context.PackageName, Resource.Layout.widget_glance);
        views.SetOnClickPendingIntent(Resource.Id.widget_root, AppLinks.PendingIntent(context, AppLinks.Home, 1));
        views.SetTextViewText(Resource.Id.company, summary.Company ?? "Argo Books");
        views.SetTextViewText(Resource.Id.updated, summary.UpdatedAtUtc is { } at ? UpdatedText(at) : string.Empty);

        string? message = null;
        if (!summary.Paired)
            message = "Open Argo Books and pair it with your computer to see your books here.";
        else if (summary.Owed is null)
            message = "Your books are on their way from your computer.";

        views.SetViewVisibility(Resource.Id.figures, message is null ? ViewStates.Visible : ViewStates.Gone);
        views.SetViewVisibility(Resource.Id.message, message is null ? ViewStates.Gone : ViewStates.Visible);
        views.SetTextViewText(Resource.Id.message, message ?? string.Empty);
        views.SetTextViewText(Resource.Id.owed_amount, summary.Owed ?? string.Empty);
        views.SetTextViewText(Resource.Id.owed_note, summary.OwedNote ?? string.Empty);
        views.SetTextViewText(Resource.Id.in_amount, summary.MoneyIn ?? string.Empty);
        views.SetTextViewText(Resource.Id.in_note, summary.MoneyInNote ?? string.Empty);
        return views;
    }

    // The same words as the app's sync chip: the time for today, otherwise the date.
    private static string UpdatedText(DateTime utc)
    {
        var local = DateTime.SpecifyKind(utc, DateTimeKind.Utc).ToLocalTime();
        var format = Android.Text.Format.DateFormat.Is24HourFormat(Application.Context) ? "H:mm" : "h:mm";
        return local.Date == DateTime.Now.Date
            ? "Updated " + local.ToString(format, System.Globalization.CultureInfo.InvariantCulture)
            : "Updated " + local.ToString("MMM d", System.Globalization.CultureInfo.InvariantCulture);
    }
}

/// <summary>The home-screen row of quick actions: Scan, Expense, Revenue and Invoice.</summary>
[BroadcastReceiver(Name = "com.argorobots.argobooks.QuickActionsWidget", Label = "@string/widget_actions_label", Exported = true)]
[IntentFilter(new[] { AppWidgetManager.ActionAppwidgetUpdate })]
[MetaData(AppWidgetManager.MetaDataAppwidgetProvider, Resource = "@xml/widget_actions_info")]
public class QuickActionsWidget : AppWidgetProvider
{
    public override void OnUpdate(Context? context, AppWidgetManager? appWidgetManager, int[]? appWidgetIds)
    {
        if (context is null || appWidgetManager is null || appWidgetIds is null)
            return;
        var views = new RemoteViews(context.PackageName, Resource.Layout.widget_actions);
        views.SetOnClickPendingIntent(Resource.Id.action_scan, AppLinks.PendingIntent(context, AppLinks.Scan, 10));
        views.SetOnClickPendingIntent(Resource.Id.action_expense, AppLinks.PendingIntent(context, AppLinks.NewExpense, 11));
        views.SetOnClickPendingIntent(Resource.Id.action_revenue, AppLinks.PendingIntent(context, AppLinks.NewRevenue, 12));
        views.SetOnClickPendingIntent(Resource.Id.action_invoice, AppLinks.PendingIntent(context, AppLinks.NewInvoice, 13));
        foreach (var id in appWidgetIds)
            appWidgetManager.UpdateAppWidget(id, views);
    }
}
