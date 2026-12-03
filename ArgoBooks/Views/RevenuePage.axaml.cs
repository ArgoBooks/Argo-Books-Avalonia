using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using ArgoBooks.ViewModels;

namespace ArgoBooks.Views;

/// <summary>
/// Code-behind for the Revenue page.
/// </summary>
public partial class RevenuePage : UserControl
{
    private KeyModifiers _lastPointerModifiers;

    public RevenuePage()
    {
        InitializeComponent();

        // A checkbox's Click carries no modifier keys, so the press before it says whether Shift was held.
        AddHandler(PointerPressedEvent, (_, e) => _lastPointerModifiers = e.KeyModifiers, RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(KeyDownEvent, OnPageKeyDown);
    }

    private void OnRowCheckBoxClick(object? sender, RoutedEventArgs e)
    {
        if (sender is CheckBox { DataContext: RevenueDisplayItem item } && DataContext is RevenuePageViewModel vm)
            vm.Selection.OnRowChecked(item, _lastPointerModifiers.HasFlag(KeyModifiers.Shift));
    }

    private void OnPageKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && DataContext is RevenuePageViewModel vm && vm.Selection.IsActive)
        {
            vm.Selection.IsActive = false;
            e.Handled = true;
        }
    }

    private async void OnAiScanButtonClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        try
        {
            if (App.ReceiptsModalsViewModel == null) return;

            if (TopLevel.GetTopLevel(this) is { } topLevel)
                await App.ReceiptsModalsViewModel.PickAndScanAsync(topLevel.StorageProvider);
        }
        catch (Exception ex)
        {
            App.ErrorLogger?.LogError(ex, Core.Models.Telemetry.ErrorCategory.FileSystem, "OnAiScanButtonClick");
        }
    }

    private async void OnImportBankStatementClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        try
        {
            await App.OpenBankStatementImportAsync();
        }
        catch (Exception ex)
        {
            App.ErrorLogger?.LogError(ex, Core.Models.Telemetry.ErrorCategory.FileSystem, "OnImportBankStatementClick");
        }
    }
}
