using System.ComponentModel;
using ArgoBooks.Mobile.UI.Controls;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace ArgoBooks.Mobile.UI.Features.Invoices;

public partial class InvoicesPage : TabPage
{
    private readonly Banner _notice;
    private InvoicesViewModel? _model;

    public InvoicesPage()
    {
        AvaloniaXamlLoader.Load(this);
        _notice = this.FindControl<Banner>("NoticeBanner")!;
        _notice.Dismissed += (_, _) => _model?.DismissNotice();
        DataContextChanged += (_, _) => Watch(DataContext as InvoicesViewModel);
    }

    private void Watch(InvoicesViewModel? model)
    {
        if (_model is not null)
            _model.PropertyChanged -= OnModelChanged;
        _model = model;
        if (_model is not null)
            _model.PropertyChanged += OnModelChanged;
    }

    // A dismissed banner hides itself, so a later notice has to show it again.
    private void OnModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(InvoicesViewModel.Notice) && _model?.Notice is not null)
            _notice.IsVisible = true;
    }
}
