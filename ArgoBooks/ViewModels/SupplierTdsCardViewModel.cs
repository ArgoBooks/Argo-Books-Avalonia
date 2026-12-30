using System.Globalization;
using ArgoBooks.Core.Models.India;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.India;
using ArgoBooks.Core.Validation;
using ArgoBooks.Localization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace ArgoBooks.ViewModels;

/// <summary>The TDS card of the expense window for an Indian company: what to take from the supplier's bill, and why.</summary>
public partial class SupplierTdsCardViewModel : ObservableObject
{
    /// <summary>The working the card shows, or null when the supplier isn't one the company deducts TDS from.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsShown), nameof(TakesTds), nameof(ShowNoTdsLine), nameof(HasEarlierBills),
        nameof(ShowDepositNote), nameof(TdsBillKind), nameof(TdsThisBill), nameof(TdsThisBillLimit), nameof(TdsPeriodLabel), nameof(TdsThisYear),
        nameof(TdsThisYearLimit), nameof(TdsOnThisBill), nameof(TdsOnThisBillNote), nameof(TdsOnEarlierBills), nameof(TdsEarlierBillNote),
        nameof(TdsToTake), nameof(TdsPaySupplier), nameof(TdsDepositNote), nameof(NoTdsLine))]
    private SupplierTdsWorking? _working;

    public bool IsShown => Working != null;

    public bool TakesTds => Working?.State == SupplierTdsState.TakesTds;

    public bool ShowNoTdsLine => Working != null && !TakesTds;

    public bool HasEarlierBills => Working?.EarlierBills.Count > 0;

    public bool ShowDepositNote => Working?.ToTake > 0;

    /// <summary>What the supplier is paid for and the rate, such as "Contract work (was section 194C) · 1%, individual".</summary>
    public string TdsBillKind => Working is { } w ? $"{PaymentLabel(w.Payment)} · {RateText(w)}" : "";

    public string TdsThisBill => Working is { } w ? Amount(w.Base) : "";

    public string? TdsThisBillLimit => Working is { BillLimit: { } limit } w ? Limit(w.OverBillLimit, limit) : null;

    public string TdsPeriodLabel => Working?.IsMonthly == true ? "This month with this supplier".Translate() : "This year with this supplier".Translate();

    public string TdsThisYear => Working is { } w ? Amount(w.PeriodTotal) : "";

    public string? TdsThisYearLimit => Working is { } w ? Limit(w.OverPeriodLimit, w.PeriodLimit) : null;

    public string TdsOnThisBill => Working is { } w ? Amount(w.OnThisBill) : "";

    /// <summary>For goods, which part of the bill the TDS is on, since only purchases over ₹50 lakh in the year take it; for a bill a later one caught up, where that TDS was taken.</summary>
    public string? TdsOnThisBillNote => Working switch
    {
        { TakenOnLaterBills: > 0, LaterBillDate: { } later } w =>
            "{0} taken on the bill of {1}".TranslateFormat(RupeesWhole(w.TakenOnLaterBills), later.ToString("dd-MM-yyyy", CultureInfo.InvariantCulture)),
        { Payment: TdsPayment.BuyingGoods, State: SupplierTdsState.TakesTds } w =>
            "on {0}, the part over {1}".TranslateFormat(RupeesWhole(w.TaxedOnThisBill), RupeesWhole(w.PeriodLimit)),
        _ => null
    };

    public string TdsOnEarlierBills => Working is { } w ? Amount(w.OnEarlierBills) : "";

    public string? TdsEarlierBillNote
    {
        get
        {
            if (Working is not { } w || w.EarlierBills.Count == 0)
                return null;
            var bills = w.EarlierBills.DistinctBy(r => r.EarlierBillId).ToList();
            var amount = RupeesWhole(w.EarlierBills.Sum(r => r.Base));
            if (bills.Count == 1)
            {
                var date = bills[0].EarlierBillDate?.ToString("dd-MM-yyyy", CultureInfo.InvariantCulture) ?? "";
                return w.IsMonthly
                    ? "bill of {0} ({1}), now over the monthly limit".TranslateFormat(date, amount)
                    : "bill of {0} ({1}), now over the yearly limit".TranslateFormat(date, amount);
            }
            return w.IsMonthly
                ? "{0} bills ({1}), now over the monthly limit".TranslateFormat(bills.Count, amount)
                : "{0} bills ({1}), now over the yearly limit".TranslateFormat(bills.Count, amount);
        }
    }

    public string TdsToTake => Working is { } w ? Amount(w.ToTake) : "";

    public string TdsPaySupplier => Working is { } w ? Amount(w.PayTheSupplier) : "";

    public string? TdsDepositNote
    {
        get
        {
            var deposit = Working switch
            {
                { ToTake: > 0, Form141: true } => "You don't need a TAN for this. Pay it with Form 141 within 30 days of the month end.".Translate(),
                { ToTake: > 0 } w => "Pay the {0} to the government by {1}.".TranslateFormat(RupeesWhole(w.ToTake), w.DepositDue.ToString("d MMMM yyyy")),
                _ => null
            };
            return Working is { LeftForNextBill: > 0 } left && deposit != null
                ? deposit + " " + "The TDS on the other {0} of earlier bills comes off this supplier's next bill, as it can't be more than this bill.".TranslateFormat(RupeesWhole(left.LeftForNextBill))
                : deposit;
        }
    }

    /// <summary>The one line the card shows while no TDS is taken.</summary>
    public string? NoTdsLine => Working switch
    {
        { State: SupplierTdsState.NotAGoodsBuyer } => "No TDS: buying goods takes TDS only when last year's turnover was over ₹10 crore.".Translate(),
        { State: SupplierTdsState.UnderLimits, IsMonthly: true } w =>
            "No TDS yet. This month with this supplier: {0} of {1}.".TranslateFormat(RupeesWhole(w.PeriodTotal), RupeesWhole(w.PeriodLimit)),
        { State: SupplierTdsState.UnderLimits } w =>
            "No TDS yet. This year with this supplier: {0} of {1}.".TranslateFormat(RupeesWhole(w.PeriodTotal), RupeesWhole(w.PeriodLimit)),
        _ => null
    };

    private static string PaymentLabel(TdsPayment payment) =>
        IndiaFieldText.TdsPayments().FirstOrDefault(p => p.Value == payment)?.Label ?? payment.ToString();

    private static string RateText(SupplierTdsWorking working)
    {
        var rate = IndiaFieldText.Percent(working.Rate);
        if (working.Certificate is { } certificate)
            return "{0} under certificate {1}".TranslateFormat(rate, certificate);
        if (working.NoPan)
            return "{0}, no PAN".TranslateFormat(rate);
        if (working.Payment != TdsPayment.ContractWork || working.Form141)
            return rate;
        return IndianIds.PanHolder(working.Pan) switch
        {
            "Individual" => "{0}, individual".TranslateFormat(rate),
            "HUF" => "{0}, HUF".TranslateFormat(rate),
            _ => "{0}, firm or company".TranslateFormat(rate)
        };
    }

    private static string Limit(bool over, decimal limit) =>
        over ? "over {0}".TranslateFormat(RupeesWhole(limit)) : "not over {0}".TranslateFormat(RupeesWhole(limit));

    /// <summary>An amount in a card whose heading is in rupees: 38,000.00.</summary>
    private static string Amount(decimal amount) => MoneyFormat.Number(amount, SupplierTds.Rupees);

    /// <summary>A rupee amount in whole rupees: ₹30,000.</summary>
    private static string RupeesWhole(decimal amount) => MoneyFormat.Format(amount, SupplierTds.Rupees, "₹", 0);
}
