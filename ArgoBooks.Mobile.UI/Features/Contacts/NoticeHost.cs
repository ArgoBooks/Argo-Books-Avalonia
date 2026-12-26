using System.Windows.Input;
using ArgoBooks.Mobile.UI.Controls;
using Avalonia;
using Avalonia.Controls;

namespace ArgoBooks.Mobile.UI.Features.Contacts;

/// <summary>Shows the sync banner for a contacts screen, building a fresh banner whenever the notice changes so a dismissed one never sticks.</summary>
public sealed class NoticeHost : Decorator
{
    public static readonly StyledProperty<ContactsNotice?> NoticeProperty =
        AvaloniaProperty.Register<NoticeHost, ContactsNotice?>(nameof(Notice));

    public static readonly StyledProperty<ICommand?> ActionCommandProperty =
        AvaloniaProperty.Register<NoticeHost, ICommand?>(nameof(ActionCommand));

    public static readonly StyledProperty<ICommand?> DismissCommandProperty =
        AvaloniaProperty.Register<NoticeHost, ICommand?>(nameof(DismissCommand));

    public NoticeHost()
    {
        IsVisible = false;
    }

    public ContactsNotice? Notice
    {
        get => GetValue(NoticeProperty);
        set => SetValue(NoticeProperty, value);
    }

    public ICommand? ActionCommand
    {
        get => GetValue(ActionCommandProperty);
        set => SetValue(ActionCommandProperty, value);
    }

    public ICommand? DismissCommand
    {
        get => GetValue(DismissCommandProperty);
        set => SetValue(DismissCommandProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == NoticeProperty)
            Show(Notice);
        else if (change.Property == ActionCommandProperty && Child is Banner banner)
            banner.Command = ActionCommand;
    }

    private void Show(ContactsNotice? notice)
    {
        if (notice is null)
        {
            Child = null;
            IsVisible = false;
            return;
        }
        var banner = new Banner
        {
            Text = notice.Text,
            Kind = notice.Tone,
            Icon = notice.Icon,
            ActionText = notice.ActionText,
            CanDismiss = notice.CanDismiss,
            Command = ActionCommand
        };
        banner.Dismissed += (_, _) =>
        {
            IsVisible = false;
            DismissCommand?.Execute(null);
        };
        Child = banner;
        IsVisible = true;
    }
}
