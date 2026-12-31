namespace ArgoBooks.ViewModels;

public partial class MainWindowViewModel
{
    // These sit over the welcome screen, since the client list takes its place when an accountant starts the app.
    public AccountantClientsModalViewModel AccountantClients { get; } = new();

    public AccountantLicenceModalViewModel AccountantLicence { get; } = new();

    public AccountantSignUpModalViewModel AccountantSignUp { get; } = new();

    public InviteAccountantModalViewModel InviteAccountant { get; } = new();

    public AccountantCopyStripViewModel AccountantCopyStrip { get; } = new();

    public OpenAccountantCopyModalViewModel OpenAccountantCopy { get; } = new();

    public SendChangesBackModalViewModel SendChangesBack { get; } = new();

    public ReviewAccountantChangesModalViewModel ReviewAccountantChanges { get; } = new();
}
