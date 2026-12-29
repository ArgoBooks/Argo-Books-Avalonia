using System.ComponentModel;
using ArgoBooks.ViewModels;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;

namespace ArgoBooks.Views;

/// <summary>The Pay Runs page for an India company: what the year has paid, what is owed to the government offices, and every run.</summary>
public partial class IndiaPayRunsPage : UserControl
{
    // The blur the other Pay Runs page and Insights use behind their teasers, set here because an effect can't be bound.
    private static readonly ImmutableBlurEffect BlurEffect = new(6);

    private PayRunsPageViewModel? _viewModel;

    public IndiaPayRunsPage()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            Detach();
            Attach();
        };
    }

    protected override void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        if (_viewModel == null)
            Attach();
    }

    // The view model outlives the page, so a page still listening to it is never freed.
    protected override void OnUnloaded(RoutedEventArgs e)
    {
        base.OnUnloaded(e);
        Detach();
    }

    private void Attach()
    {
        if (DataContext is not PayRunsPageViewModel vm)
            return;
        vm.PropertyChanged += OnViewModelPropertyChanged;
        _viewModel = vm;
        ContentRoot.Effect = vm.ShowTeaser ? BlurEffect : null;
    }

    private void Detach()
    {
        if (_viewModel == null)
            return;
        _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
        _viewModel = null;
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(PayRunsPageViewModel.ShowTeaser) && _viewModel != null)
            ContentRoot.Effect = _viewModel.ShowTeaser ? BlurEffect : null;
    }
}
