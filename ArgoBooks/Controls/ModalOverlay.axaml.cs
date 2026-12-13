using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using ArgoBooks.Utilities;

namespace ArgoBooks.Controls;

/// <summary>
/// A modal overlay that displays content with a semi-transparent backdrop.
/// </summary>
public partial class ModalOverlay : UserControl
{
    private Panel? _overlayPanel;
    private ContentPresenter? _modalContentPresenter;
    private bool _contentPresented;
    private IInputElement? _focusBeforeOpen;

    #region Styled Properties

    public static readonly StyledProperty<bool> IsOpenProperty =
        AvaloniaProperty.Register<ModalOverlay, bool>(nameof(IsOpen), defaultBindingMode: BindingMode.TwoWay);

    public static readonly StyledProperty<bool> CloseOnBackdropClickProperty =
        AvaloniaProperty.Register<ModalOverlay, bool>(nameof(CloseOnBackdropClick), defaultValue: true);

    public static readonly StyledProperty<bool> CloseOnEscapeProperty =
        AvaloniaProperty.Register<ModalOverlay, bool>(nameof(CloseOnEscape), true);

    public static readonly StyledProperty<bool> TakesFocusProperty =
        AvaloniaProperty.Register<ModalOverlay, bool>(nameof(TakesFocus), true);

    public static readonly StyledProperty<object?> ModalContentProperty =
        AvaloniaProperty.Register<ModalOverlay, object?>(nameof(ModalContent));

    public static readonly StyledProperty<ICommand?> ClosingCommandProperty =
        AvaloniaProperty.Register<ModalOverlay, ICommand?>(nameof(ClosingCommand));

    public static readonly StyledProperty<double> AvailableWidthProperty =
        AvaloniaProperty.Register<ModalOverlay, double>(nameof(AvailableWidth), double.PositiveInfinity);

    public static readonly StyledProperty<double> AvailableHeightProperty =
        AvaloniaProperty.Register<ModalOverlay, double>(nameof(AvailableHeight), double.PositiveInfinity);

    #endregion

    #region Properties

    public bool IsOpen
    {
        get => GetValue(IsOpenProperty);
        set => SetValue(IsOpenProperty, value);
    }

    public bool CloseOnBackdropClick
    {
        get => GetValue(CloseOnBackdropClickProperty);
        set => SetValue(CloseOnBackdropClickProperty, value);
    }

    public bool CloseOnEscape
    {
        get => GetValue(CloseOnEscapeProperty);
        set => SetValue(CloseOnEscapeProperty, value);
    }

    /// <summary>False for a message the user is meant to act around, such as the tutorial pointing at the sidebar, so the modal neither takes focus nor holds Tab.</summary>
    public bool TakesFocus
    {
        get => GetValue(TakesFocusProperty);
        set => SetValue(TakesFocusProperty, value);
    }

    /// <summary>
    /// Gets or sets the modal content. Use ModalOverlay.ModalContent property element syntax in XAML.
    /// </summary>
    public object? ModalContent
    {
        get => GetValue(ModalContentProperty);
        set => SetValue(ModalContentProperty, value);
    }

    /// <summary>
    /// Gets or sets the command to execute when a close is requested (backdrop click or Escape).
    /// If set, this command is executed instead of firing the Closing event and setting IsOpen = false.
    /// The command should handle any confirmation dialogs and set IsOpen = false if appropriate.
    /// </summary>
    public ICommand? ClosingCommand
    {
        get => GetValue(ClosingCommandProperty);
        set => SetValue(ClosingCommandProperty, value);
    }

    /// <summary>
    /// The room inside the content presenter, which already keeps the edge gap from the window. A
    /// modal with a fixed Width or Height binds its MaxWidth/MaxHeight to these so it shrinks instead
    /// of running off a window made smaller than it.
    /// </summary>
    public double AvailableWidth
    {
        get => GetValue(AvailableWidthProperty);
        private set => SetValue(AvailableWidthProperty, value);
    }

    /// <inheritdoc cref="AvailableWidth"/>
    public double AvailableHeight
    {
        get => GetValue(AvailableHeightProperty);
        private set => SetValue(AvailableHeightProperty, value);
    }

    #endregion

    #region Events

    public event EventHandler? Opened;
    public event EventHandler? Closed;
    public event EventHandler<ModalClosingEventArgs>? Closing;

    #endregion

    public ModalOverlay()
    {
        InitializeComponent();
        _overlayPanel = this.FindControl<Panel>("OverlayPanel");
        _modalContentPresenter = this.FindControl<ContentPresenter>("ModalContentPresenter");
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);

        if (IsOpen)
            PresentContent();

