using ArgoBooks.Mobile.UI.Controls;
using Avalonia.Markup.Xaml;

namespace ArgoBooks.Mobile.UI.Features.More;

public partial class ActivityPage : DetailPage
{
    public ActivityPage() : this(new ActivityViewModel())
    {
    }

    public ActivityPage(ActivityViewModel model)
    {
        DataContext = model;
        AvaloniaXamlLoader.Load(this);
    }

    private void OnNoticeDismissed(object? sender, EventArgs e)
    {
        if (sender is Banner { DataContext: ActivityNotice notice } && DataContext is ActivityViewModel model)
            _ = model.DismissNoticeAsync(notice.Notice);
    }
}
