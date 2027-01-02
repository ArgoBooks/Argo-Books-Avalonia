namespace ArgoBooks.ViewModels;

public partial class SalesTaxModalsViewModel
{
    /// <summary>The window that voids a posted invoice or expense of a Philippine company with registered books.</summary>
    public BirVoidModalViewModel BirVoid { get; } = new();

    /// <summary>Whether the void window is open, here so that closing the company's windows closes it too.</summary>
    public bool IsBirVoidOpen
    {
        get => BirVoid.IsOpen;
        set => BirVoid.IsOpen = value;
    }
}
