using ArgoBooks.Core.Models.Philippines;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.DueDates;
using ArgoBooks.Core.Services.Philippines;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using CommunityToolkit.Mvvm.ComponentModel;

namespace ArgoBooks.ViewModels;

/// <summary>What the expense window works out for a Philippine company's supplier it withholds from: the tax kept back and what the supplier is paid.</summary>
public sealed record BirWithholdingCardWorking(BirAtc Atc, BirExpenseWithholding Work, decimal Total, DateTime Date);

/// <summary>The expanded withholding tax card of the expense window for a Philippine company.</summary>
public partial class BirWithholdingCardViewModel : ObservableObject
{
    private const string Pesos = "PHP";

    /// <summary>The working the card shows, or null when the company keeps no tax back from this supplier.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsShown), nameof(AtcLine), nameof(BaseText), nameof(TaxText), nameof(PayText), nameof(Note))]
    private BirWithholdingCardWorking? _working;

    public bool IsShown => Working != null;

    /// <summary>The supplier's code, what the payment is for and the rate, such as "WC100 · Rentals of real and personal property used in business · 5%".</summary>
    public string AtcLine => Working is { } w ? $"{w.Atc.Code} · {w.Atc.Nature} · {BirWithholdingDocuments.Rate(w.Atc.Rate)}" : "";

    public string BaseText => Working is { } w ? MoneyFormat.Number(w.Work.Base, Pesos) : "";

    public string TaxText => Working is { } w ? MoneyFormat.Number(w.Work.Tax, Pesos) : "";

    public string PayText => Working is { } w ? MoneyFormat.Number(w.Total - w.Work.Tax, Pesos) : "";

    /// <summary>When the tax goes to the BIR: with that month's 0619-E, or with the 1601-EQ in the quarter's last month.</summary>
    public string? Note
    {
        get
        {
            if (Working is not { Work.Tax: > 0 } w)
                return null;
            DateTime quarter = BirWithholding.QuarterOf(w.Date);
            string tax = MoneyFormat.Format(w.Work.Tax, Pesos, "₱", 2);
            string pay = w.Date.Month - quarter.Month < 2
                ? "Pay the {0} to the BIR with Form 0619-E by {1}.".TranslateFormat(tax, DateFormatService.Format(PhBirDueDates.MonthlyRemittanceDue(w.Date)))
                : "Pay the {0} to the BIR with Form 1601-EQ by {1}.".TranslateFormat(tax, DateFormatService.Format(PhBirDueDates.WithholdingReturnDue(quarter)));
            return pay + " " + "Give the supplier BIR Form 2307 for the quarter by {0}.".TranslateFormat(DateFormatService.Format(PhBirDueDates.CertificatesDue(quarter)));
        }
    }
}
