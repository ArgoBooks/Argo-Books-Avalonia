using System.ComponentModel;
using ArgoBooks.ViewModels;
using Avalonia.Controls;

namespace ArgoBooks.Modals;

/// <summary>The employee window for a Singapore company: details, pay, CPF and the self-help group funds, and pay from earlier this year.</summary>
public partial class SgEmployeeModal : UserControl
{
    private INotifyPropertyChanged? _viewModel;

    public SgEmployeeModal()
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

    // Every tab shares one scroll area and the window is reused for every employee, so each tab and each opening starts at the top.
    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(SgEmployeeModalViewModel.IsOpen) or nameof(SgEmployeeModalViewModel.SelectedTab))
            TabScroll?.ScrollToHome();
    }
}
