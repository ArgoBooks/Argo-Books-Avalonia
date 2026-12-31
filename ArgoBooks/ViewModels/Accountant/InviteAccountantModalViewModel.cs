using ArgoBooks.Core.Platform;
using ArgoBooks.Core.Services.Accountants;
using ArgoBooks.Core.Validation;
using ArgoBooks.Localization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>The client invites their accountant to join for free and be linked to the company.</summary>
public partial class InviteAccountantModalViewModel : ViewModelBase
{
    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    private string _name = string.Empty;

    [ObservableProperty]
    private string _email = string.Empty;

    [ObservableProperty]
    private string _note = string.Empty;

    [ObservableProperty]
    private string? _error;

    [ObservableProperty]
    private bool _isSending;

    public string AfterText
    {
        get
        {
            var companyName = App.CompanyManager?.CompanyData?.Settings.Company.Name ?? string.Empty;
            return string.IsNullOrWhiteSpace(Name)
                ? "We email your accountant a link to join Argo accountants for free. Once they join, they are linked to {0} and can work on your books.".TranslateFormat(companyName)
                : "We email {0} a link to join Argo accountants for free. Once they join, they are linked to {1} and can work on your books.".TranslateFormat(Name.Trim(), companyName);
        }
    }

    partial void OnNameChanged(string value) => OnPropertyChanged(nameof(AfterText));

    /// <summary>Raised after an invite is sent, so Settings can show the accountant.</summary>
    public event EventHandler? Sent;

    public void Open()
    {
        var company = App.CompanyManager?.CompanyData?.Settings.Company;
        Name = company?.AccountantName ?? string.Empty;
        Email = company?.AccountantEmail ?? string.Empty;
        Note = string.Empty;
        Error = null;
        OnPropertyChanged(nameof(AfterText));
        IsOpen = true;
    }

    [RelayCommand]
    private void Close()
    {
        if (!IsSending)
            IsOpen = false;
    }

    [RelayCommand]
    private static void FindAccountant() => UrlHelper.SafeOpenUrl(AccountantUrls.Find);

    [RelayCommand]
    private async Task Send()
    {
        if (IsSending || App.AccountantMode is not { } mode || App.CompanyManager?.CompanyData is not { } data)
            return;

        if (string.IsNullOrWhiteSpace(Name))
        {
            Error = "Enter your accountant's name.".Translate();
            return;
        }
        if (!DataValidator.IsValidEmail(Email.Trim()))
        {
            Error = "Enter a valid email for your accountant.".Translate();
            return;
        }

        // The website knows the company only by its hashed ID, so the company needs one before it can be linked.
        Services.AccountantMode.EnsureCompanyId(data);

        var company = data.Settings.Company;
        var licenceKey = App.LicenseService?.LoadPlanTier() is not (null or Core.Models.PlanTier.Free or Core.Models.PlanTier.Accountant)
            ? App.LicenseService.GetLicenseKey()
            : null;

        IsSending = true;
        Error = null;
        try
        {
            var result = await mode.Server.InviteAsync(new AccountantInvite
            {
                CompanyHash = CompanyIdentity.Hash(data.Settings.CompanyId!),
                CompanyName = company.Name,
                OwnerName = string.IsNullOrWhiteSpace(company.PayrollContactName) ? null : company.PayrollContactName,
                AccountantName = Name.Trim(),
                AccountantEmail = Email.Trim(),
                Note = string.IsNullOrWhiteSpace(Note) ? null : Note.Trim(),
                ClientLicenceKey = licenceKey
            });

            if (!result.Success)
            {
                Error = string.IsNullOrWhiteSpace(result.Message)
                    ? "We could not send the invite. Check your connection and try again.".Translate()
                    : result.Message;
                return;
            }

            company.AccountantName = Name.Trim();
            company.AccountantEmail = Email.Trim();
            company.AccountantFirm = null;
            company.AccountantCode = null;
            company.AccountantVerified = false;
            company.AccountantInvitedAt = DateTime.UtcNow;
            _ = App.SaveSettingChangeAsync("the accountant's details");

            IsSending = false;
            IsOpen = false;
            Sent?.Invoke(this, EventArgs.Empty);
            App.AddNotification("Invite sent".Translate(), "We emailed {0} a link to join for free.".TranslateFormat(Name.Trim()));
        }
        finally
        {
            IsSending = false;
        }
    }
}
