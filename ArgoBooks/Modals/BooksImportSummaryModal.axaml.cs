using Avalonia.Controls;
using Avalonia.Input;
using ArgoBooks.ViewModels;

namespace ArgoBooks.Modals;

/// <summary>Modal showing what a move from Xero or MYOB brings in before anything is written.</summary>
public partial class BooksImportSummaryModal : UserControl
{
    public BooksImportSummaryModal()
    {
        InitializeComponent();
        KeyDown += OnKeyDown;
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (DataContext is not BooksImportSummaryViewModel { IsOpen: true } vm)
            return;

        if (e.Key == Key.Escape)
        {
            vm.CancelCommand.Execute(null);
            e.Handled = true;
        }
        else if (e.Key == Key.Enter)
        {
            vm.ImportCommand.Execute(null);
            e.Handled = true;
        }
    }
}
