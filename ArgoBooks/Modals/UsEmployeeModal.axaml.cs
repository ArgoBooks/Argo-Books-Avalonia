using System.ComponentModel;
using ArgoBooks.ViewModels;
using Avalonia.Controls;

namespace ArgoBooks.Modals;

/// <summary>
/// The US employee window, hosted by the app shell.
/// </summary>
public partial class UsEmployeeModal : UserControl
{
    private INotifyPropertyChanged? _viewModel;

    public UsEmployeeModal()
    {
        InitializeComponent();
    }

    // Every tab shares one scroll area, so a new tab starts at its top.
    private void OnTabChanged(object? sender, SelectionChangedEventArgs e) => TabScroll?.ScrollToHome();

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_viewModel != null)
        {
            _viewModel.PropertyChanged -= OnViewModelChanged;
        }

        _viewModel = DataContext as INotifyPropertyChanged;
        if (_viewModel != null)
        {
            _viewModel.PropertyChanged += OnViewModelChanged;
        }
    }

    // The window is reused for every employee, so each opening starts at the top.
    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(UsEmployeeModalViewModel.IsOpen))
        {
            TabScroll?.ScrollToHome();
        }
    }
}
