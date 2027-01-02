using System.Globalization;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.Models.Brazil;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.Brazil;
using ArgoBooks.Localization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace ArgoBooks.ViewModels;

/// <summary>The invoice window's NFS-e section for a Brazilian company: the service, where it is provided, and the ISS the NFS-e states.</summary>
public partial class InvoiceModalsViewModel
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(BrazilServiceChoices), nameof(BrazilPlaceChoices))]
    private bool _isBrazil;

    private IReadOnlyList<EInvoicingChoice<string>>? _brazilServiceChoices;
    private IReadOnlyList<EInvoicingChoice<string>>? _brazilPlaceChoices;

    // The official lists are read only for a Brazilian company, so no other company's invoice window loads them.
    public IReadOnlyList<EInvoicingChoice<string>> BrazilServiceChoices => IsBrazil
        ? _brazilServiceChoices ??= BrazilServices.All.Select(s => new EInvoicingChoice<string>(s.Code, s.Label)).ToList()
        : [];

    [ObservableProperty]
    private EInvoicingChoice<string>? _brazilService;

    public IReadOnlyList<EInvoicingChoice<string>> BrazilPlaceChoices => IsBrazil
        ? _brazilPlaceChoices ??= BrazilCities.All.Select(c => new EInvoicingChoice<string>(c.Code, c.Label)).ToList()
        : [];

    [ObservableProperty]
    private EInvoicingChoice<string>? _brazilPlace;

    public string BrazilNbsLine => BrazilServices.Find(BrazilService?.Value) is { } service
        ? service.Nbs.Length > 0
            ? "NBS {0} · item {1} of LC 116/2003".TranslateFormat(service.DottedNbs, service.Item)
            : "Item {0} of LC 116/2003".TranslateFormat(service.Item)
        : string.Empty;

    public bool BrazilIssWithheld => BrazilFacts() is { IssWithheld: true };

    public string BrazilIssLine
    {
        get
        {
            if (BrazilFacts() is not { } facts)
                return string.Empty;
            var city = BrazilCities.Find(facts.IssCityCode)?.Label ?? facts.IssCityCode;
            if (facts.IssWithheld)
            {
                var line = "The customer withholds ISS for {0} at {1}%: {2}.".TranslateFormat(city, BrazilPercent(facts.IssRate ?? 0m), Money(facts.IssAmount));
                return App.CompanyManager?.CompanyData is { } data && SimplesNacional.WithholdingRateMissesFigures(data, ModalIssueDate?.DateTime ?? DateTime.Today)
                    ? line + " " + "Enter your revenue before Argo on the Simples Nacional page so the rate counts the months before your books.".Translate()
                    : line;
            }
            return "ISS is due to {0} and paid in your DAS.".TranslateFormat(city);
        }
    }

    public string BrazilNetLine => BrazilFacts() is { IssWithheld: true } facts
        ? "Valor líquido {0}".TranslateFormat(Money(Subtotal - facts.IssAmount))
        : string.Empty;

    public string BrazilCompetenceLine => "Competence {0} · IBS and CBS in the DAS (CST 000, cClassTrib 000001)".TranslateFormat(
        (ModalIssueDate?.DateTime ?? DateTime.Today).ToString("MM/yyyy", CultureInfo.InvariantCulture));

    private static string BrazilPercent(decimal value) => value.ToString("0.00", CultureInfo.CurrentCulture);

    private string Money(decimal value) => CurrencyInfo.FormatAmount(value, SelectedCurrencyCode);

    /// <summary>The NFS-e facts of the invoice as the form stands, or null outside Brazil.</summary>
    private InvoiceBrazil? BrazilFacts()
    {
        if (!IsBrazil || App.CompanyManager?.CompanyData is not { } data || BrazilService == null)
            return null;
        var invoice = new Invoice
        {
            CustomerId = SelectedCustomer?.Id ?? string.Empty,
            IssueDate = ModalIssueDate?.DateTime ?? DateTime.Today,
            Subtotal = Subtotal
        };
        return BrazilCompany.Facts(data, invoice, BrazilService.Value, BrazilPlace?.Value);
    }

    partial void OnBrazilServiceChanged(EInvoicingChoice<string>? value)
    {
        // A service taxed where it happens, such as a fair, usually happens in the customer's city.
        if (IsBrazil && BrazilServices.Find(value?.Value)?.IssPlace == IssPlace.Event && CustomerCity() is { } city)
            BrazilPlace = BrazilPlaceChoices.FirstOrDefault(c => c.Value == city) ?? BrazilPlace;
        RefreshBrazil();
    }

    partial void OnBrazilPlaceChanged(EInvoicingChoice<string>? value) => RefreshBrazil();

    private string? CustomerCity() =>
        SelectedCustomer?.Id is { Length: > 0 } id && App.CompanyManager?.CompanyData?.GetCustomer(id)?.Brazil?.MunicipalityCode is { Length: > 0 } city ? city : null;

    private void RefreshBrazil()
    {
        if (!IsBrazil)
            return;
        RefreshBrazilLines();
        RegeneratePaper();
    }

    /// <summary>Redraws the section's lines after an amount or date changes, leaving the paper alone so typing isn't interrupted.</summary>
    private void RefreshBrazilLines()
    {
        if (!IsBrazil)
            return;
        OnPropertyChanged(nameof(BrazilNbsLine));
        OnPropertyChanged(nameof(BrazilIssWithheld));
        OnPropertyChanged(nameof(BrazilIssLine));
        OnPropertyChanged(nameof(BrazilNetLine));
        OnPropertyChanged(nameof(BrazilCompetenceLine));
    }

    /// <summary>Sets the NFS-e section up for a new invoice: the company's main service, provided in its own city.</summary>
    private void ResetBrazil()
    {
        var data = App.CompanyManager?.CompanyData;
        IsBrazil = BrazilCompany.Is(data) && EInvoicingRelease.Brazil && EInvoiceCountries.For(data) == EInvoiceCountry.Brazil;
        if (!IsBrazil || data == null)
            return;
        var main = BrazilCompany.Nfse(data)?.MainServiceCode ?? BrazilServices.Advertising;
        BrazilPlace = BrazilPlaceChoices.FirstOrDefault(c => c.Value == BrazilCompany.HomeCity(data));
        BrazilService = BrazilServiceChoices.FirstOrDefault(s => s.Value == main) ?? BrazilServiceChoices[0];
    }

    private void FollowBrazilCustomer()
    {
        if (IsBrazil && BrazilServices.Find(BrazilService?.Value)?.IssPlace == IssPlace.Event && CustomerCity() is { } city)
            BrazilPlace = BrazilPlaceChoices.FirstOrDefault(c => c.Value == city) ?? BrazilPlace;
        RefreshBrazil();
    }

    private void LoadBrazilFrom(Invoice invoice)
    {
        if (!IsBrazil || invoice.Brazil is not { } brazil)
            return;
        BrazilService = BrazilServiceChoices.FirstOrDefault(s => s.Value == brazil.ServiceCode) ?? BrazilService;
        BrazilPlace = BrazilPlaceChoices.FirstOrDefault(c => c.Value == brazil.PlaceCode) ?? BrazilPlace;
    }

    private void ApplyBrazilTo(Invoice invoice)
    {
        if (!IsBrazil || App.CompanyManager?.CompanyData is not { } data || BrazilService == null)
            return;
        invoice.Brazil = BrazilCompany.Facts(data, invoice, BrazilService.Value, BrazilPlace?.Value);
    }
}
