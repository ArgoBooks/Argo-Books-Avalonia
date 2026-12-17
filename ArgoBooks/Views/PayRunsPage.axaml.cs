using System.ComponentModel;
using ArgoBooks.ViewModels;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;

namespace ArgoBooks.Views;

/// <summary>
/// Code-behind for the Pay runs page.
/// </summary>
public partial class PayRunsPage : UserControl
{
    /// <summary>
    /// The same radius the Insights page uses, so the two premium teasers look like one feature
    /// rather than two attempts at it.
    ///
    /// Applied here rather than in the markup because Effect is not settable from a binding, and
    /// shared as a single immutable instance because every page that blurs wants the identical
    /// one and building a new effect per toggle would throw away its cached render.
    /// </summary>
    private static readonly ImmutableBlurEffect BlurEffect = new(6);

    private PayRunsPageViewModel? _previousViewModel;

    public PayRunsPage()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
    }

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
        if (DataContext is PayRunsPageViewModel vm)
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
        if (e.PropertyName == nameof(PayRunsPageViewModel.ShowTeaser) && DataContext is PayRunsPageViewModel vm)
        {
            UpdateBlur(vm.ShowTeaser);
        }
    }

    private void UpdateBlur(bool showTeaser) => ContentRoot.Effect = showTeaser ? BlurEffect : null;
}
