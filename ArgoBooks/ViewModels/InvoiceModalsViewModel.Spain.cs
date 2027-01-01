using ArgoBooks.Core.Models.Spain;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.Spain;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using CommunityToolkit.Mvvm.ComponentModel;

namespace ArgoBooks.ViewModels;

/// <summary>The invoice window's IRPF section for a Spanish professional: whether the customer withholds, at what rate, and what they pay.</summary>
public partial class InvoiceModalsViewModel
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsSpainIrpf))]
    private bool _isSpain;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SpainWithholdingLine))]
    private bool _spainWithholds;

    private DateTime SpainIssueDate => (ModalIssueDate ?? DateTimeOffset.Now).Date;

    private decimal? SpainRate => App.CompanyManager?.CompanyData is { } data && SpainCompany.Is(data) ? SpainCompany.IrpfRate(data, SpainIssueDate) : null;

    /// <summary>True for a professional, whose business customers withhold IRPF; a shop or an SL has no such section.</summary>
    public bool ShowsSpainIrpf => IsSpain && SpainRate != null;

    public string SpainWithholdsText => "The customer withholds IRPF at {0}".TranslateFormat(Percent(SpainRate ?? 0));

    public string SpainRateLine
    {
        get
        {
            if (App.CompanyManager?.CompanyData is not { } data || SpainRate is not { } rate)
                return string.Empty;
            return rate == SpainCompany.NewProfessionalIrpfRate && SpainCompany.NewRateUntil(SpainCompany.Details(data)) is { } until
                ? "The new professional's rate, which lasts until {0}.".TranslateFormat(DateFormatService.Format(until))
                : "The usual rate for professional work.".Translate();
        }
    }

    public string SpainWithholdingLine
    {
        get
        {
            if (!SpainWithholds || SpainRate is not { } rate)
                return "Private customers and customers abroad withhold nothing, so they pay the whole total.".Translate();
            var withheld = Math.Round(TaxableBase * rate / 100m, 2, MidpointRounding.AwayFromZero);
            return "{0} withheld, which the customer pays to the AEAT for you. They pay you {1}, and the {0} counts towards your Modelo 130 and your income tax return."
                .TranslateFormat(CurrencyService.Format(withheld), CurrencyService.Format(Total - withheld));
        }
    }

    private static string Percent(decimal rate) => rate.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) + " %";

    partial void OnSpainWithholdsChanged(bool value) => RegeneratePaper();

    private void ResetSpain()
    {
        IsSpain = App.CompanyManager?.CompanyData is { } data && SpainCompany.Is(data);
        FollowSpainCustomer();
    }

    /// <summary>Takes the customer's usual answer, since a business customer withholds on every invoice and a private one never does.</summary>
    private void FollowSpainCustomer()
    {
        if (!IsSpain)
            return;
        var customer = SelectedCustomer?.Id is { Length: > 0 } id ? App.CompanyManager?.CompanyData?.GetCustomer(id) : null;
        SpainWithholds = SpainCompany.Withholds(customer);
        RefreshSpain();
    }

    private void RefreshSpain()
    {
        OnPropertyChanged(nameof(ShowsSpainIrpf));
        OnPropertyChanged(nameof(SpainWithholdsText));
        OnPropertyChanged(nameof(SpainRateLine));
        OnPropertyChanged(nameof(SpainWithholdingLine));
    }

    private void LoadSpainFrom(Invoice invoice)
    {
        if (IsSpain)
            SpainWithholds = invoice.Spain?.IrpfAmount > 0;
    }

    private void ApplySpainTo(Invoice invoice, decimal taxableBase)
    {
        if (!IsSpain)
            return;
        var spain = SpainToSave(taxableBase);
        if (invoice.Spain?.Cancellation is { } cancellation)
            spain = (spain ?? new InvoiceSpain()) with { Cancellation = cancellation };
        invoice.Spain = spain;
    }

    private InvoiceSpain? SpainToSave(decimal taxableBase)
    {
        if (!IsSpain || !SpainWithholds || SpainRate is not { } rate)
            return null;
        return new InvoiceSpain { IrpfRate = rate, IrpfBase = taxableBase, IrpfAmount = Math.Round(taxableBase * rate / 100m, 2, MidpointRounding.AwayFromZero) };
    }
}
