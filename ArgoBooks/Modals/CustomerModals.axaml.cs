using Avalonia.Controls;

namespace ArgoBooks.Modals;

/// <summary>
/// Modal dialogs for creating and editing customer records.
/// </summary>
public partial class CustomerModals : UserControl
{
    public CustomerModals()
    {
        InitializeComponent();
    }

    // The rename box is created when a row starts renaming, so it takes focus as it appears.
    private void RenameBox_AttachedToVisualTree(object? sender, Avalonia.VisualTreeAttachmentEventArgs e)
    {
        if (sender is not TextBox box) return;
        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            box.Focus();
            box.SelectAll();
        }, Avalonia.Threading.DispatcherPriority.Input);
    }
}
