using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Corrections;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Services.Brazil;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using CommunityToolkit.Mvvm.ComponentModel;

namespace ArgoBooks.ViewModels;

/// <summary>The correction window's part for a Brazilian NFS-e: cancelling it with a motive, or issuing a substitute that names it.</summary>
public partial class EInvoiceCorrectionModalViewModel
{
    public bool IsBrazil => _invoice?.EInvoice?.Country == EInvoiceCountry.Brazil;

    public IReadOnlyList<EInvoicingChoice<string>> NfseMotiveChoices =>
        (Kind == CorrectionKind.CancelInFull ? NfseMotives.Cancellation : NfseMotives.Substitution)
            .Select(m => new EInvoicingChoice<string>(m.Code, $"{m.Code} · {m.Name}")).ToList();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NfseMotiveHelp))]
    private EInvoicingChoice<string>? _nfseMotive;

    public string NfseMotiveHelp => (Kind, NfseMotive?.Value) switch
    {
        (CorrectionKind.CancelInFull, "1") => "The NFS-e has a mistake and nothing takes its place. To fix a wrong value, cancel it with this motive and issue a new invoice.".Translate(),
        (CorrectionKind.CancelInFull, "2") => "The service didn't happen, so the NFS-e shouldn't count.".Translate(),
        (CorrectionKind.CancelInFull, _) => "Any other reason. Say what it is below.".Translate(),
        (_, "01") => "Your company left the Simples Nacional for the month of the NFS-e.".Translate(),
        (_, "02") => "Your company was in the Simples Nacional for the month, and the NFS-e didn't say so.".Translate(),
        (_, "03") => "The service turned out to be immune or exempt from ISS.".Translate(),
        (_, "04") => "The service turned out not to be immune or exempt after all.".Translate(),
        (_, "05") => "Your customer rejected the NFS-e in the national portal.".Translate(),
        _ => "Any other reason, such as a wrong description. Say what it is below.".Translate()
    };

    public string NfsePeriodText => Kind == CorrectionKind.CancelInFull
        ? "{0} sets how long an NFS-e can be cancelled. Where a city sets no limit, it is 730 days after issue.".TranslateFormat(HomeCityName)
        : "The substitute keeps the customer, the competence date and the value. {0} allows it for up to 2 years after issue.".TranslateFormat(HomeCityName);

    public string ReasonLabel => IsBrazil
        ? "Reason sent to the Sefin Nacional (15 to 255 characters)".Translate()
        : IsPakistan ? "Remarks, sent to FBR and printed on the debit note".Translate()
        : ShowsReasonChoice ? "More detail, for your records (optional)".Translate()
        : "Reason, printed on the document".Translate();

    private string HomeCityName => _data == null ? string.Empty : BrazilCities.Find(BrazilCompany.HomeCity(_data))?.Name ?? string.Empty;

    private void FollowBrazilKind()
    {
        if (!IsBrazil)
            return;
        OnPropertyChanged(nameof(NfseMotiveChoices));
        OnPropertyChanged(nameof(NfsePeriodText));
        NfseMotive = NfseMotiveChoices.FirstOrDefault(m => m.Value == _note?.NfseMotive)
                     ?? NfseMotiveChoices.FirstOrDefault(m => m.Value == (Kind == CorrectionKind.CancelInFull ? "2" : NfseMotives.Other));
        if (_note != null)
            _note.NfseMotive = NfseMotive?.Value;
        IssueButtonText = Kind == CorrectionKind.CancelInFull
            ? "Send the cancellation".Translate()
            : "Issue the substitute NFS-e".Translate();
    }

    partial void OnNfseMotiveChanged(EInvoicingChoice<string>? value)
    {
        if (_note != null && IsBrazil)
            _note.NfseMotive = value?.Value;
    }

    /// <summary>The window's top lines for an NFS-e, which the Sefin Nacional knows by its number and access key.</summary>
    private void ShowBrazil(Customer? customer)
    {
        if (!IsBrazil)
            return;
        var record = _invoice!.EInvoice!;
        Title = "Cancel or replace invoice {0}".TranslateFormat(_invoice.InvoiceNumber);
        if (record.DecidedAt is { } issued)
            Subtitle = "{0} · NFS-e nº {1} issued on {2}".TranslateFormat(customer?.Name ?? string.Empty, record.Ids.NfseNumber ?? string.Empty, DateFormatService.Format(issued));
        LockInfo = "The Sefin Nacional issued this invoice as NFS-e nº {0}, so it stays as it is. Cancel the NFS-e, or issue a substitute that names its access key.".TranslateFormat(record.Ids.NfseNumber ?? string.Empty);
        DeliveryText = "The national portal, and your email with the DANFSe".Translate();
        OnPropertyChanged(nameof(ReasonLabel));
        FollowBrazilKind();
    }

    /// <summary>The before and after box for an NFS-e, which carries no sales tax but may have ISS the customer withholds.</summary>
    private void BrazilTotals(CorrectionAmounts before, CorrectionAmounts after, string currency)
    {
        var (service, withheldWord, net) = EInvoiceTexts.TotalWords(EInvoiceCountry.Brazil);
        var rate = _invoice!.Brazil is { IssWithheld: true, IssRate: { } r } ? r : (decimal?)null;
        decimal Withheld(decimal amount) => rate is { } p ? Math.Round(amount * p / 100m, 2, MidpointRounding.AwayFromZero) : 0m;
        var withheldBefore = Withheld(before.Net);
        var withheldAfter = Withheld(after.Net);
        Totals.Clear();
        Totals.Add(TotalRow(service, before.Net, after.Net, after.Net - before.Net, currency, false));
        if (rate is { } percent)
            Totals.Add(TotalRow($"{withheldWord} {percent:0.00}%", withheldBefore, withheldAfter, withheldAfter - withheldBefore, currency, false));
        Totals.Add(TotalRow(net, before.Net - withheldBefore, after.Net - withheldAfter, after.Net - withheldAfter - (before.Net - withheldBefore), currency, true));
    }

    private string BrazilNumberText(string number) => Kind == CorrectionKind.CancelInFull
        ? "None. The NFS-e itself is cancelled.".Translate()
        : "DPS {0}, next in series {1}".TranslateFormat(number, BrazilCompany.Nfse(_data!)?.DpsSeries ?? "00001");

    private string BrazilInfo(string number, decimal difference, string currency)
    {
        var nfse = _invoice!.EInvoice!.Ids.NfseNumber ?? _invoice.InvoiceNumber;
        var amount = CurrencyInfo.FormatAmount(Math.Abs(difference), currency);
        if (Kind == CorrectionKind.CancelInFull)
            return "Argo signs the cancellation of NFS-e nº {0} with your e-CNPJ and sends it to the Sefin Nacional. Once it is registered, the customer no longer owes {1}, and it leaves the month's Simples Nacional revenue.".TranslateFormat(nfse, amount);
        var first = "Argo sends DPS {0} naming NFS-e nº {1} as the one it replaces. The Sefin Nacional issues the substitute and cancels nº {1} itself.".TranslateFormat(number, nfse);
        return first + " " + "The amounts stay as they are. To change the value, cancel the NFS-e and issue a new invoice.".Translate();
    }
}
