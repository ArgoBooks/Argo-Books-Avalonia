using System.ComponentModel;
using ArgoBooks.Mobile.UI.Controls;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace ArgoBooks.Mobile.UI.Features.Invoices;

public partial class InvoiceDetailPage : DetailPage
{
    private readonly Control _footer;
    private InvoiceDetailViewModel? _model;

    public InvoiceDetailPage()
    {
        AvaloniaXamlLoader.Load(this);
        _footer = this.FindControl<Panel>("FooterPanel")!;
        DataContextChanged += (_, _) => Watch(DataContext as InvoiceDetailViewModel);
    }

    private void Watch(InvoiceDetailViewModel? model)
    {
        if (_model is not null)
            _model.PropertyChanged -= OnModelChanged;
        _model = model;
        if (_model is not null)
            _model.PropertyChanged += OnModelChanged;
        UpdateFooter();
    }

    private void OnModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(InvoiceDetailViewModel.ShowFooter))
            UpdateFooter();
    }

    // The page draws its footer bar whenever it has footer content, so a page with no actions hands back none.
    private void UpdateFooter() => Footer = _model?.ShowFooter == true ? _footer : null;
}
