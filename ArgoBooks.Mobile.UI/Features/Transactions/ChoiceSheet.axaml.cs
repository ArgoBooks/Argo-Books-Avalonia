using ArgoBooks.Mobile.UI.Shell;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;

namespace ArgoBooks.Mobile.UI.Features.Transactions;

/// <summary>A sheet of radio rows that closes with the row picked.</summary>
public partial class ChoiceSheet : UserControl, ISheetPage
{
    public ChoiceSheet() : this(new ChoiceSheetModel(string.Empty, []))
    {
    }

    public ChoiceSheet(ChoiceSheetModel model)
    {
        DataContext = model;
        SheetOptions = new SheetOptions { Title = model.Title };
        AvaloniaXamlLoader.Load(this);
    }

    public SheetOptions SheetOptions { get; }

    private void OnPicked(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is ChoiceOption option)
        {
            MobileApp.Haptic(Platform.HapticKind.Tick);
            MobileApp.Sheets.Close(option);
        }
    }
}
