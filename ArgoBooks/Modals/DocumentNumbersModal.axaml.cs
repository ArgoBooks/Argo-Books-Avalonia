using ArgoBooks.ViewModels;
using Avalonia.Controls;
using Avalonia.Input;

namespace ArgoBooks.Modals;

/// <summary>The number series for each kind of Indian sales and purchase document, and the number each gives next.</summary>
public partial class DocumentNumbersModal : UserControl
{
    public DocumentNumbersModal()
    {
        InitializeComponent();
    }

    private void OnNextNumberLostFocus(object? sender, FocusChangedEventArgs e)
    {
        if (sender is Control { DataContext: DocumentSeriesRow row })
            row.ShowNextInFull();
    }
}
