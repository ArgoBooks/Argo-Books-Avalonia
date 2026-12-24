using ArgoBooks.Mobile.UI.Navigation;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace ArgoBooks.Mobile.UI.Features.Transactions;

/// <summary>Receipt photos on black, pinch or double-tap to zoom, swipe between pages; any feature opens it with the "viewer" route.</summary>
public partial class ViewerPage : UserControl
{
    public ViewerPage() : this(new ViewerViewModel([]))
    {
    }

    public ViewerPage(ViewerViewModel model)
    {
        DataContext = model;
        AvaloniaXamlLoader.Load(this);
        if (this.FindControl<ZoomImage>("Photo") is { } photo)
            photo.Swiped += (_, step) => model.Show(model.Index + step);
    }

    public ViewerViewModel Model => (ViewerViewModel)DataContext!;

    internal static ViewerPage Create(RouteRequest request) => new(ViewerViewModel.From(request));
}
