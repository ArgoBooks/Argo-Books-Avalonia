using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace ArgoBooks.Mobile.UI.Features.Invoices;

public partial class OptionSheet : ItemsControl
{
    public OptionSheet() => AvaloniaXamlLoader.Load(this);
}
