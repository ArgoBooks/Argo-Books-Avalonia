using System.Collections.ObjectModel;
using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.French;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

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

/// <summary>France in the details window: the invoice's statuses through the platforms, and the Encaissée the owner sends when paid.</summary>
public partial class EInvoiceDetailsModalViewModel
{
    public const string MarkCashed = "MarkCashed";
    public const string StatusGuide = "StatusGuide";

    /// <summary>Stands in for the company's platform when set, as tests do; null sends to the platform.</summary>
    internal Func<CompanyData, EInvoiceRecord, FrenchStatusEvent, Task<string?>>? SendFrenchStatus { get; set; }

    // Null once the status went, else the words for why not.
    private Task<string?> SendToPlatformAsync(CompanyData data, EInvoiceRecord record, FrenchStatusEvent status) =>
        SendFrenchStatus?.Invoke(data, record, status)
        ?? FrenchPlatformActions.SendStatusAsync(data, record.France!, status, _invoice?.OriginalCurrency ?? "EUR");

    [ObservableProperty]
    private bool _isFrance;

    public ObservableCollection<FrenchStepRow> FrenchSteps { get; } = [];

    public IReadOnlyList<FrenchLegendRow> FrenchLegend { get; } = FrenchStatuses.All
        .Select(s => new FrenchLegendRow(s.Code.ToString(CultureInfo.InvariantCulture), s.Name, s.Meaning.Translate(), PartyWords(s.SetBy, null), s.ToTaxAdministration))
        .ToList();

    [ObservableProperty]
    private bool _isLegendOpen;

    [ObservableProperty]
    private bool _isCashPanelOpen;

    [ObservableProperty]
    private DateTimeOffset? _cashDate;

    [ObservableProperty]
    private string _cashAmount = string.Empty;

    public ObservableCollection<EInvoiceField> CashRates { get; } = [];

    [ObservableProperty]
    private string _cashHint = string.Empty;

    [ObservableProperty]
    private string _cashHeading = string.Empty;

    private string PlatformName => FrenchPlatforms.For(_data?.Settings.EInvoicing?.France?.Platform ?? FrenchPlatform.SuperPdp).Name;

    // French invoices go to the company, so the window names it rather than the contact person.
    private string? FrenchCustomerName => _customer?.CompanyName is { } company && !string.IsNullOrWhiteSpace(company) ? company : _customer?.Name;

    private EInvoiceAction? _hiddenMarkCashed;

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
                FrenchStatuses.PaymentSent when CashedSoFar(track) < InvoiceTotal =>
                    "The customer says the payment is on its way. When it reaches your account, mark the invoice paid so {0} tells the tax administration your VAT is due.".TranslateFormat(PlatformName),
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
                ? "{0} received".TranslateFormat(CurrencyInfo.FormatAmount(cashed, "EUR"))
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

    private decimal InvoiceTotal => _invoice?.Total ?? 0m;

    private static decimal CashedSoFar(FrenchInvoiceTrack track) => FrenchStatuses.CashedSoFar(track);

