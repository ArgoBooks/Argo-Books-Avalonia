using ArgoBooks.Core.Data;
using ArgoBooks.Localization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace ArgoBooks.ViewModels;

/// <summary>The E-invoicing tab: the company's connection to its country's e-invoicing system, shown only where that system is switched on.</summary>
public partial class SettingsModalViewModel
{
    private EInvoicingSettingsViewModel? _eInvoicing;

    public EInvoicingSettingsViewModel EInvoicing
    {
        get
        {
            if (_eInvoicing != null)
                return _eInvoicing;
            _eInvoicing = new EInvoicingSettingsViewModel();
            _eInvoicing.Changed += () => OnPropertyChanged(nameof(HasUnsavedChanges));
            _eInvoicing.PasswordNeeded += () => OpenAddPasswordCommand.Execute(null);
            _eInvoicing.ResolutionRequested += resolution =>
                App.DianResolutionModal?.Open(resolution, saved => _eInvoicing.PutResolution(resolution, saved));
            return _eInvoicing;
        }
    }

    public bool IsEInvoicingTabVisible => EInvoicing.IsAvailable;

    /// <summary>Why the E-invoicing tab can't save yet, shown at its top, or null.</summary>
    [ObservableProperty]
    private string? _eInvoicingSaveMessage;

    internal void LoadEInvoicingSettings(CompanyData? data)
    {
        EInvoicingSaveMessage = null;
        EInvoicing.Load(IsSampleCompany ? null : data, HasPassword, HasPremium);
        OnPropertyChanged(nameof(IsEInvoicingTabVisible));
    }

    // A secret is kept only while the file's password encrypts it, so saving one first asks for a password.
    private bool CanSaveEInvoicingSettings()
    {
        EInvoicingSaveMessage = null;
        if (!EInvoicing.HasChanges)
            return true;

        if (EInvoicing.SaveProblem is { } problem)
        {
            EInvoicingSaveMessage = problem;
            SelectedTabIndex = (int)SettingsTab.EInvoicing;
            return false;
        }
        if (EInvoicing.NeedsPasswordToSave)
        {
            EInvoicingSaveMessage = "Add a password to this company file to keep these keys. Then save again.".Translate();
            SelectedTabIndex = (int)SettingsTab.EInvoicing;
            OpenAddPasswordCommand.Execute(null);
            return false;
        }
        return true;
    }
}
