namespace ArgoBooks.ViewModels;

public partial class MainWindowViewModel
{
    /// <summary>The sign-in a Philippine company with a user per person asks for as it opens.</summary>
    public BirSignInModalViewModel BirSignInModal { get; } = new();
}
