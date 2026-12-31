using System.ComponentModel;
using ArgoBooks.ViewModels;
using Avalonia.Controls;

namespace ArgoBooks.Modals;

/// <summary>The employee window for an Irish employee: details, pay, tax and PRSI, pension and benefits, and pay earlier this year.</summary>
public partial class IeEmployeeModal : UserControl
{
    private INotifyPropertyChanged? _viewModel;

    public IeEmployeeModal()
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
        if (e.PropertyName is nameof(IeEmployeeModalViewModel.IsOpen) or nameof(IeEmployeeModalViewModel.SelectedTab))
            TabScroll?.ScrollToHome();
    }
}
