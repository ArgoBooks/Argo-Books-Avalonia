using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Interactivity;
using Avalonia.Threading;
using ArgoBooks.Controls;
using ArgoBooks.Core.Services;
using ArgoBooks.Helpers;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using ArgoBooks.ViewModels;
using System.ComponentModel;
using Avalonia.VisualTree;

namespace ArgoBooks.Views;

/// <summary>
/// The main application window with custom chrome and state persistence.
/// </summary>
public partial class MainWindow : Window
{
    static MainWindow()
    {
        // A drop-down menu opens in its own pop-up window, where Tab only goes round its items, so Tab closes it and moves on from the button that opened it.
        KeyDownEvent.AddClassHandler<MenuFlyoutPresenter>(LeaveMenuOnTab);
        KeyboardNavigation.TabOnceActiveElementProperty.Changed.AddClassHandler<TabControl>(KeepTabStripOnItsOwnTab);
    }

    /// <summary>Works around Avalonia issue 22003, where a tab strip remembers a control from the tab's page and Tab then skips the strip and the page controls before it.</summary>
    private static void KeepTabStripOnItsOwnTab(TabControl tabs, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.NewValue is not Control remembered || tabs.IndexFromContainer(remembered) >= 0)
            return;

        KeyboardNavigation.SetTabOnceActiveElement(tabs, tabs.ContainerFromIndex(tabs.SelectedIndex));
    }

    private static void LeaveMenuOnTab(MenuFlyoutPresenter menu, KeyEventArgs e)
    {
        if (e.Key != Key.Tab)
            return;

        var top = GetTopLevel(menu);
        var window = top is PopupRoot popup ? popup.ParentTopLevel : top;
        var direction = (e.KeyModifiers & KeyModifiers.Shift) != 0 ? NavigationDirection.Previous : NavigationDirection.Next;

        menu.Close();
        e.Handled = true;
        Dispatcher.UIThread.Post(() => window?.FocusManager?.TryMoveFocus(direction));
    }

    public MainWindow()
    {
        InitializeComponent();
        Utilities.AppWindowIcon.Apply(this);
        RightToLeftLayout.Follow(this);

        // Count input for the session's active time. Tunnelling, so a click or key press still registers when a child control handles it and the event never bubbles back up here.
        AddHandler(KeyDownEvent, OnAnyInput, RoutingStrategies.Tunnel);
        AddHandler(PointerPressedEvent, OnAnyInput, RoutingStrategies.Tunnel);

        AddHandler(KeyDownEvent, BlockKeysWhileLoading, RoutingStrategies.Tunnel);
        AddHandler(TextInputEvent, BlockKeysWhileLoading, RoutingStrategies.Tunnel);

        // Subscribe to DataContext changes to ensure content is set
        DataContextChanged += OnDataContextChanged;

        // Set up window drag behavior for custom title bar
        var dragRegion = this.FindControl<Border>("DragRegion");
        var titleBar = this.FindControl<Border>("TitleBar");

        if (titleBar != null)
        {
            titleBar.PointerPressed += OnTitleBarPointerPressed;
        }

        if (dragRegion != null)
        {
            dragRegion.PointerPressed += OnTitleBarPointerPressed;
        }


        AddHandler(GotFocusEvent, ClosePopupsLeftByTab, RoutingStrategies.Bubble, handledEventsToo: true);
        // Runs even after the loading screen's key block has handled Tab, since it is what moves Tab onto that screen.
        AddHandler(KeyDownEvent, StepIntoModalOnTab, RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(GotFocusEvent, (_, _) => _lastFocused = FocusManager?.GetFocusedElement(), RoutingStrategies.Bubble, handledEventsToo: true);
        Activated += RestoreFocusAfterActivation;

        ApplyZoom();
        ZoomService.Instance.ZoomChanged += OnZoomChanged;

        // Subscribe to window events for state persistence
        Opened += OnWindowOpened;
        Closing += OnWindowClosing;
        PositionChanged += OnPositionChanged;
        SizeChanged += OnWindowSizeChanged;

        // Update maximize/restore icon whenever the window state changes (e.g., drag-to-restore)
        PropertyChanged += (_, e) =>
        {
            if (e.Property == WindowStateProperty)
                UpdateMaximizeIcon();
        };

        ConfigureMacOsChrome();
    }

    /// <summary>
    /// Swaps the custom Windows-style chrome for the native macOS title bar.
    ///
    /// The caption buttons this window draws are Windows through and through: right
    /// aligned, 46x30, a rectangle for maximise and the Windows accent red on close
    /// hover. On macOS the same three actions belong in traffic lights at the top left,
    /// so rather than restyling the custom buttons per platform this hands the job back
    /// to AppKit, which also restores double-click-to-zoom and the green fullscreen
    /// button for free.
    ///
    /// Hiding the custom title bar costs nothing: Title is already bound to WindowTitle
    /// ("Company - Argo Books"), which is exactly what the native bar renders.
    /// </summary>
    private void ConfigureMacOsChrome()
    {
        if (!OperatingSystem.IsMacOS())
            return;

        ExtendClientAreaToDecorationsHint = false;
        WindowDecorations = WindowDecorations.Full;

        if (this.FindControl<Border>("TitleBar") is { } titleBar)
            titleBar.IsVisible = false;

        if (this.FindControl<StackPanel>("WindowControls") is { } windowControls)
            windowControls.IsVisible = false;

        // With no custom title bar to stay clear of, the dialogs cover the whole window.
        if (this.FindControl<Panel>("OverlayLayer") is { } overlayLayer)
            overlayLayer.Margin = default;
    }


    private void MinimizeButton_Click(object? sender, RoutedEventArgs e)
    {
        WindowState = WindowState.Minimized;
    }

    /// <summary>
    /// What to return to when leaving fullscreen. Maximized rather than Normal by
    /// default: dropping out of fullscreen into a small floating window reads as the
    /// app having resized itself.
    /// </summary>
    private WindowState _preFullScreenState = WindowState.Maximized;

    /// <summary>
    /// Runs ahead of every key press and click purely to timestamp it. Deliberately does
    /// nothing else and never marks the event handled, so it cannot alter what the input
    /// actually does.
    /// </summary>
    private static void OnAnyInput(object? sender, RoutedEventArgs e)
    {
        App.TelemetryManager?.MarkActivity();
    }

    /// <summary>
    /// Stops key presses and typing while the loading overlay is up. The overlay only stops clicks,
    /// so keys still reached whatever had focus beneath it: an undo shortcut or a field could change
    /// the company while a save before closing ran, and the change was then closed away unsaved.
    /// The dialogs drawn above the overlay keep their keys.
    /// </summary>
    private void BlockKeysWhileLoading(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel { IsLoading: true })
            return;

        // The loading screen's own Cancel button keeps its keys too, so Enter and Space can press it.
        if (e.Source is Visual { IsEffectivelyVisible: true } source
            && (source.FindAncestorOfType<Modals.ConfirmationDialog>(includeSelf: true) != null
                || source.FindAncestorOfType<Modals.UnsavedChangesDialog>(includeSelf: true) != null
                || source == LoadingOverlay || LoadingOverlay.IsVisualAncestorOf(source)))
            return;

        e.Handled = true;
    }

    /// <summary>
    /// F11 toggles fullscreen; Escape leaves it, but only when nothing else wanted the
    /// key first.
    /// Ctrl with plus, minus or 0 changes the zoom from Settings.
    ///
    /// The window draws its own chrome, so fullscreen is the only way to get the app
    /// edge to edge with nothing above it.
    ///
    /// Escape is shared with every modal and with the expanded-chart overlay, which both
    /// close on it. Two guards keep this from stealing it: the event is ignored once
    /// something has marked it handled, and any open <see cref="ModalOverlay"/> blocks it
    /// outright. The second guard matters because a modal only sees the key while it
    /// holds focus, so focus sitting elsewhere would otherwise let Escape drop the
    /// window out of fullscreen with a dialog still on screen.
    /// </summary>
    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.F11)
        {
            ToggleFullScreen();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape
                 && !e.Handled
                 && WindowState == WindowState.FullScreen
                 && !IsAnyModalOpen())
        {
            ToggleFullScreen();
            e.Handled = true;
        }
        else if (!e.Handled && e.KeyModifiers.HasCommand())
        {
            switch (e.Key)
            {
                case Key.OemPlus or Key.Add:
                    ZoomService.Instance.ZoomIn();
                    e.Handled = true;
                    break;
                case Key.OemMinus or Key.Subtract:
                    ZoomService.Instance.ZoomOut();
                    e.Handled = true;
                    break;
                case Key.D0 or Key.NumPad0:
                    ZoomService.Instance.Reset();
                    e.Handled = true;
                    break;
            }
        }

        base.OnKeyDown(e);
    }

    private void OnZoomChanged(object? sender, EventArgs e) => ApplyZoom();

    private void ApplyZoom()
    {
        var scale = ZoomService.Instance.Scale;
        ZoomRoot.LayoutTransform = new ScaleTransform(scale, scale);
    }

    /// <summary>Closes a pop-up when Tab takes focus out of it and the control it drops from, as a click outside it already does.</summary>
    private IInputElement? _lastFocused;

    /// <summary>Gives focus back after a file picker, which Avalonia cannot do while the button that opened it is disabled by its still-running command.</summary>
    private void RestoreFocusAfterActivation(object? sender, EventArgs e) =>
        Dispatcher.UIThread.Post(() =>
        {
            var current = FocusManager?.GetFocusedElement();
            if ((current != null && current != this) || _lastFocused is not InputElement { IsEffectivelyVisible: true } last)
                return;

            if (last.IsEffectivelyEnabled)
            {
                last.Focus();
                return;
            }

            void OnEnabled(object? s, AvaloniaPropertyChangedEventArgs change)
            {
                if (change.Property != IsEffectivelyEnabledProperty || !last.IsEffectivelyEnabled)
                    return;
                last.PropertyChanged -= OnEnabled;
                var now = FocusManager?.GetFocusedElement();
                if (now == null || now == this)
                    last.Focus();
            }
            last.PropertyChanged += OnEnabled;
        }, DispatcherPriority.Input);

    private void ClosePopupsLeftByTab(object? sender, FocusChangedEventArgs e)
    {
        if (e.NavigationMethod != NavigationMethod.Tab || e.NewFocusedElement is not Visual target)
            return;

        foreach (var popup in this.GetVisualDescendants().OfType<Popup>().Where(p => p.IsOpen && p.IsLightDismissEnabled).ToList())
        {
            var owner = popup.GetVisualParent();
            if (owner != null && owner.IsVisualAncestorOf(target))
                continue;
            if (popup.Child is { } child && (child == target || child.IsVisualAncestorOf(target)))
                continue;

            popup.SetCurrentValue(Popup.IsOpenProperty, false);
        }
    }

    /// <summary>Sends Tab to the loading screen while it shows, and into the open modal when nothing has focus, as after a web view held the keyboard.</summary>
    private void StepIntoModalOnTab(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Tab)
            return;

        var focused = FocusManager?.GetFocusedElement();

        // A modal or menu closing as loading starts can hand focus back behind the screen, so Tab goes to its Cancel button from wherever focus is.
        if (LoadingOverlay.IsVisible)
        {
            if (focused is not Visual visual || visual == LoadingOverlay || !LoadingOverlay.IsVisualAncestorOf(visual))
                e.Handled = TabIntoLoadingOverlay();
            return;
        }

        if ((focused == null || focused == this) && ModalOverlay.FindTopmost(this) is { } modal)
            e.Handled = modal.StepIn(e.KeyModifiers);
    }

    private IInputElement? _focusBeforeLoading;

    /// <summary>Tab onto the loading screen highlights its Cancel button, when it has one.</summary>
    private bool TabIntoLoadingOverlay() =>
        LoadingCancelButton.IsVisible ? LoadingCancelButton.Focus(NavigationMethod.Tab) : LoadingOverlay.Focus();

    private void OnLoadingChanged(MainWindowViewModel viewModel, string? property)
    {
        if (!viewModel.IsLoading && property != nameof(MainWindowViewModel.IsLoading))
            return;

        if (viewModel.IsLoading)
        {
            var focused = FocusManager?.GetFocusedElement();
            if (focused != LoadingOverlay && (focused is not Visual visual || !LoadingOverlay.IsVisualAncestorOf(visual)))
                _focusBeforeLoading = focused;
            // The screen itself takes focus, with nothing highlighted, so keys stop reaching what is behind it. Posted, because it is only laid out after it is shown.
            Dispatcher.UIThread.Post(() =>
            {
                if (!viewModel.IsLoading)
                    return;

                var current = FocusManager?.GetFocusedElement() as Visual;
                if (current == null || (current != LoadingOverlay && !LoadingOverlay.IsVisualAncestorOf(current)))
                    LoadingOverlay.Focus();
            }, DispatcherPriority.Loaded);
            return;
        }

        var previous = _focusBeforeLoading;
        _focusBeforeLoading = null;
        Dispatcher.UIThread.Post(() =>
        {
            // Focus the user has already moved somewhere else stays there.
            if (FocusManager?.GetFocusedElement() is Visual { IsEffectivelyVisible: true } current && current != this)
                return;

            if (previous is InputElement { IsEffectivelyVisible: true, IsEffectivelyEnabled: true } element)
                element.Focus();
            else
                Utilities.ModalHelper.ReturnFocusToAppShell(this);
        }, DispatcherPriority.Background);
    }

    private bool IsAnyModalOpen() =>
        this.GetVisualDescendants().OfType<ModalOverlay>().Any(m => m.IsOpen);

    private void ToggleFullScreen()
    {
        if (WindowState == WindowState.FullScreen)
        {
            WindowState = _preFullScreenState;
        }
        else
        {
            // Minimized is never worth returning to, so it falls back to Maximized.
            _preFullScreenState = WindowState == WindowState.Minimized
                ? WindowState.Maximized
                : WindowState;
            WindowState = WindowState.FullScreen;
        }

        UpdateMaximizeIcon();
    }

    private void MaximizeButton_Click(object? sender, RoutedEventArgs e)
    {
        WindowState = WindowState == WindowState.Maximized
            ? WindowState.Normal
            : WindowState.Maximized;
        UpdateMaximizeIcon();
    }

    private void UpdateMaximizeIcon()
    {
        var maximizeRect = this.FindControl<Border>("MaximizeRect");
        var restoreIcon = this.FindControl<Canvas>("RestoreIcon");
        if (maximizeRect == null || restoreIcon == null) return;

        // FullScreen counts as filling the screen, so the chrome shows "restore" there too.
        var fillsScreen = WindowState is WindowState.Maximized or WindowState.FullScreen;
        maximizeRect.IsVisible = !fillsScreen;
        restoreIcon.IsVisible = fillsScreen;
    }

    private void CloseButton_Click(object? sender, RoutedEventArgs e)
    {
        Close();
    }

    private void OnTitleBarPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            // Double-click to maximize/restore
            if (e.ClickCount == 2)
            {
                WindowState = WindowState == WindowState.Maximized
                    ? WindowState.Normal
                    : WindowState.Maximized;
            }
            else
            {
                // Single click to start drag
                BeginMoveDrag(e);
            }
        }
    }

    private void OnWindowOpened(object? sender, EventArgs e)
    {
        // Restore window position if saved
        if (DataContext is MainWindowViewModel viewModel)
        {
            // Loaded again, not only before the window was built: showing it centers it, and
            // OnPositionChanged can record that over the saved position before this runs.
            viewModel.LoadWindowState();
            RecordNormalSize(viewModel);

            // Apply saved position if valid
            if (viewModel is { WindowLeft: >= 0, WindowTop: >= 0 })
            {
                var screens = Screens;
                var savedBounds = new PixelRect(
                    (int)viewModel.WindowLeft,
                    (int)viewModel.WindowTop,
                    (int)viewModel.WindowWidth,
                    (int)viewModel.WindowHeight);

                // Check if saved position is visible on any screen
                bool isVisible = false;
                foreach (var screen in screens.All)
                {
                    if (screen.WorkingArea.Intersects(savedBounds))
                    {
                        isVisible = true;
                        break;
                    }
                }

                if (isVisible)
                {
                    Position = new PixelPoint((int)viewModel.WindowLeft, (int)viewModel.WindowTop);
                }
            }
        }
    }

    private bool _isClosingConfirmed;

    // Set once shutdown starts. The telemetry upload can take seconds on a slow connection,
    // and a second click on X meanwhile would end the session and upload everything again.
    private bool _isEndingSession;

    private static CompanyUse CurrentCompanyUse()
    {
        var manager = App.CompanyManager;
        var data = manager?.CompanyData;
        if (manager == null || data == null || !manager.IsCompanyOpen)
        {
            return App.SettingsService?.GlobalSettings.RecentCompanies.Count > 0
                ? CompanyUse.NoneOpen
                : CompanyUse.NeverHadOne;
        }

        // The sample company's records are not the person's own.
        if (manager.IsSampleCompany)
            return CompanyUse.OpenAndEmpty;

        return data.Expenses.Count > 0 || data.Revenues.Count > 0 || data.Invoices.Count > 0
            ? CompanyUse.OpenWithRecords
            : CompanyUse.OpenAndEmpty;
    }

    private async void OnWindowClosing(object? sender, WindowClosingEventArgs e)
    {
        try
        {
            // If we've already confirmed closing and done telemetry upload, just save window state
            if (_isClosingConfirmed)
            {
                SaveWindowState();
                return;
            }

            if (_isEndingSession)
            {
                e.Cancel = true;
                return;
            }

            // Someone leaving without having recorded anything is asked, once, what they were hoping to do. Only when a person closes the window: a shutdown must not wait on a question.
            if (e.CloseReason == WindowCloseReason.WindowClosing
                && TutorialService.Instance.ShouldAskOnExit(CurrentCompanyUse()))
            {
                e.Cancel = true;
                await TutorialService.Instance.AskExitSurveyAsync();
                Close();
                return;
            }

            // Check for unsaved changes in the reports page first
            if (App.HasReportsPageUnsavedChanges)
            {
                e.Cancel = true;

                var shouldContinue = await App.ConfirmReportsUnsavedChangesAsync();
                if (!shouldContinue)
                {
                    return; // User cancelled, don't close
                }

                // User confirmed, check for other unsaved changes before closing
                var hasAppUnsavedChanges = App.HasUnsavedCompanyChanges;
                if (!hasAppUnsavedChanges)
                {
                    // No other unsaved changes, do telemetry upload and close
                    await EndTelemetryAndCloseAsync();
                    return;
                }
                // Fall through to handle app-level unsaved changes
            }

            var hasUnsavedChanges = App.HasUnsavedCompanyChanges;
            if (hasUnsavedChanges)
            {
                // Cancel the close event to show dialog
                e.Cancel = true;

                if (DataContext is MainWindowViewModel { UnsavedChangesDialogViewModel: not null } viewModel)
                {
                    var result = await viewModel.UnsavedChangesDialogViewModel.ShowAsync(
                        "Unsaved Changes".Translate(),
                        "You have unsaved changes. Would you like to save them before closing?".Translate());

                    switch (result)
                    {
                        case UnsavedChangesResult.Save:
                            // Save and close. The overlay stays up until the window has closed, so
                            // nothing can be edited after the save and then lost with the window.
                            viewModel.ShowLoading("Saving...".Translate());
                            try
                            {
                                if (App.CompanyManager != null)
                                {
                                    // Sample company cannot be saved directly - redirect to Save As
                                    if (App.CompanyManager.IsSampleCompany)
                                    {
                                        var saved = await App.SaveCompanyAsFromWindowAsync();
                                        if (!saved) return; // User cancelled Save As, don't close
                                    }
                                    else
                                    {
                                        try
                                        {
                                            var saved = await App.SaveCompanyWithSecurityGuidanceAsync();
                                            if (!saved) return; // User cancelled the blocked-save dialog, don't close
                                        }
                                        catch (Exception ex)
                                        {
                                            // Staying open keeps the changes; closing would discard them.
                                            viewModel.HideLoading();
                                            App.ErrorLogger?.LogError(ex, Core.Models.Telemetry.ErrorCategory.FileSystem, "Save before closing failed");
                                            await App.ShowWarningDialogAsync(
                                                "Could Not Save".Translate(),
                                                App.KnownSaveErrorMessage(ex) ?? "Your changes could not be saved, so the company is still open with them. {0}".TranslateFormat(ErrorText.For(ex)));
                                            return;
                                        }
                                    }
                                }
                                await EndTelemetryAndCloseAsync();
                            }
                            finally
                            {
                                viewModel.HideLoading();
                            }
                            break;

                        case UnsavedChangesResult.DontSave:
                            // Close without saving
                            await EndTelemetryAndCloseAsync();
                            break;

                        case UnsavedChangesResult.Cancel:
                        case UnsavedChangesResult.None:
                            // Don't close
                            break;
                    }
                }
            }
            else
            {
                // No unsaved changes, do telemetry upload and close
                e.Cancel = true;
                await EndTelemetryAndCloseAsync();
            }
        }
        catch (Exception ex)
        {
            // Cancel close to prevent data loss if an error occurred during the closing logic
            e.Cancel = true;
            App.ErrorLogger?.LogError(ex, Core.Models.Telemetry.ErrorCategory.UI, "OnWindowClosing");
        }
    }

    /// <summary>
    /// Ends the telemetry session, waits for upload to complete, then closes the window.
    /// </summary>
    private async Task EndTelemetryAndCloseAsync()
    {
        _isEndingSession = true;
        SaveWindowState();
        if (App.TelemetryManager != null)
        {
            await App.TelemetryManager.EndSessionAsync();
        }

        await App.SignOutOfBirAsync();

        // Saves write the file in the background, and exiting would cut one off part-way.
        if (App.CompanyManager != null)
        {
            await App.CompanyManager.WaitForSaveToFinishAsync();
        }
        _isClosingConfirmed = true;
        Close();
    }

    private void SaveWindowState()
    {
        if (DataContext is MainWindowViewModel viewModel)
        {
            // Only save position if not maximized
            if (WindowState == WindowState.Normal)
            {
                viewModel.WindowLeft = Position.X;
                viewModel.WindowTop = Position.Y;
            }

            viewModel.SaveWindowState();
        }
    }

    /// <summary>
    /// Puts back the saved size. Runs before the window is shown so it opens at that size rather
    /// than resizing in front of the user.
    ///
    /// A maximized window is left to take its size from the screen. Avalonia treats an explicit
    /// Width as a layout constraint rather than a hint, so a width saved on a wider screen would
    /// lay the page out to that width inside a narrower window, and everything past the window's
    /// edge would be cut off until something forced a fresh layout. The size is clamped to the
    /// screen for the same reason. The layout bug is https://github.com/AvaloniaUI/Avalonia/issues/22283,
    /// fixed by https://github.com/AvaloniaUI/Avalonia/pull/22284; the clamp stays useful after it ships.
    /// </summary>
    private void ApplyRestoredSize(MainWindowViewModel viewModel)
    {
        if (viewModel.WindowState == WindowState.Maximized)
            return;

        var screen = viewModel is { WindowLeft: >= 0, WindowTop: >= 0 }
            ? Screens.ScreenFromPoint(new PixelPoint((int)viewModel.WindowLeft, (int)viewModel.WindowTop))
            : null;
        screen ??= Screens.Primary;

        var maxWidth = screen != null
            ? Math.Max(MinWidth, screen.WorkingArea.Width / screen.Scaling)
            : double.PositiveInfinity;
        var maxHeight = screen != null
            ? Math.Max(MinHeight, screen.WorkingArea.Height / screen.Scaling)
            : double.PositiveInfinity;

        Width = Math.Clamp(viewModel.WindowWidth, MinWidth, maxWidth);
        Height = Math.Clamp(viewModel.WindowHeight, MinHeight, maxHeight);
    }

    private void OnWindowSizeChanged(object? sender, SizeChangedEventArgs e) =>
        RecordNormalSize(DataContext as MainWindowViewModel);

    /// <summary>
    /// Keeps the size the window has while it is not maximized, which is the one worth restoring.
    /// Recording a maximized window's size would make it the size the next start asks for.
    /// </summary>
    private void RecordNormalSize(MainWindowViewModel? viewModel)
    {
        if (viewModel == null || WindowState != WindowState.Normal)
            return;

        if (ClientSize.Width > 0 && ClientSize.Height > 0)
        {
            viewModel.WindowWidth = ClientSize.Width;
            viewModel.WindowHeight = ClientSize.Height;
        }
    }

    private void OnPositionChanged(object? sender, PixelPointEventArgs e)
    {
        // Update position in view model when window moves (if not maximized)
        if (DataContext is MainWindowViewModel viewModel && WindowState == WindowState.Normal)
        {
            viewModel.WindowLeft = e.Point.X;
            viewModel.WindowTop = e.Point.Y;
        }
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        // Manually set the content when DataContext changes to work around binding timing issues
        if (DataContext is MainWindowViewModel viewModel)
        {
            ApplyRestoredSize(viewModel);

            // Subscribe to property changes to update content when CurrentView changes
            viewModel.PropertyChanged += OnViewModelPropertyChanged;

            // Set initial content
            UpdateMainContent(viewModel.CurrentView);
        }
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainWindowViewModel.CurrentView) && DataContext is MainWindowViewModel viewModel)
        {
            UpdateMainContent(viewModel.CurrentView);
        }
        else if (e.PropertyName is nameof(MainWindowViewModel.IsLoading) or nameof(MainWindowViewModel.IsLoadingCancellable)
                 && DataContext is MainWindowViewModel loadingViewModel)
        {
            OnLoadingChanged(loadingViewModel, e.PropertyName);
        }
    }

    private void UpdateMainContent(object? content)
    {
        var contentControl = this.FindControl<ContentControl>("MainContent");
        if (contentControl != null && content != null)
        {
            contentControl.Content = content;
        }
    }
}
