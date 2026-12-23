using ArgoBooks.Mobile.UI.Controls;
using Avalonia.Media;

namespace ArgoBooks.Mobile.UI.Features.Transactions;

/// <summary>What the transaction view models ask of the app: open a route, go back, show a snackbar or a sheet; tests hand in a recording one.</summary>
public class TransactionsHost
{
    public static TransactionsHost Default { get; } = new();

    public virtual void Open(string route, object? parameter = null)
    {
        if (MobileApp.HasRoot)
            MobileApp.Navigator.Open(route, parameter);
    }

    public virtual void Back()
    {
        if (MobileApp.HasRoot)
            MobileApp.Navigator.Back();
    }

    public virtual void Snackbar(string text, Geometry? icon = null)
    {
        if (MobileApp.HasRoot)
            MobileApp.Snackbars.Show(text, icon: icon);
    }

    /// <summary>Shows a sheet of radio rows and returns the row picked, or null when it was closed.</summary>
    public virtual async Task<ChoiceOption?> ChooseAsync(ChoiceSheetModel model)
    {
        if (!MobileApp.HasRoot)
            return null;
        var choices = model.Options.Select(o => new Choice(o.Key, o.Label, Detail: o.Detail)).ToList();
        var picked = await ChoiceSheet.PickAsync(model.Title, choices, model.Options.FirstOrDefault(o => o.IsSelected)?.Key);
        return picked is null ? null : model.Options.FirstOrDefault(o => o.Key == picked);
    }

    /// <summary>Shows every filter in one sheet and returns the filter to apply, or null when it was closed.</summary>
    public virtual async Task<TransactionFilter?> EditFiltersAsync(FiltersSheetModel model)
    {
        if (!MobileApp.HasRoot)
            return null;
        var sheet = new FiltersSheet(model);
        return await MobileApp.Sheets.ShowAsync(sheet, sheet.SheetOptions) as TransactionFilter;
    }

    /// <summary>Shows the calendar and returns the days picked, or null when it was closed.</summary>
    public virtual async Task<DayRange?> ChooseRangeAsync(RangeSheetModel model)
    {
        if (!MobileApp.HasRoot)
            return null;
        var sheet = new RangeSheet(model);
        return await MobileApp.Sheets.ShowAsync(sheet, sheet.SheetOptions) as DayRange?;
    }

    /// <summary>Asks before something can't be undone; true when the user agreed.</summary>
    public virtual async Task<bool> ConfirmAsync(ConfirmRequest request) =>
        MobileApp.HasRoot && await ConfirmSheet.AskAsync(request);

    /// <summary>The All tab's add button: asks expense or revenue and returns the route to open, or null.</summary>
    public virtual async Task<string?> ChooseAddAsync()
    {
        if (!MobileApp.HasRoot)
            return null;
        var sheet = new AddChoiceSheet();
        return await MobileApp.Sheets.ShowAsync(sheet, sheet.SheetOptions) as string;
    }

    public virtual Task<bool> OpenUrlAsync(string url) =>
        MobileApp.HasPlatform ? MobileApp.Launcher.OpenUrlAsync(url) : Task.FromResult(false);

    public virtual Task<bool> ShareFileAsync(string path, string mimeType) =>
        MobileApp.HasPlatform ? MobileApp.Launcher.ShareFileAsync(path, mimeType) : Task.FromResult(false);
}
