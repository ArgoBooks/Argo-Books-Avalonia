using System.Collections.ObjectModel;
using System.Globalization;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.French;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Services;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using CommunityToolkit.Mvvm.ComponentModel;

namespace ArgoBooks.ViewModels;

/// <summary>One status in a French invoice's life: reached, refused or still to come.</summary>
public sealed record FrenchStepRow(string Code, string Name, string Meaning, string By, string Time, string? Note, bool IsDone, bool IsFailed, bool ToTax)
{
    public bool IsToCome => !IsDone && !IsFailed;
    public bool HasNote => !string.IsNullOrEmpty(Note);
    public bool HasTime => !string.IsNullOrEmpty(Time);
}

/// <summary>A line of the status guide: what a status means, who sets it, and whether the tax administration receives it.</summary>
public sealed record FrenchLegendRow(string Code, string Name, string Meaning, string SetBy, bool ToTax);

/// <summary>
/// France in the details window: the invoice's statuses through the platforms, and Mark as paid, which records the payment in the
/// app's own payment window; the background work then sends the Encaissée the payment owes.
/// </summary>
public partial class EInvoiceDetailsModalViewModel
{
    public const string MarkCashed = "MarkCashed";
    public const string StatusGuide = "StatusGuide";

    private static EventHandler? _frenchPaymentSaved;

    /// <summary>Opens the record-payment window for the invoice, with its balance due filled in; tests put a stand-in here.</summary>
    internal Action<string> OpenPaymentWindow { get; set; } = invoiceId =>
    {
        if (App.PaymentModalsViewModel is not { } payments)
            return;
        CreateModalSubscription.RearmOnce(ref _frenchPaymentSaved, h => payments.PaymentSaved += h, h => payments.PaymentSaved -= h,
            () => _ = App.RunEInvoiceOutboxAsync());
        payments.OpenAddModalForInvoice(invoiceId);
    };

    [ObservableProperty]
    private bool _isFrance;

    public ObservableCollection<FrenchStepRow> FrenchSteps { get; } = [];

    public IReadOnlyList<FrenchLegendRow> FrenchLegend { get; } = FrenchStatuses.All
        .Select(s => new FrenchLegendRow(s.Code.ToString(CultureInfo.InvariantCulture), s.Name, s.Meaning.Translate(), PartyWords(s.SetBy, null), s.ToTaxAdministration))
        .ToList();

    [ObservableProperty]
    private bool _isLegendOpen;

    private string PlatformName => FrenchPlatforms.For(_data?.Settings.EInvoicing?.France?.Platform ?? FrenchPlatform.SuperPdp).Name;

    // French invoices go to the company, so the window names it rather than the contact person.
    private string? FrenchCustomerName => _customer?.CompanyName is { } company && !string.IsNullOrWhiteSpace(company) ? company : _customer?.Name;

    private void FillFrance(EInvoiceRecord record)
    {
        IsFrance = record.Country == EInvoiceCountry.France && record.France != null;
        FrenchSteps.Clear();
        if (!IsFrance || record.France is not { } track)
            return;

        SystemTitle = PlatformName;
        FrenchSummary();
        Chip = EInvoiceTexts.ChipFor(record);
        var latest = track.Latest;
        Sentence = latest == null
            ? "Waiting to go to {0}.".TranslateFormat(PlatformName)
            : latest.Code switch
            {
                FrenchStatuses.PaymentSent when BalanceDue > 0 => CashingApplies
                    ? "The customer says the payment is on its way. When it reaches your account, mark the invoice paid: Argo then sends {0} the Encaissée, which tells the tax administration your VAT is due.".TranslateFormat(PlatformName)
                    : "The customer says the payment is on its way. Mark the invoice paid when it reaches your account.".Translate(),
                FrenchStatuses.Cashed => "You were paid, and {0} passed the Encaissée to the customer and the tax administration. Its VAT goes on the return for the month you were paid.".TranslateFormat(PlatformName),
                FrenchStatuses.Refused => "The customer refused the invoice, and the tax administration was told. To put it right, issue a credit note (avoir) and a new invoice.".Translate(),
                FrenchStatuses.Rejected => "{0} turned the invoice down before the customer got it. For tax purposes it was never issued, so fix it and send it again with the same number.".TranslateFormat(PlatformName),
                _ => FrenchStatuses.Find(latest.Code)?.Meaning.Translate() ?? string.Empty
            };
        LockLine = latest?.Code == FrenchStatuses.Rejected
            ? null
            : "Locked because it went through {0}. To change it, issue a credit note (avoir) or a corrective invoice, which goes the same way.".TranslateFormat(PlatformName);

        Identifiers.Clear();
        void Id(string label, string? value)
        {
            if (!string.IsNullOrWhiteSpace(value))
                Identifiers.Add(new EInvoiceField(label, value));
        }
        Id("{0} invoice ID".TranslateFormat(PlatformName), track.PlatformInvoiceId);
        Id("Sent to (directory address)".Translate(), track.RecipientAddress);
        Id("File".Translate(), record.FileName is { } name ? $"{name} · Factur-X EN 16931" : null);

        var ended = track.Has(FrenchStatuses.Refused) || track.Has(FrenchStatuses.Rejected);
        foreach (var status in track.Events.OrderBy(e => e.At).ThenBy(e => e.Code))
        {
            var info = FrenchStatuses.Find(status.Code);
            var failed = status.Code is FrenchStatuses.Refused or FrenchStatuses.Rejected or FrenchStatuses.RoutingError;
            var note = status.Code == FrenchStatuses.Cashed && status.Amount is { } cashed
                ? cashed < 0 ? "{0} paid back".TranslateFormat(CurrencyInfo.FormatAmount(-cashed, "EUR")) : "{0} received".TranslateFormat(CurrencyInfo.FormatAmount(cashed, "EUR"))
                : status.Reason is { } reason ? (status.Note is { } said ? $"{reason} · “{said}”" : reason) : status.Note;
            FrenchSteps.Add(new FrenchStepRow(status.Code.ToString(CultureInfo.InvariantCulture), info?.Name ?? status.Code.ToString(CultureInfo.InvariantCulture),
                info?.Meaning.Translate() ?? string.Empty, PartyWords(status.By, FrenchCustomerName), EInvoiceTexts.HistoryTime(status.At), note,
                IsDone: !failed, IsFailed: failed, ToTax: info?.ToTaxAdministration == true));
        }
        if (!ended)
            foreach (var code in FrenchStatuses.MainPath.Where(c => !track.Has(c) && c > (latest?.Code ?? 0)))
            {
                var info = FrenchStatuses.Find(code)!;
                FrenchSteps.Add(new FrenchStepRow(code.ToString(CultureInfo.InvariantCulture), info.Name, info.Meaning.Translate(),
                    PartyWords(info.SetBy, FrenchCustomerName), string.Empty, null, IsDone: false, IsFailed: false, ToTax: info.ToTaxAdministration));
            }

        FrenchActions(record, track);
    }

