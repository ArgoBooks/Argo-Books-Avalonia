using System.Collections.ObjectModel;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.Details;
using ArgoBooks.Core.EInvoicing.Emirati;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>One of PINT AE's eight transaction facts, ticked when it applies to the invoice.</summary>
public sealed partial class UaeFlagRow(UaeTransactionFlag flag, bool isChecked, Action changed) : ObservableObject
{
    public int Position { get; } = flag.Position;
    public string Name { get; } = flag.Name.Translate();
    public string Help { get; } = flag.Help.Translate();

    [ObservableProperty]
    private bool _isChecked = isChecked;

    partial void OnIsCheckedChanged(bool value) => changed();
}

/// <summary>A line of the invoice with the item type PINT AE asks for.</summary>
public sealed partial class UaeLineRow : ObservableObject
{
    public UaeLineRow(string description, string category, string amount, string type)
    {
        Description = description;
        Category = category;
        Amount = amount;
        _selectedType = TypeChoices.First(c => c.Value == type);
    }

    public string Description { get; }
    public string Category { get; }
    public string Amount { get; }

    public IReadOnlyList<EInvoicingChoice<string>> TypeChoices { get; } =
    [
        new("G", "Goods".Translate()),
        new("S", "Services".Translate()),
        new("B", "Both".Translate())
    ];

    [ObservableProperty]
    private EInvoicingChoice<string> _selectedType;
}

/// <summary>A check made before the invoice goes to the provider, passed or not.</summary>
public sealed record UaeCheckRow(string Text, bool Ok)
{
    public bool Failed => !Ok;
}

/// <summary>
/// The window a UAE invoice opens before it goes to the accredited service provider: who gets it and where,
/// the eight transaction facts, each line's item type, how it is paid, and Argo's own checks against PINT AE.
/// </summary>
public partial class UaeSendModalViewModel : ViewModelBase
{
    private CompanyData? _data;
    private Invoice? _invoice;

    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    private string _title = string.Empty;

    [ObservableProperty]
    private string _subtitle = string.Empty;

    [ObservableProperty]
    private string _recipientName = string.Empty;

    [ObservableProperty]
    private string _recipientIds = string.Empty;

    [ObservableProperty]
    private string _recipientAddress = string.Empty;

    [ObservableProperty]
    private bool _isOnNetwork;

    [ObservableProperty]
    private string _networkLine = string.Empty;

    public ObservableCollection<UaeFlagRow> Flags { get; } = [];

    [ObservableProperty]
    private string _flagText = string.Empty;

    [ObservableProperty]
    private string _flagMeaning = string.Empty;

    public ObservableCollection<UaeLineRow> Lines { get; } = [];

    public ObservableCollection<EInvoiceField> Payment { get; } = [];

    public ObservableCollection<UaeCheckRow> Checks { get; } = [];

    [ObservableProperty]
    private string _sendText = string.Empty;

    public bool CanSend => Checks.All(c => c.Ok);

    public void Open(CompanyData data, Invoice invoice)
    {
        _data = data;
        _invoice = invoice;
        var customer = data.GetCustomer(invoice.CustomerId);
        var details = customer?.EInvoicing ?? new CustomerEInvoiceDetails();
        var uae = data.Settings.EInvoicing?.Uae;
        var provider = UaeFacts.Provider(uae?.Provider ?? UaeProvider.ACube).Name;
        var currency = invoice.OriginalCurrency;

        Title = "Send invoice {0}".TranslateFormat(invoice.InvoiceNumber);
        Subtitle = "{0} · {1}".TranslateFormat(customer?.CompanyName ?? customer?.Name ?? string.Empty, CurrencyInfo.FormatAmount(invoice.Total, currency));
        RecipientName = customer?.CompanyName ?? customer?.Name ?? string.Empty;
        var licence = details.LegalId is { Length: > 0 } id
            ? string.IsNullOrWhiteSpace(details.UaeIssuingAuthority) ? id : $"{id}, {details.UaeIssuingAuthority}"
            : null;
        RecipientIds = licence == null
            ? "TRN {0}".TranslateFormat(customer?.TaxNumber ?? string.Empty)
            : "TRN {0} · Trade licence {1}".TranslateFormat(customer?.TaxNumber ?? string.Empty, licence);
        var abroad = IsAbroad(customer);
        IsOnNetwork = !abroad && details.ElectronicAddress != UaeFacts.NotOnSystemId;
        RecipientAddress = abroad ? UaeFacts.ExportNotOnPeppol
            : IsOnNetwork ? UaeFacts.ParticipantId(customer?.TaxNumber) ?? string.Empty
            : UaeFacts.NotOnSystem;
        NetworkLine = abroad
            ? "Outside the UAE. {0} reports it to the FTA as an export, and Argo emails your customer the PDF tax invoice.".TranslateFormat(provider)
            : IsOnNetwork
                ? "On the UAE e-invoicing network. {0} delivers it to their provider and reports it to the FTA.".TranslateFormat(provider)
                : "Not on the network yet. {0} reports it to the FTA, and Argo emails your customer the PDF tax invoice.".TranslateFormat(provider);

        var ticked = (invoice.EInvoiceDetails?.UaeTransactionFlags ?? "00000000").Select((c, i) => (c, i)).Where(x => x.c == '1').Select(x => x.i + 1).ToHashSet();
        Flags.Clear();
        foreach (var flag in UaeFacts.Flags)
            Flags.Add(new UaeFlagRow(flag, ticked.Contains(flag.Position), Recheck));

        Lines.Clear();
        var types = invoice.EInvoiceDetails?.UaeItemTypes;
        for (var i = 0; i < invoice.LineItems.Count; i++)
        {
            var line = invoice.LineItems[i];
            var type = types != null && i < types.Count ? types[i] : ItemType(data, line);
            Lines.Add(new UaeLineRow(line.Description, Category(line), CurrencyInfo.FormatAmount(line.Subtotal, currency), type));
        }

        Payment.Clear();
        Payment.Add(new EInvoiceField("Due date".Translate(), DateFormatService.Format(invoice.DueDate)));
        Payment.Add(new EInvoiceField("Paid by".Translate(), "Bank transfer".Translate()));
        Payment.Add(new EInvoiceField("To IBAN".Translate(), Spaced(data.Settings.Company.EInvoicing?.Iban)));

        SendText = "Send through {0}".TranslateFormat(provider);
        Recheck();
        IsOpen = true;
    }

