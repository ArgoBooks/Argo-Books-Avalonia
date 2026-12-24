using ArgoBooks.Mobile.UI.Controls;
using Avalonia.Controls;
using Avalonia.Input.TextInput;
using Avalonia.Markup.Xaml;

namespace ArgoBooks.Mobile.UI.Features.Onboarding;

public partial class PairingPage : DetailPage
{
    public PairingPage() : this(new PairingViewModel())
    {
    }

    public PairingPage(PairingViewModel model)
    {
        DataContext = model;
        AvaloniaXamlLoader.Load(this);
        var box = this.FindControl<TextBox>("CodeBox");
        if (box is not null)
        {
            TextInputOptions.SetUppercase(box, true);
            TextInputOptions.SetShowSuggestions(box, false);
            TextInputOptions.SetReturnKeyType(box, TextInputReturnKeyType.Done);
            box.KeyDown += (_, e) =>
            {
                if (e.Key == Avalonia.Input.Key.Enter && model.SubmitCodeCommand.CanExecute(null))
                    model.SubmitCodeCommand.Execute(null);
            };
        }
        model.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(PairingViewModel.Stage) && model.IsCode)
                Avalonia.Threading.Dispatcher.UIThread.Post(() => box?.Focus());
        };
    }
}
