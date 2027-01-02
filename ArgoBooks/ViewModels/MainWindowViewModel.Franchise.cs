namespace ArgoBooks.ViewModels;

public partial class MainWindowViewModel
{
    // Over the welcome screen, since a franchisee starts their company from the template before any company is open.
    public StartFromTemplateModalViewModel StartFromTemplate { get; } = new();
}