    private static bool IsAbroad(Customer? customer) =>
        customer?.Address.Country is { Length: > 0 } country && country != "United Arab Emirates";

    private static string ItemType(CompanyData data, LineItem line) =>
        line.ProductId != null && data.GetProduct(line.ProductId) is { } product && product.ItemType != "Service" ? "G" : "S";

    private static string Category(LineItem line) => line.TaxRate switch
    {
        0.05m => "Standard 5%".Translate(),
        0m => "Zero-rated".Translate(),
        _ => "{0}%".TranslateFormat((line.TaxRate * 100m).ToString("0.##", System.Globalization.CultureInfo.CurrentCulture))
    };

    private static string Spaced(string? iban) => string.IsNullOrEmpty(iban)
        ? string.Empty
        : string.Join(' ', Enumerable.Range(0, (iban.Length + 3) / 4).Select(i => iban.Substring(i * 4, Math.Min(4, iban.Length - i * 4))));

    private void Recheck()
    {
        var positions = Flags.Where(f => f.IsChecked).Select(f => f.Position).ToList();
        FlagText = UaeFacts.FlagText(positions);
        FlagMeaning = positions.Count == 0
            ? "None of these: an ordinary tax invoice.".Translate()
            : "Sent as {0}.".TranslateFormat(string.Join(", ", Flags.Where(f => f.IsChecked).Select(f => f.Name.ToLowerInvariant())));

        if (_data == null || _invoice == null)
            return;
        var customer = _data.GetCustomer(_invoice.CustomerId);
        var details = customer?.EInvoicing;
        Checks.Clear();
        Checks.Add(new UaeCheckRow("Your TRN, trade licence and emirate are filled in.".Translate(),
            !string.IsNullOrWhiteSpace(_data.Settings.Company.EInvoicing?.LegalRegistrationId)));
        if (IsAbroad(customer))
            Checks.Add(new UaeCheckRow("The customer is outside the UAE, so no TRN or emirate is needed.".Translate(), true));
        else
        {
            Checks.Add(customer?.TaxNumber is { Length: 15 }
                ? new UaeCheckRow("The customer's TRN has 15 digits.".Translate(), true)
                : new UaeCheckRow("The customer's TRN should have 15 digits.".Translate(), false));
            Checks.Add(new UaeCheckRow("The customer's address has an emirate.".Translate(), !string.IsNullOrWhiteSpace(details?.Emirate)));
        }
        Checks.Add(new UaeCheckRow("Every line is standard rated at 5% or zero-rated, with its VAT in AED.".Translate(),
            _invoice.LineItems.All(l => l.TaxRate is 0.05m or 0m)));
        Checks.Add(new UaeCheckRow("A due date and the IBAN to pay are on it.".Translate(), !string.IsNullOrWhiteSpace(_data.Settings.Company.EInvoicing?.Iban)));
        if (positions.Contains(7) || positions.Contains(8))
            Checks.Add(new UaeCheckRow("A delivery address, which e-commerce and exports need.".Translate(), !string.IsNullOrWhiteSpace(customer?.Address.Street)));
        OnPropertyChanged(nameof(CanSend));
    }

    [RelayCommand]
    private async Task Send()
    {
        if (_invoice == null || !CanSend)
            return;
        var details = _invoice.EInvoiceDetails ??= new InvoiceEInvoiceDetails();
        var flagsBefore = details.UaeTransactionFlags;
        var typesBefore = details.UaeItemTypes;
        details.UaeTransactionFlags = FlagText;
        details.UaeItemTypes = Lines.Select(l => l.SelectedType.Value).ToList();
        if (_data != null && UaeModule.Rewrite(_data, _invoice) is { Count: > 0 } problems)
        {
            details.UaeTransactionFlags = flagsBefore;
            details.UaeItemTypes = typesBefore;
            Checks.Clear();
            foreach (var problem in problems)
                Checks.Add(new UaeCheckRow(problem.Meaning.Translate(), false));
            OnPropertyChanged(nameof(CanSend));
            return;
        }
        App.CompanyManager?.MarkAsChanged();
        IsOpen = false;
        await App.RunEInvoiceOutboxAsync();
    }

    [RelayCommand]
    private void Close() => IsOpen = false;
}