    private void FrenchSummary()
    {
        var company = FrenchCustomerName;
        if (_note == null && _invoice != null && company != null)
            Subtitle = "{0} · {1}".TranslateFormat(company, CurrencyInfo.FormatAmount(_invoice.Total, _invoice.OriginalCurrency ?? "EUR"));
        var siren = _customer?.EInvoicing?.LegalId;
        for (var i = 0; i < SummaryFields.Count; i++)
        {
            var field = SummaryFields[i];
            if (field.Label == "Customer".Translate() && company != null)
                SummaryFields[i] = field with { Value = company };
            else if (field.Label == EInvoiceTexts.TaxIdLabel(EInvoiceCountry.France) && FrenchIds.IsSiren(siren))
                SummaryFields[i] = new EInvoiceField("SIREN", FrenchIds.Spaced(siren));
        }
    }

    // What the customer still owes, which the payment window fills in and the footer button is offered for.
    private decimal BalanceDue => _invoice == null || _data == null ? 0m : InvoiceTotalsService.Owes(_invoice, _data.Payments);

    private bool CashingApplies => FrenchCashing.Applies(_data?.Settings.EInvoicing?.France,
        _invoice?.EInvoiceDetails?.FranceCategory ?? FrenchOperationCategory.Services);

    private void FrenchActions(EInvoiceRecord record, FrenchInvoiceTrack track)
    {
        var insert = Math.Max(0, Actions.Count - (Actions.LastOrDefault()?.IsPrimary == true ? 1 : 0));
        Actions.Insert(insert, new EInvoiceAction(StatusGuide, "What the statuses mean".Translate(), false));
        if (_note != null || track.Has(FrenchStatuses.Refused) || track.Has(FrenchStatuses.Rejected) || BalanceDue <= 0)
            return;
        foreach (var primary in Actions.Where(a => a.IsPrimary).ToList())
        {
            Actions.Remove(primary);
            Actions.Add(primary with { IsPrimary = false });
        }
        Actions.Add(new EInvoiceAction(MarkCashed, "Mark as paid".Translate(), true));
    }

    private static string PartyWords(FrenchStatusParty party, string? customer) => party switch
    {
        FrenchStatusParty.Seller => "You".Translate(),
        FrenchStatusParty.SellerPlatform => "Your platform".Translate(),
        FrenchStatusParty.BuyerPlatform => "The customer's platform".Translate(),
        FrenchStatusParty.Agent => "The customer's agent".Translate(),
        _ => customer ?? "The customer".Translate()
    };

    private bool RunFrenchAction(string key)
    {
        switch (key)
        {
            case StatusGuide:
                IsLegendOpen = !IsLegendOpen;
                return true;
            case MarkCashed:
                RecordFrenchPayment();
                return true;
            default:
                return false;
        }
    }

    // The payment goes into the books like any other, and the Encaissée it owes follows from it in the background.
    private void RecordFrenchPayment()
    {
        if (_invoice is not { } invoice)
            return;
        CloseWindow();
        OpenPaymentWindow(invoice.Id);
    }
}
