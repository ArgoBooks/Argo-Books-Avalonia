using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using ArgoBooks.ViewModels;

namespace ArgoBooks.Views;

/// <summary>
/// Code-behind for the Insights page.
/// </summary>
public partial class InsightsPage : UserControl
{
    private static readonly ImmutableBlurEffect BlurEffect = new(6);

    public InsightsPage()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
    }

    private InsightsPageViewModel? _previousViewModel;

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        Detach();
        Attach();
    }

    protected override void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        if (_previousViewModel == null)
            Attach();
    }

    protected override void OnUnloaded(RoutedEventArgs e)
    {
        base.OnUnloaded(e);

        // The view model outlives the page, so a page still listening to it is never freed.
        Detach();
    }

    private void Attach()
    {
        if (DataContext is InsightsPageViewModel vm)
        {
            vm.PropertyChanged += OnViewModelPropertyChanged;
            _previousViewModel = vm;
            UpdateBlur(vm.ShowTeaser);
        }
    }

    private void Detach()
    {
        if (_previousViewModel != null)
        {
            _previousViewModel.PropertyChanged -= OnViewModelPropertyChanged;
            _previousViewModel = null;
        }
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(InsightsPageViewModel.ShowTeaser) && DataContext is InsightsPageViewModel vm)
        {
            UpdateBlur(vm.ShowTeaser);
        }
    }

    private void UpdateBlur(bool showTeaser)
    {
        ContentScrollViewer.Effect = showTeaser ? BlurEffect : null;
    }
}
