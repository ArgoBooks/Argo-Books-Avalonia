using System.ComponentModel;
using ArgoBooks.ViewModels;
using Avalonia.Controls;

namespace ArgoBooks.Modals;

/// <summary>The employee window for a South African company: details, pay, tax, funds and medical aid, UIF and ETI, and pay from before Argo Books.</summary>
public partial class ZaEmployeeModal : UserControl
{
    private INotifyPropertyChanged? _viewModel;

    public ZaEmployeeModal()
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
        if (e.PropertyName is nameof(ZaEmployeeModalViewModel.IsOpen) or nameof(ZaEmployeeModalViewModel.SelectedTab))
            TabScroll?.ScrollToHome();
    }
}
