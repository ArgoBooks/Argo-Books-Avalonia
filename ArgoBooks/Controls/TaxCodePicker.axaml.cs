using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;

namespace ArgoBooks.Controls;

/// <summary>A searchable list of the company's tax codes, each shown with its treatment, ending with a way to add a code of its own.</summary>
public partial class TaxCodePicker : UserControl
{
    public static readonly StyledProperty<ICommand?> AddCodeCommandProperty =
        AvaloniaProperty.Register<TaxCodePicker, ICommand?>(nameof(AddCodeCommand));

    /// <summary>Opens the add-a-code form; the picker offers no "Add a code" entry without one.</summary>
    public ICommand? AddCodeCommand
    {
        get => GetValue(AddCodeCommandProperty);
        set => SetValue(AddCodeCommandProperty, value);
    }

    public TaxCodePicker()
    {
        InitializeComponent();
    }
}
