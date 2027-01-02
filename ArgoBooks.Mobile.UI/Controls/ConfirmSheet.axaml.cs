using ArgoBooks.Mobile.UI.Shell;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using ArgoBooks.Mobile.UI.Localization;

namespace ArgoBooks.Mobile.UI.Controls;

public enum ConfirmChoice { Cancel, Confirm, Extra }

/// <summary>What a confirmation says: the title states the outcome, one sentence of consequence, then the action and Cancel.</summary>
public sealed record ConfirmRequest(string Title, string Message, string ConfirmText, bool Destructive = true)
{
    /// <summary>A highlighted note for what the user would lose, such as items not sent yet.</summary>
    public string? Warning { get; init; }

    /// <summary>A third choice shown above the action, such as "See the items".</summary>
    public string? ExtraText { get; init; }

    public string CancelText { get; init; } = "Cancel".Translate();
}

/// <summary>A confirmation as a bottom sheet; it closes with the ConfirmChoice the user picked.</summary>
public partial class ConfirmSheet : StackPanel
{
    public ConfirmSheet()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public ConfirmSheet(ConfirmRequest request) : this()
    {
        DataContext = request;
    }

    public static async Task<ConfirmChoice> ShowAsync(ConfirmRequest request)
    {
        var result = await MobileApp.Sheets.ShowAsync(new ConfirmSheet(request), Options(request));
        return result is ConfirmChoice choice ? choice : ConfirmChoice.Cancel;
    }

    /// <summary>True when the user took the action; false when they cancelled or closed the sheet.</summary>
    public static async Task<bool> AskAsync(ConfirmRequest request) => await ShowAsync(request) == ConfirmChoice.Confirm;

    public static SheetOptions Options(ConfirmRequest request) => new() { Title = request.Title, IsTask = true };

    private void OnConfirm(object? sender, RoutedEventArgs e) => MobileApp.Sheets.Close(ConfirmChoice.Confirm);

    private void OnExtra(object? sender, RoutedEventArgs e) => MobileApp.Sheets.Close(ConfirmChoice.Extra);

    private void OnCancel(object? sender, RoutedEventArgs e) => MobileApp.Sheets.Close(ConfirmChoice.Cancel);
}
