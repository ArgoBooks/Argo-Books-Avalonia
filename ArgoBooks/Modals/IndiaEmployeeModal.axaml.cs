using System.ComponentModel;
using ArgoBooks.ViewModels;
using Avalonia.Controls;

namespace ArgoBooks.Modals;

/// <summary>The employee window for an India company: details, salary, PF, ESI and the state programs, income tax, and pay from earlier this year.</summary>
public partial class IndiaEmployeeModal : UserControl
{
    private INotifyPropertyChanged? _viewModel;

    public IndiaEmployeeModal()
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
        if (e.PropertyName is nameof(IndiaEmployeeModalViewModel.IsOpen) or nameof(IndiaEmployeeModalViewModel.SelectedTab))
            TabScroll?.ScrollToHome();
    }
}
