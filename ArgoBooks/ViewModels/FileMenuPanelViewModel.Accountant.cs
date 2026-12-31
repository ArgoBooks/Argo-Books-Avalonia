using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

public partial class FileMenuPanelViewModel
{
    /// <summary>Whether the accountant licence is on this computer, which adds Clients to the menu.</summary>
    [ObservableProperty]
    private bool _isAccountant;

    public event EventHandler? ClientsRequested;

    [RelayCommand]
    private void Clients()
    {
        Close();
        ClientsRequested?.Invoke(this, EventArgs.Empty);
    }
}
