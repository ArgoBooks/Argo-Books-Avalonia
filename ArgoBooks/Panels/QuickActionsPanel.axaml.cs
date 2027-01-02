using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using ArgoBooks.Utilities;
using ArgoBooks.ViewModels;

namespace ArgoBooks.Panels;

/// <summary>
/// Panel providing quick access to common actions like adding records.
/// </summary>
public partial class QuickActionsPanel : UserControl
{
    private QuickActionsViewModel? _previousVm;
    private PropertyChangedEventHandler? _propertyChangedHandler;

    public QuickActionsPanel()
    {
        InitializeComponent();
    }

    /// <summary>
    /// Closes the panel when clicking on the backdrop.
    /// </summary>
    private void Backdrop_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (DataContext is QuickActionsViewModel vm)
        {
            vm.CloseCommand.Execute(null);
        }
    }

    /// <inheritdoc />
    protected override void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);

        // Unsubscribe from previous ViewModel to prevent leak
        if (_previousVm != null && _propertyChangedHandler != null)
        {
            _previousVm.PropertyChanged -= _propertyChangedHandler;
        }

        if (DataContext is QuickActionsViewModel vm)
        {
            _previousVm = vm;
            _propertyChangedHandler = (_, args) =>
            {
                if (args.PropertyName == nameof(QuickActionsViewModel.IsOpen))
                {
                    if (vm.IsOpen)
                    {
                        // Animate in
                        Dispatcher.UIThread.Post(() =>
                        {
                            if (vm.IsDropdownMode)
                            {
                                AlignWithSearchBox();
                                DropdownBorder.Opacity = 1;
                                DropdownBorder.RenderTransform = new TranslateTransform(0, 0);
                            }
                            else
                            {
                                ModalBorder.Opacity = 1;
                                ModalBorder.RenderTransform = new ScaleTransform(1, 1);
                                var searchInput = FindDescendantOfType<TextBox>();
                                searchInput?.Focus();
                            }
                        }, DispatcherPriority.Render);
                    }
                    else
                    {
                        // Reset for next open and return focus to parent
                        Dispatcher.UIThread.Post(() =>
                        {
                            DropdownBorder.Opacity = 0;
                            DropdownBorder.RenderTransform = new TranslateTransform(0, -8);
                            ModalBorder.Opacity = 0;
                            ModalBorder.RenderTransform = new ScaleTransform(0.95, 0.95);

                            ModalHelper.ReturnFocusToAppShell(this);
                        }, DispatcherPriority.Background);
                    }
                }
                else if (args.PropertyName == nameof(QuickActionsViewModel.SelectedIndex))
                {
                    // Scroll the selected item into view without focusing it, so the searchbox
                    // keeps focus and typing/backspace keep working while navigating.
                    Dispatcher.UIThread.Post(() => ScrollSelectedItemIntoView(vm.SelectedIndex), DispatcherPriority.Background);
                }
            };
            vm.PropertyChanged += _propertyChangedHandler;
        }
        else
        {
            _previousVm = null;
            _propertyChangedHandler = null;
        }
    }

    /// <summary>
    /// Centres the dropdown under the header's search box, which moves off the centre when the window is narrow.
    /// </summary>
    private void AlignWithSearchBox()
    {
        var searchBox = TopLevel.GetTopLevel(this)?.GetVisualDescendants()
            .OfType<Border>()
            .FirstOrDefault(b => b.Name == "SearchBox" && b.IsEffectivelyVisible);
        if (searchBox == null || DropdownBorder.Parent is not Visual layout)
            return;

        var center = searchBox.TranslatePoint(new Point(searchBox.Bounds.Width / 2, 0), layout);
        if (center == null)
            return;

        double room = layout.Bounds.Width - SidebarSpacer.Bounds.Width;
        double left = center.Value.X - SidebarSpacer.Bounds.Width - DropdownBorder.Width / 2;
        left = Math.Max(8, Math.Min(left, room - DropdownBorder.Width - 8));

        DropdownBorder.HorizontalAlignment = HorizontalAlignment.Left;
        DropdownBorder.Margin = new Thickness(left, DropdownBorder.Margin.Top, 0, 0);
    }

    /// <summary>
    /// Scrolls the result row at the specified index into view (without moving keyboard focus).
    /// </summary>
    private void ScrollSelectedItemIntoView(int index)
    {
        if (index < 0) return;

        var buttons = this.GetVisualDescendants()
            .OfType<Button>()
            .Where(b => b.Classes.Contains("action-item"))
            .ToList();

        if (index < buttons.Count)
        {
            buttons[index].BringIntoView();
        }
    }

    /// <summary>
    /// Finds the first descendant of a specific type in the visual tree.
    /// </summary>
    private T? FindDescendantOfType<T>() where T : class
    {
        foreach (var descendant in this.GetVisualDescendants())
        {
            if (descendant is T typed)
                return typed;
        }
        return null;
    }
}
