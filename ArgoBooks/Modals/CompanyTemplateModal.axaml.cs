using System.ComponentModel;
using ArgoBooks.ViewModels;
using Avalonia.Controls;

namespace ArgoBooks.Modals;

public partial class CompanyTemplateModal : UserControl
{
    private CompanyTemplateModalViewModel? _viewModel;

    public CompanyTemplateModal()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (_viewModel != null)
                _viewModel.PropertyChanged -= OnViewModelChanged;
            _viewModel = DataContext as CompanyTemplateModalViewModel;
            if (_viewModel != null)
                _viewModel.PropertyChanged += OnViewModelChanged;
        };
    }

    // The editor sits above the tables, so opening it from a row far down brings it into view.
    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(CompanyTemplateModalViewModel.IsEditing) && _viewModel?.IsEditing == true)
            Body.ScrollToHome();
    }
}