        if (_overlayPanel != null)
            _overlayPanel.IsVisible = IsOpen;
    }

    /// <summary>
    /// Hands the content to the presenter the first time the modal opens, and keeps it there after,
    /// so reopening is instant and keeps its state. Until then the content is outside the visual
    /// tree, which spares launch from styling and laying out every modal the app declares.
    /// </summary>
    private void PresentContent()
    {
        if (_contentPresented || _modalContentPresenter == null)
            return;

        _contentPresented = true;
        _modalContentPresenter.Content = ModalContent;
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == IsOpenProperty)
        {
            OnIsOpenChanged(IsOpen);
        }
        else if (change.Property == ModalContentProperty && _contentPresented && _modalContentPresenter != null)
        {
            _modalContentPresenter.Content = ModalContent;
        }
        else if (change.Property == BoundsProperty)
        {
            var gap = _modalContentPresenter?.Margin ?? default;
            AvailableWidth = Math.Max(0, Bounds.Width - gap.Left - gap.Right);
            AvailableHeight = Math.Max(0, Bounds.Height - gap.Top - gap.Bottom);
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);

        if (e.Key == Key.Escape && IsOpen && CloseOnEscape)
        {
            RequestClose();
            e.Handled = true;
        }
        // Cycle only keeps Tab inside once a control in the modal has focus, so Tab from the modal itself steps in to its first control, or its last on Shift+Tab.
        else if (e.Key == Key.Tab && IsOpen && e.Source == _overlayPanel)
        {
            StepIn(e.KeyModifiers);
            e.Handled = true;
        }
    }

    /// <summary>Gives focus to the modal itself rather than to any field in it.</summary>
    public void FocusModal()
    {
        if (IsOpen)
            _overlayPanel?.Focus();
    }

    /// <summary>Focuses the modal's first control, or its last when Shift is held, as Tab into the modal would.</summary>
    public bool StepIn(KeyModifiers modifiers)
    {
        if (!IsOpen || _modalContentPresenter == null)
            return false;

        var target = (modifiers & KeyModifiers.Shift) != 0
            ? FocusManager.FindLastFocusableElement(_modalContentPresenter)
            : FocusManager.FindFirstFocusableElement(_modalContentPresenter);
        return target?.Focus(NavigationMethod.Tab, modifiers) == true;
    }

    private void OnIsOpenChanged(bool isOpen)
    {
        if (isOpen)
            PresentContent();

        if (_overlayPanel != null)
            _overlayPanel.IsVisible = isOpen;

        if (isOpen)
        {
            _focusBeforeOpen = TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement();
            if (TakesFocus)
                TakeFocus();
            Opened?.Invoke(this, EventArgs.Empty);
        }
        else
        {
            Closed?.Invoke(this, EventArgs.Empty);
            if (TakesFocus)
                ReturnFocus();
        }
    }

    /// <summary>Moves focus into the modal, so Escape and Enter act on it and not on the screen behind.</summary>
    private void TakeFocus()
    {
        // Posted, because the modal is only laid out after this change, and a control not yet shown cannot take focus.
        Dispatcher.UIThread.Post(() =>
        {
            if (!IsOpen || _overlayPanel is not { IsEffectivelyVisible: true } panel)
                return;

            // A field the modal's own code focused while it opened keeps that focus.
            if (TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is Visual focused
                && panel.IsVisualAncestorOf(focused))
                return;

            panel.Focus();
        }, DispatcherPriority.Loaded);
    }

    /// <summary>Hands focus back to a modal still open beneath this one, or else to the app shell so its shortcuts work again.</summary>
    private void ReturnFocus()
    {
        var previous = _focusBeforeOpen;
        _focusBeforeOpen = null;

        if (previous is InputElement { IsEffectivelyVisible: true, IsEffectivelyEnabled: true } element
            && element.GetVisualAncestors().OfType<ModalOverlay>().Any(m => m != this && m.IsOpen))
        {
            Dispatcher.UIThread.Post(() => element.Focus(), DispatcherPriority.Background);
            return;
        }

        // A modal opened alongside another, or from inside a web view, remembers nothing in the one beneath it, which still needs focus.
        if (TopLevel.GetTopLevel(this) is { } top && FindTopmost(top, except: this) is { } beneath)
        {
            beneath.TakeFocus();
            return;
        }

        ModalHelper.ReturnFocusToAppShell(this);
    }

    /// <summary>The open modal drawn above the others, which is the last one in the window's visual tree.</summary>
    public static ModalOverlay? FindTopmost(TopLevel top, ModalOverlay? except = null) =>
        top.GetVisualDescendants().OfType<ModalOverlay>().LastOrDefault(m => m != except && m.IsOpen && m.TakesFocus && m.IsEffectivelyVisible);

    private void OnBackdropPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (CloseOnBackdropClick)
            RequestClose();
    }

    public void RequestClose()
    {
        // If a ClosingCommand is set, use it instead of the event
        // The command is responsible for handling confirmation and setting IsOpen = false
        if (ClosingCommand != null)
        {
            if (ClosingCommand.CanExecute(null))
                ClosingCommand.Execute(null);
            return;
        }

        // Fallback to existing event-based behavior
        var args = new ModalClosingEventArgs();
        Closing?.Invoke(this, args);

        if (!args.Cancel)
            IsOpen = false;
    }
}

public class ModalClosingEventArgs : EventArgs
{
    public bool Cancel { get; set; }
}
