using System.ComponentModel;
using ArgoBooks.ViewModels;
using Avalonia.Controls;

namespace ArgoBooks.Modals;

/// <summary>Shows where an invoice to a French business goes and what it carries before it is sent through the platform.</summary>
public partial class FrenchSendModal : UserControl
{
    private INotifyPropertyChanged? _viewModel;

    public FrenchSendModal()
    {
        InitializeComponent();
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_viewModel != null)
            _viewModel.PropertyChanged -= OnViewModelChanged;
        _viewModel = DataContext as INotifyPropertyChanged;
        if (_viewModel != null)
            _viewModel.PropertyChanged += OnViewModelChanged;
    }

    // The window is reused for every invoice, so each opening starts at the top.
    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(FrenchSendModalViewModel.IsOpen))
            BodyScroll?.ScrollToHome();
    }
}
