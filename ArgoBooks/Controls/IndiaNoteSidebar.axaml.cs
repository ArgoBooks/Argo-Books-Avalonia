using Avalonia.Controls;
using Avalonia.Interactivity;

namespace ArgoBooks.Controls;

/// <summary>The note editor's sidebar for a credit or debit note: the original invoice, the reason, the date and the effect.</summary>
public partial class IndiaNoteSidebar : UserControl
{
    public IndiaNoteSidebar()
    {
        InitializeComponent();
    }

    /// <summary>Raised by Save as draft, so the editor can take in what is still being typed on the paper first.</summary>
    public event EventHandler? SaveAsDraftClicked;

    public event EventHandler? DownloadPdfClicked;

    public event EventHandler? CreateAndSendClicked;

    private void OnSaveAsDraftClick(object? sender, RoutedEventArgs e) => SaveAsDraftClicked?.Invoke(this, EventArgs.Empty);

    private void OnDownloadPdfClick(object? sender, RoutedEventArgs e) => DownloadPdfClicked?.Invoke(this, EventArgs.Empty);

    private void OnCreateAndSendClick(object? sender, RoutedEventArgs e) => CreateAndSendClicked?.Invoke(this, EventArgs.Empty);
}
