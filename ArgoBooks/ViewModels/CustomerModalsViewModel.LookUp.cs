using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Details;
using ArgoBooks.Core.EInvoicing.Routes;
using ArgoBooks.Localization;

namespace ArgoBooks.ViewModels;

public partial class CustomerModalsViewModel
{
    /// <summary>Shows the owner what the tax system found and asks before filling the form; tests answer it themselves.</summary>
    internal Func<EInvoiceCustomerFound, Task<bool>> ConfirmLookUp { get; set; } = ConfirmWithDialogAsync;

    /// <summary>The HTTP client lookups go through; tests hand in one that answers from recorded samples.</summary>
    internal HttpClient? LookUpHttp { get; set; }

    private void SetUpLookUp(CompanyData? data)
    {
        EInvoicingFields.LookUpRequested = LookUpCustomerAsync;
        EInvoicingFields.FbrCheckRequested = CheckWithFbrAsync;
        EInvoicingFields.CanLookUp = !IsIndia && EInvoiceCustomerLookups.Offers(data);
    }

    /// <summary>Asks FBR about the NTN or CNIC typed, with the company's own token, and shows what it said under the button.</summary>
    internal async Task CheckWithFbrAsync()
    {
        if (App.CompanyManager?.CompanyData is not { } data)
            return;
        var fields = EInvoicingFields;
        fields.IsCheckingWithFbr = true;
        try
        {
            var day = Core.Services.Pakistan.FbrInvoiceHtml.PakistanTime(DateTime.UtcNow).Date;
            var check = await Core.EInvoicing.Pakistani.FbrRoute.CheckBuyerAsync(
                EInvoiceRouteContext.For(data, EInvoiceCountry.Pakistan, LookUpHttp), ModalTaxNumber, day, CancellationToken.None);
            if (check is { Answered: true, Registered: { } registered })
                fields.TakeFbrCheck(registered, check.Active, day);
            else
                fields.ShowFbrCheckProblem((check.Problem ?? Core.EInvoicing.Pakistani.FbrRoute.PralDown).Translate());
        }
        finally
        {
            fields.IsCheckingWithFbr = false;
        }
    }

    /// <summary>Finds the customer in the tax system from the tax number typed, and fills the form once the owner agrees.</summary>
    internal async Task LookUpCustomerAsync()
    {
        if (App.CompanyManager?.CompanyData is not { } data)
            return;
        var fields = EInvoicingFields;
        fields.IsLookingUp = true;
        fields.LookUpMessage = null;
        try
        {
            var result = await EInvoiceCustomerLookups.LookUpAsync(data, ModalTaxNumber, LookUpHttp);
            if (result.Found is not { } found)
            {
                fields.LookUpFailed = true;
                fields.LookUpMessage = (result.Problem ?? EInvoiceCustomerLookups.NotFound).Translate();
                return;
            }
            if (!await ConfirmLookUp(found))
                return;
            FillFromLookUp(found);
            fields.LookUpFailed = false;
            fields.LookUpMessage = EInvoiceCountries.For(data) is { } country
                ? "Filled in from {0}.".TranslateFormat(EInvoiceCountries.SystemName(country))
                : "Filled in.".Translate();
        }
        finally
        {
            fields.IsLookingUp = false;
        }
    }

    /// <summary>Puts what the tax system holds into the form; a field it has nothing for keeps what was typed.</summary>
    internal void FillFromLookUp(EInvoiceCustomerFound found)
    {
        if (!string.IsNullOrWhiteSpace(found.Name))
            ModalCompanyName = found.Name.Trim();

        var vat = Trimmed(found.VatNumber);
        var tax = Trimmed(found.TaxNumber);
        if (vat != null)
        {
            ModalTaxNumber = vat;
            if (tax != null && Digits(tax) != Digits(vat))
                EInvoicingFields.NationalTaxId = tax;
        }
        else if (tax != null)
        {
            ModalTaxNumber = tax;
        }

        if (Trimmed(found.Street) is { } street)
            ModalStreetAddress = street;
        if (Trimmed(found.City) is { } city)
            ModalCity = city;
        if (Trimmed(found.PostalCode) is { } postalCode)
            ModalPostalCode = postalCode;
        if (Countries.Find(found.CountryCode)?.Name is { } country)
            ModalCountry = country;
        if (found.Subdivision != null && EInvoicingFields.Counties.FirstOrDefault(c => c.Value == found.Subdivision) is { } county)
            EInvoicingFields.SelectedCounty = county;
        EInvoicingFields.IsBusiness = true;
    }

    private static async Task<bool> ConfirmWithDialogAsync(EInvoiceCustomerFound found)
    {
        var lines = new List<string> { found.Name };
        var address = string.Join(", ", new[] { found.Street, string.Join(" ", new[] { found.PostalCode, found.City }.Where(p => !string.IsNullOrWhiteSpace(p))) }
            .Where(p => !string.IsNullOrWhiteSpace(p)));
        if (address.Length > 0)
            lines.Add(address);
        if ((Trimmed(found.VatNumber) ?? Trimmed(found.TaxNumber)) is { } number)
            lines.Add("Tax number {0}".TranslateFormat(number));
        if (found.VatRegistered == false)
            lines.Add("Not registered for VAT".Translate());
        return await App.ConfirmDialogAsync("Use these details?".Translate(), string.Join("\n", lines), "Fill in".Translate(), "Cancel".Translate());
    }

    private static string? Trimmed(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string Digits(string value) => new(value.Where(char.IsDigit).ToArray());
}
