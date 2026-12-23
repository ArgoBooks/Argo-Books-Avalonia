using Avalonia;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace ArgoBooks.Mobile.UI.Features.Onboarding;

public partial class LockPage : UserControl
{
    private bool _prompted;

    public LockPage() : this(new LockViewModel())
    {
    }

    public LockPage(LockViewModel model)
    {
        DataContext = model;
        AvaloniaXamlLoader.Load(this);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (_prompted || DataContext is not LockViewModel model)
            return;
        _prompted = true;
        Avalonia.Threading.Dispatcher.UIThread.Post(() => _ = model.PromptAsync());
    }
}
