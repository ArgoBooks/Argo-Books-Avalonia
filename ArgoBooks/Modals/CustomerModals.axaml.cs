using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using System.Linq;

namespace ArgoBooks.Modals;

/// <summary>
/// Modal dialogs for creating and editing customer records.
/// </summary>
public partial class CustomerModals : UserControl
{
    static CustomerModals()
    {
        // The rename row exists from the start but is hidden, so its box takes focus when the row is shown.
        Visual.IsVisibleProperty.Changed.AddClassHandler<Grid>((row, e) =>
        {
            if (e.NewValue is not true || !row.Classes.Contains("rename-row")) return;
            var box = row.Children.OfType<TextBox>().FirstOrDefault();
            if (box == null) return;
            Dispatcher.UIThread.Post(() =>
            {
                box.Focus();
                box.SelectAll();
            }, DispatcherPriority.Input);
        });
    }

    public CustomerModals()
    {
        InitializeComponent();

        // Posted after the overlay's own focus step, so a name brought from the customer form saves with Enter.
        AddTagOverlay.Opened += (_, _) => Dispatcher.UIThread.Post(() =>
        {
            AddTagNameBox.Focus();
            AddTagNameBox.CaretIndex = AddTagNameBox.Text?.Length ?? 0;
        }, DispatcherPriority.Loaded);
    }
}
