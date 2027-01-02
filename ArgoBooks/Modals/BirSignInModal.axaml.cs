using ArgoBooks.ViewModels;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;

namespace ArgoBooks.Modals;

/// <summary>The sign-in a company with BIR users asks for as it opens.</summary>
public partial class BirSignInModal : UserControl
{
    private BirSignInModalViewModel? _subscribed;

    public BirSignInModal()
    {
        InitializeComponent();
    }

    protected override void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        if (DataContext is BirSignInModalViewModel vm && _subscribed == null)
        {
            _subscribed = vm;
            vm.FocusPasswordRequested += OnFocusPasswordRequested;
        }
    }

    protected override void OnUnloaded(RoutedEventArgs e)
    {
        base.OnUnloaded(e);
        if (_subscribed != null)
        {
            _subscribed.FocusPasswordRequested -= OnFocusPasswordRequested;
            _subscribed = null;
        }
    }

    private void OnFocusPasswordRequested(object? sender, EventArgs e)
    {
        Dispatcher.UIThread.Post(() =>
        {
            TextBox? box = _subscribed?.ShowsNewPassword == true ? NewPasswordTextBox : PasswordTextBox;
            if (box == null)
                return;
            box.Focus();
            box.CaretIndex = box.Text?.Length ?? 0;
        }, DispatcherPriority.Background);
    }

    private void PasswordTextBox_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && DataContext is BirSignInModalViewModel vm)
        {
            vm.SignInCommand.Execute(null);
            e.Handled = true;
        }
    }

    private void ConfirmTextBox_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && DataContext is BirSignInModalViewModel vm)
        {
            vm.SaveNewPasswordCommand.Execute(null);
            e.Handled = true;
        }
    }
}