    private void FrenchActions(EInvoiceRecord record, FrenchInvoiceTrack track)
    {
        var insert = Math.Max(0, Actions.Count - (Actions.LastOrDefault()?.IsPrimary == true ? 1 : 0));
        Actions.Insert(insert, new EInvoiceAction(StatusGuide, "What the statuses mean".Translate(), false));
        if (_note != null || track.Has(FrenchStatuses.Refused) || track.Has(FrenchStatuses.Rejected) || CashedSoFar(track) >= InvoiceTotal)
            return;
        foreach (var primary in Actions.Where(a => a.IsPrimary).ToList())
        {
            Actions.Remove(primary);
            Actions.Add(primary with { IsPrimary = false });
        }
        Actions.Add(new EInvoiceAction(MarkCashed, "Mark as paid (Encaissée)".Translate(), true));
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
                OpenCashPanel();
                return true;
            default:
                return false;
        }
    }

    /// <summary>Fills the Encaissée panel from the invoice: the day it was paid and what is still owed, split over its VAT rates.</summary>
    public void OpenCashPanel()
    {
        if (_invoice == null || Record?.France is not { } track)
            return;
        var paid = _data?.Payments.Where(p => p.InvoiceId == _invoice.Id && !p.IsRefund).OrderBy(p => p.Date).LastOrDefault();
        CashDate = new DateTimeOffset((paid?.Date ?? _now()).Date);
        var owed = InvoiceTotal - CashedSoFar(track);
        CashAmount = owed.ToString("N2", CultureInfo.CurrentCulture);
        FillCashRates(owed);
        var settings = _data?.Settings.EInvoicing?.France;
        var dueOnPayment = settings is not { VatOnDebits: true } && _invoice.EInvoiceDetails?.FranceCategory != FrenchOperationCategory.Goods;
        CashHeading = "Mark as paid (Encaissée)".Translate();
        CashHint = dueOnPayment
            ? "{0} passes this to {1} and to the tax administration. The VAT on it is then due on your return for the month you were paid.".TranslateFormat(PlatformName, FrenchCustomerName ?? "the customer".Translate())
            : "You pay VAT when you invoice, so this only tells {0} the invoice is settled.".TranslateFormat(FrenchCustomerName ?? "the customer".Translate());
        IsLegendOpen = false;
        IsCashPanelOpen = true;
    }

    partial void OnCashAmountChanged(string value)
    {
        if (decimal.TryParse(value, NumberStyles.Number, CultureInfo.CurrentCulture, out var amount))
            FillCashRates(amount);
    }

    private void FillCashRates(decimal amount)
    {
        CashRates.Clear();
        foreach (var share in CashShares(amount))
        {
            var vat = Math.Round(share.Amount * share.Rate / (100m + share.Rate), 2, MidpointRounding.AwayFromZero);
            CashRates.Add(new EInvoiceField("At {0}%".TranslateFormat(share.Rate.ToString("0.##", CultureInfo.CurrentCulture)),
                "{0}, of which VAT {1}".TranslateFormat(CurrencyInfo.FormatAmount(share.Amount, "EUR"), CurrencyInfo.FormatAmount(vat, "EUR"))));
        }
    }

    // Shared in proportion to each VAT rate's part of the total, with the last rate taking the rounding, as the background work does.
    private List<FrenchRateAmount> CashShares(decimal amount)
    {
        var shares = new List<FrenchRateAmount>();
        if (_invoice == null)
            return shares;
        var rates = _invoice.TaxParts.GroupBy(p => p.Percent).Select(g => (Rate: g.Key, Gross: g.Sum(p => p.Taxable + p.Amount))).Where(r => r.Gross != 0).ToList();
        var total = rates.Sum(r => r.Gross);
        var left = amount;
        for (var i = 0; i < rates.Count; i++)
        {
            var share = i == rates.Count - 1 ? left : Math.Round(amount * rates[i].Gross / total, 2, MidpointRounding.AwayFromZero);
            left -= share;
            shares.Add(new FrenchRateAmount { Rate = rates[i].Rate, Amount = share });
        }
        return shares;
    }

    // The panel has its own send button, so the footer's button that opened it steps aside while it is open.
    partial void OnIsCashPanelOpenChanged(bool value)
    {
        if (value && Actions.FirstOrDefault(a => a.Key == MarkCashed) is { } mark)
        {
            _hiddenMarkCashed = mark;
            Actions.Remove(mark);
        }
        else if (!value && _hiddenMarkCashed is { } hidden)
        {
            _hiddenMarkCashed = null;
            if (!Actions.Contains(hidden))
                Actions.Add(hidden);
        }
    }

    [RelayCommand]
    private void CancelCash() => IsCashPanelOpen = false;

    [RelayCommand]
    private async Task SendCashed()
    {
        if (_data == null || Record is not { France: { } track } record || IsBusy)
            return;
        var owed = InvoiceTotal - CashedSoFar(track);
        if (!decimal.TryParse(CashAmount, NumberStyles.Number, CultureInfo.CurrentCulture, out var amount) || amount <= 0)
        {
            Message = "Enter the amount you were paid.".Translate();
            return;
        }
        if (amount > owed + 0.005m)
        {
            Message = "That is more than the {0} still owed on the invoice.".TranslateFormat(CurrencyInfo.FormatAmount(owed, "EUR"));
            return;
        }
        if (CashDate is { } day && day.Date > _now().Date)
        {
            Message = "The payment date can't be in the future.".Translate();
            return;
        }
        IsBusy = true;
        try
        {
            var status = new FrenchStatusEvent
            {
                Code = FrenchStatuses.Cashed, At = (CashDate ?? new DateTimeOffset(_now())).Date.Add(_now().TimeOfDay), By = FrenchStatusParty.Seller, Amount = amount,
                ByRate = CashShares(amount)
            };
            if (await SendToPlatformAsync(_data, record, status) is { } problem)
            {
                Message = problem.Translate();
                return;
            }
            track.Events.Add(status);
            record.Log(_now(), string.Format(CultureInfo.InvariantCulture, "Encaissée sent to {0}", PlatformName));
            IsCashPanelOpen = false;
            Changed("Sent. {0} passes the Encaissée on within the day.".TranslateFormat(PlatformName));
        }
        finally
        {
            IsBusy = false;
        }
    }
}
