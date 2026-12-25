using System.Runtime.CompilerServices;
using ArgoBooks.Mobile.UI.Features.Capture.Drafts;
using ArgoBooks.Mobile.UI.Features.Capture.Editor;
using ArgoBooks.Mobile.UI.Features.Capture.Flow;
using ArgoBooks.Mobile.UI.Features.Capture.Photos;
using ArgoBooks.Mobile.UI.Navigation;
using ArgoBooks.Mobile.UI.Platform;
using ArgoBooks.Shared.Mobile.V2;
using ArgoBooks.Shared.Sync.V2;
using Avalonia.Controls;

namespace ArgoBooks.Mobile.UI.Features.Capture;

/// <summary>Routes only the capture feature opens.</summary>
public static class CaptureRoutes
{
    public const string DraftPattern = "capture/draft/{id}";

    public static string Draft(string id) => "capture/draft/" + Uri.EscapeDataString(id);

    public static string ScanFor(string transactionId, bool revenue) =>
        $"{Routes.Scan}?attachTo={Uri.EscapeDataString(transactionId)}&kind={(revenue ? "revenue" : "expense")}";
}

internal static class CaptureModule
{
    [ModuleInitializer]
    internal static void Register()
    {
        Routes.Register(Routes.Scan, r =>
        {
            if (r.GetParameter<IReadOnlyList<ScanResult>>() is { } recovered)
                return Flow(new RecoveredStart(recovered));
            var attachTo = r.Get("attachTo");
            var revenue = string.Equals(r.Get("kind"), "revenue", StringComparison.OrdinalIgnoreCase);
            return Flow(new ScanStart(attachTo, attachTo is null ? null : revenue ? "revenue" : "expense", Revenue: attachTo is null && revenue));
        }, RouteKind.FullScreen);
        Routes.Register(Routes.Import, r => Flow(new ImportStart(r.GetParameter<IReadOnlyList<string>>())), RouteKind.FullScreen);
        Routes.Register(Routes.SharedFiles, _ => Flow(new SharedStart()), RouteKind.FullScreen);
        Routes.Register(CaptureRoutes.DraftPattern, r => Flow(new DraftStart(r.Get("id") ?? string.Empty)), RouteKind.FullScreen);
        Routes.Register(Routes.Drafts, r => new DraftsPage(new DraftsViewModel(MobileApp.Hub, openId: r.Get("open"))));
        Routes.Register(PhotoViewerPage.Route, PhotoViewerPage.Create, RouteKind.FullScreen);
        Routes.Register(Routes.NewTransaction, NewTransaction, RouteKind.FullScreen);
    }

    private static Control Flow(CaptureStart start) => new CaptureFlowPage(new CaptureFlowViewModel(start, CaptureDeps.ForApp(), MobileApp.Hub));

    /// <summary>Add expense or revenue; with edit (or prefill) set to an item still on this phone, opens that item instead.</summary>
    private static Control NewTransaction(RouteRequest r)
    {
        var expense = !string.Equals(r.Get("kind"), "revenue", StringComparison.OrdinalIgnoreCase);
        var deps = CaptureDeps.ForApp();
        var editor = new TransactionEditorViewModel(MobileApp.Hub, deps.Sheets, deps.Nav, deps.Store);
        if ((r.Get("edit") ?? r.Get("prefill")) is { } id && editor.Books?.FindPending(id) is { } item)
        {
            if (item.State == PendingState.Draft && item.Attachments.Count > 0)
            {
                editor.Dispose();
                return Flow(new DraftStart(item.Id));
            }
            if (item.CanEdit && item.Kind is PhoneOpKinds.ExpenseAdd or PhoneOpKinds.RevenueAdd)
            {
                editor.StartPending(item);
                return new TransactionPage(editor, deps);
            }
        }
        editor.StartManual(expense, r.Get("counterparty"), r.Get("counterpartyName"));
        return new TransactionPage(editor, deps);
    }
}
