using System.Collections.ObjectModel;
using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Building;
using ArgoBooks.Core.EInvoicing.Details;
using ArgoBooks.Core.EInvoicing.French;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using Avalonia.Platform.Storage;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>One check the send window passed or failed before the invoice leaves.</summary>
public sealed record FrenchCheckRow(string Text, bool Ok)
{
    public bool Failed => !Ok;
}

/// <summary>
/// The window an invoice to a French business passes through before it goes to the platform: who gets it and at which
/// directory address, the file, the mentions the reform added, and what was checked. Other invoices show how they are e-reported.
/// </summary>
public partial class FrenchSendModalViewModel : ViewModelBase
{
    private readonly Func<CompanyData?> _data;
    private Invoice? _invoice;
    private EInvoiceDocument? _document;

    public FrenchSendModalViewModel() : this(() => App.CompanyManager?.CompanyData)
    {
    }

    public FrenchSendModalViewModel(Func<CompanyData?> data) => _data = data;

    /// <summary>The clock the e-reporting period is found with; the screens tool sets the day it shows.</summary>
    internal static Func<DateTime> Now { get; set; } = () => DateTime.Now;

    private TaskCompletionSource<bool>? _answer;

    // The directory entry looked up for a customer who had none, which goes on the customer only when the invoice is sent.
    private FrenchDirectoryEntry? _lookedUp;

    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    private string _title = string.Empty;

    [ObservableProperty]
    private string _subtitle = string.Empty;

    /// <summary>True for an invoice to a business in France, which travels between platforms; false for one that is e-reported.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsReported))]
    private bool _isEInvoice;

    public bool IsReported => !IsEInvoice;

    [ObservableProperty]
    private string _recipientName = string.Empty;

    [ObservableProperty]
    private string _recipientIds = string.Empty;

    [ObservableProperty]
    private string _recipientAddress = string.Empty;

    [ObservableProperty]
    private string _recipientSite = string.Empty;

    [ObservableProperty]
    private string _directoryLine = string.Empty;

    public ObservableCollection<EInvoiceField> WhatGoesOut { get; } = [];

    public IReadOnlyList<EInvoicingChoice<FrenchOperationCategory>> CategoryChoices { get; } =
    [
        new(FrenchOperationCategory.Services, "Prestation de services (services)".Translate()),
        new(FrenchOperationCategory.Goods, "Livraison de biens (goods)".Translate()),
        new(FrenchOperationCategory.Both, "Livraison de biens et prestation de services (both)".Translate())
    ];

    [ObservableProperty]
    private EInvoicingChoice<FrenchOperationCategory>? _selectedCategory;

    [ObservableProperty]
    private string _categoryHint = string.Empty;

    [ObservableProperty]
    private bool _hasDelivery;

    [ObservableProperty]
    private string _deliveryName = string.Empty;

    [ObservableProperty]
    private string _deliveryStreet = string.Empty;

    [ObservableProperty]
    private string _deliveryPostCode = string.Empty;

    [ObservableProperty]
    private string _deliveryCity = string.Empty;

    [ObservableProperty]
    private string _vatLine = string.Empty;

    [ObservableProperty]
    private string _termsLine = string.Empty;

    public ObservableCollection<FrenchCheckRow> Checks { get; } = [];

    [ObservableProperty]
    private bool _canSend;

    [ObservableProperty]
    private string _sendText = string.Empty;

    [ObservableProperty]
    private string _reportTitle = string.Empty;

    [ObservableProperty]
    private string _reportText = string.Empty;

