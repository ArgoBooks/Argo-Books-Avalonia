using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

public partial class CompanySwitcherPanelViewModel
{
    /// <summary>Whether the accountant licence is on this computer, which puts All clients at the top of the list.</summary>
    [ObservableProperty]
    private bool _showAllClients;

    public event EventHandler? AllClientsRequested;

    [RelayCommand]
    private void AllClients()
    {
        Close();
        AllClientsRequested?.Invoke(this, EventArgs.Empty);
    }
}
