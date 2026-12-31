namespace ArgoBooks.ViewModels;

public partial class SettingsModalViewModel
{
    /// <summary>The Accountant tab: the client's accountant and the books they hold, or the accountant's own licence.</summary>
    public AccountantSettingsViewModel Accountant { get; } = new();
}