    public ObservableCollection<EInvoiceField> ReportFields { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasProblem))]
    private string? _problem;

    public bool HasProblem => !string.IsNullOrEmpty(Problem);

    /// <summary>
    /// Opens the window for the invoice the editor is about to send and waits for the owner: true once they press Send, with the
    /// category and delivery address they chose on the invoice, false when they close it.
    /// </summary>
    public async Task<bool> ConfirmAsync(Invoice invoice)
    {
        _answer?.TrySetResult(false);
        var answer = _answer = new TaskCompletionSource<bool>();
        _lookedUp = _data() is { } data ? await LookUpMissingAddressAsync(data, invoice) : null;
        Open(invoice);
        if (!IsOpen)
            answer.TrySetResult(false);
        return await answer.Task;
    }

    // A customer never looked up in the directory is looked up now, so the invoice goes to the address the directory holds.
    private static async Task<FrenchDirectoryEntry?> LookUpMissingAddressAsync(CompanyData data, Invoice invoice)
    {
        if (data.GetCustomer(invoice.CustomerId) is not { } customer || customer.EInvoicing?.FranceDirectory != null
            || FrenchIds.Digits(customer.EInvoicing?.LegalId) is not { } siren || !FrenchIds.IsSiren(siren))
            return null;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        try
        {
            var entries = await FrenchPlatformActions.LookUpAsync(data, siren, timeout.Token);
            var siret = FrenchIds.Digits(customer.EInvoicing?.FranceSiret);
            return entries.FirstOrDefault(e => !string.IsNullOrEmpty(siret) && e.Identifier.EndsWith("_" + siret, StringComparison.Ordinal))
                   ?? entries.FirstOrDefault(e => !e.Identifier.Contains('_')) ?? entries.FirstOrDefault();
        }
        catch (Exception ex) when (ex is HttpRequestException or FrenchPlatformException or OperationCanceledException)
        {
            // The check in the window then says the customer has no live address, which the owner can look up from the customer.
            return null;
        }
    }

    partial void OnIsOpenChanged(bool value)
    {
        if (!value)
            _lookedUp = null;
        if (!value && _answer is { } answer)
        {
            _answer = null;
            answer.TrySetResult(false);
        }
    }

    public void Open(Invoice invoice)
    {
        if (_data() is not { } data)
            return;
        _invoice = invoice;
        Problem = null;
        var customer = data.GetCustomer(invoice.CustomerId);
        var details = invoice.EInvoiceDetails;
        _document = EInvoiceBuilder.FromInvoice(data, invoice);
        var entry = customer?.EInvoicing?.FranceDirectory ?? _lookedUp;
        if (entry is { IsActive: true } && _document.Country.France is { } found)
            found.BuyerDirectoryAddress = entry.Identifier;
        new FranceModule().Prepare(data, _document);
        var platform = FrenchPlatforms.For(FranceModule.Settings(data)?.Platform ?? FrenchPlatform.SuperPdp).Name;
        var total = CurrencyInfo.FormatAmount(invoice.Total, invoice.OriginalCurrency);
        var name = customer?.CompanyName is { Length: > 0 } company ? company : customer?.Name ?? string.Empty;

        IsEInvoice = FranceModule.NeedsEInvoice(_document);
        Title = IsEInvoice ? "Send through {0}".TranslateFormat(platform) : "Send invoice {0}".TranslateFormat(invoice.InvoiceNumber);
        Subtitle = "Facture {0} · {1} · {2}".TranslateFormat(invoice.InvoiceNumber, name, total);
        SendText = IsEInvoice ? "Send through {0}".TranslateFormat(platform) : "Email the invoice".Translate();

        RecipientName = _document.Buyer.Name;
        RecipientIds = string.Join(" · ", new[]
        {
            FranceModule.Siren(_document.Buyer) is { } siren ? "SIREN " + FrenchIds.Spaced(siren) : null,
            _document.Buyer.VatId is { Length: > 0 } vat ? "TVA " + vat : null
        }.Where(v => v != null));
        RecipientAddress = entry?.Identifier ?? string.Empty;
        RecipientSite = entry == null ? string.Empty
            : string.Join(", ", new[] { entry.Name, entry.Address, $"{entry.PostCode} {entry.City}".Trim() }.Where(v => !string.IsNullOrWhiteSpace(v)));
        DirectoryLine = entry == null ? string.Empty
            : entry.CheckedAt.Date == Now().Date
                ? "Checked in the national directory today at {0}.".TranslateFormat(entry.CheckedAt.ToString("t", CultureInfo.CurrentCulture))
                : "Checked in the national directory on {0}.".TranslateFormat(DateFormatService.Format(entry.CheckedAt));

        var france = _document.Country.France!;
        SelectedCategory = CategoryChoices.FirstOrDefault(c => c.Value == france.Category) ?? CategoryChoices[0];
        CategoryHint = details?.FranceCategory == null
            ? "Taken from the products on the invoice. It prints on the invoice and tells the platform how VAT falls due.".Translate()
            : "Chosen for this invoice. It prints on the invoice and tells the platform how VAT falls due.".Translate();
        HasDelivery = france.Delivery != null;
        DeliveryName = france.Delivery?.Name ?? string.Empty;
        DeliveryStreet = france.Delivery?.Line1 ?? string.Empty;
        DeliveryPostCode = france.Delivery?.PostCode ?? string.Empty;
        DeliveryCity = france.Delivery?.City ?? string.Empty;

        var settings = FranceModule.Settings(data);
        VatLine = settings switch
        {
            { VatRegime: FrenchVatRegime.Franchise } => "No VAT is charged. The invoice prints “{0}”.".TranslateFormat(settings.FranchiseMention),
            { VatOnDebits: true } => "You pay VAT when you invoice, so the invoice prints the débits mention.".Translate(),
            _ when france.Category == FrenchOperationCategory.Goods => "VAT on goods is due on delivery, so nothing more is needed when you are paid.".Translate(),
            _ => "VAT on these services is due when you are paid. When the money arrives, record the payment and Argo sends the Encaissée.".Translate()
        };
        TermsLine = _document.Buyer.IsConsumer
            ? "Payment due {0}.".TranslateFormat(_document.DueDate is { } d ? DateFormatService.Format(d.ToDateTime(TimeOnly.MinValue)) : "-")
            : "Payment due {0}, with the late payment penalties and the 40 € recovery fee the commercial code asks for.".TranslateFormat(
                _document.DueDate is { } due ? DateFormatService.Format(due.ToDateTime(TimeOnly.MinValue)) : "-");

        WhatGoesOut.Clear();
        ReportFields.Clear();
        Checks.Clear();
        if (IsEInvoice)
        {
            WhatGoesOut.Add(new EInvoiceField("File".Translate(), "Factur-X EN 16931, a PDF with the invoice data inside".Translate()));
            WhatGoesOut.Add(new EInvoiceField("Processing".Translate(), "B2B, between businesses in France".Translate()));
            WhatGoesOut.Add(new EInvoiceField("Cost".Translate(), "€0.01, charged to your {0} account".TranslateFormat(platform)));
            FillChecks(data, _document, entry);
        }
        else
            FillReport(data, _document, name);
        OnPropertyChanged(nameof(CanPreviewPdf));
        IsOpen = true;
    }

    private void FillChecks(CompanyData data, EInvoiceDocument document, FrenchDirectoryEntry? entry)
    {
        var seller = FranceModule.Siren(document.Seller);
        var buyer = FranceModule.Siren(document.Buyer);
        Checks.Add(new FrenchCheckRow(seller != null && buyer != null
            ? "Your SIREN {0} and the customer's {1} are valid.".TranslateFormat(FrenchIds.Spaced(seller), FrenchIds.Spaced(buyer))
            : "A SIREN is missing or doesn't add up.".Translate(), seller != null && buyer != null));
        Checks.Add(new FrenchCheckRow(entry is { IsActive: true }
            ? "The customer receives e-invoices at the address above.".Translate()
            : "The national directory has no live address for this customer.".Translate(), entry is { IsActive: true }));
        var problems = new FranceModule().Check(data, document).Where(p => p.Code != "ARGO-FR-PLATFORM").ToList();
        Checks.Add(new FrenchCheckRow(problems.Count == 0
            ? "The mentions the reform added are all there: SIRENs, the category and the delivery address.".Translate()
            : problems[0].Meaning.Translate(), problems.Count == 0));
        var rules = Core.EInvoicing.Checks.EInvoiceChecks.Run(document, Core.EInvoicing.Checks.EInvoiceProfile.ZugferdEn16931);
        Checks.Add(new FrenchCheckRow(rules.Count == 0
            ? "It passes the EN 16931 rules the platforms check.".Translate()
            : "{0} of the EN 16931 rules don't pass yet.".TranslateFormat(rules.Count), rules.Count == 0));
        CanSend = Checks.All(c => c.Ok);
    }

    private void FillReport(CompanyData data, EInvoiceDocument document, string customer)
    {
        var settings = FranceModule.Settings(data);
        var regime = settings?.VatRegime ?? FrenchVatRegime.MonthlyReal;
        var period = FrenchReportCalendar.For(regime, FrenchReportKind.Transactions, document.IssueDate);
        var consumer = document.Buyer.IsConsumer;
        ReportTitle = consumer ? "A sale to a household".Translate() : "A customer outside France".Translate();
        ReportText = consumer
            ? "It doesn't go through the platforms. Email or print it as usual, and Argo adds it to that day's household sales in your e-reporting.".Translate()
            : "{0} isn't established in France, so the invoice doesn't go through the platforms. Email it as usual, and Argo reports it in your e-reporting.".TranslateFormat(customer);
        ReportFields.Add(new EInvoiceField("Reported in".Translate(), "{0} to {1}, sent by {2}".TranslateFormat(
            DateFormatService.Format(period.From.ToDateTime(TimeOnly.MinValue)), DateFormatService.Format(period.To.ToDateTime(TimeOnly.MinValue)),
            DateFormatService.Format(period.Due.ToDateTime(TimeOnly.MinValue)))));
        ReportFields.Add(new EInvoiceField("Reported as".Translate(), consumer
            ? "Day total, {0}".TranslateFormat(document.Country.France?.Category == FrenchOperationCategory.Goods ? "goods (TLB1)" : "services (TPS1)")
            : "Invoice to a foreign business (flux 10.1)".Translate()));
        ReportFields.Add(new EInvoiceField("Amounts".Translate(), "{0} before VAT, {1} VAT".TranslateFormat(
            CurrencyInfo.FormatAmount(document.Totals.TaxExclusive, document.Currency), CurrencyInfo.FormatAmount(document.Totals.TaxTotal, document.Currency))));
        if (document.Country.France?.Category != FrenchOperationCategory.Goods && settings is not { VatOnDebits: true })
            ReportFields.Add(new EInvoiceField("When paid".Translate(), regime == FrenchVatRegime.Franchise
                ? "The payment goes in the payment data of the two months it arrives in.".Translate()
                : "The payment goes in that month's payment data, since VAT on services is due when you are paid.".Translate()));
        CanSend = true;
    }

    partial void OnSelectedCategoryChanged(EInvoicingChoice<FrenchOperationCategory>? value)
    {
        if (value != null && _invoice != null && _document?.Country.France is { } france && france.Category != value.Value)
        {
            (_invoice.EInvoiceDetails ??= new InvoiceEInvoiceDetails()).FranceCategory = value.Value;
            france.Category = value.Value;
        }
    }

    partial void OnHasDeliveryChanged(bool value)
    {
        if (_invoice == null || value || _invoice.EInvoiceDetails == null)
            return;
        _invoice.EInvoiceDetails.FranceDelivery = null;
    }

    [RelayCommand]
    private void Close() => IsOpen = false;

    [RelayCommand]
    private void Send()
    {
        if (_invoice == null || !CanSend)
            return;
        if (HasDelivery)
        {
            if (string.IsNullOrWhiteSpace(DeliveryStreet) || string.IsNullOrWhiteSpace(DeliveryPostCode) || string.IsNullOrWhiteSpace(DeliveryCity))
            {
                Problem = "Enter the street, postcode and town of the delivery address, or untick it.".Translate();
                return;
            }
            (_invoice.EInvoiceDetails ??= new InvoiceEInvoiceDetails()).FranceDelivery = new FrenchDeliveryAddress
            {
                Name = string.IsNullOrWhiteSpace(DeliveryName) ? null : DeliveryName.Trim(),
                Line1 = DeliveryStreet.Trim(), PostCode = DeliveryPostCode.Trim(), City = DeliveryCity.Trim()
            };
        }
        if (_lookedUp != null && _data() is { } data && data.GetCustomer(_invoice.CustomerId) is { EInvoicing: { FranceDirectory: null } eInvoicing })
        {
            eInvoicing.FranceDirectory = _lookedUp;
            data.MarkAsModified();
        }
        _lookedUp = null;
        var answer = _answer;
        _answer = null;
        IsOpen = false;
        answer?.TrySetResult(true);
    }

    /// <summary>True when the preview has something to show: the facture the platform carries, or a saved invoice's own view.</summary>
    public bool CanPreviewPdf => IsEInvoice || (_invoice != null && _data()?.Invoices.Any(i => i.Id == _invoice.Id) == true);

    // The facture as it would leave now, with the category and delivery address as the window holds them.
    [RelayCommand]
    private async Task PreviewPdf()
    {
        if (_invoice == null || _data() is not { } data)
            return;
        if (!IsEInvoice)
        {
            App.InvoiceModalsViewModel?.OpenViewInvoice(_invoice.Id);
            return;
        }
        var document = EInvoiceBuilder.FromInvoice(data, _invoice);
        var france = document.Country.France ??= new EInvoiceFranceData();
        france.Category = SelectedCategory?.Value ?? france.Category;
        france.Delivery = HasDelivery && !string.IsNullOrWhiteSpace(DeliveryStreet)
            ? new FrenchDeliveryAddress
            {
                Name = string.IsNullOrWhiteSpace(DeliveryName) ? null : DeliveryName.Trim(),
                Line1 = DeliveryStreet.Trim(), PostCode = DeliveryPostCode.Trim(), City = DeliveryCity.Trim()
            }
            : null;
        new FranceModule().Prepare(data, document);
        var pdf = FrenchInvoicePdf.Render(document, FranceModule.LookFor(data, document), FranceModule.Settings(data), pdfA: false);
        var folder = Path.Combine(Path.GetTempPath(), "ArgoBooks", "EInvoices");
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, FranceModule.FileName(document));
        await File.WriteAllBytesAsync(path, pdf);
        if (App.DesktopMainWindow?.Launcher is { } launcher)
            await launcher.LaunchFileInfoAsync(new FileInfo(path));
    }
}
