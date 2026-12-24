using Avalonia;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace ArgoBooks.Mobile.UI.Features.Invoices;

public partial class RecordPaymentSheet : UserControl
{
    public RecordPaymentSheet() => AvaloniaXamlLoader.Load(this);

    // Sheets never tell their content they closed, so the view model lets go of the books when the sheet leaves the screen.
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        (DataContext as IDisposable)?.Dispose();
    }
}
