using CommunityToolkit.Mvvm.ComponentModel;

namespace ArgoBooks.ViewModels;

/// <summary>One invoice a payment pays, with what it owes and how much of the payment goes to it.</summary>
public partial class PaymentAllocationRow : ObservableObject
{
    public string InvoiceId { get; init; } = string.Empty;

    public string InvoiceNumber { get; init; } = string.Empty;

    public DateTime IssueDate { get; init; }

    public string IssueDateFormatted => IssueDate.ToString(Core.Data.DateFormats.Short);

    /// <summary>What the invoice owes without the payment being edited.</summary>
    public decimal Owes { get; init; }

    public string OwesFormatted { get; init; } = string.Empty;

    /// <summary>The invoice the payment was started from, which the payment always pays.</summary>
    public bool IsStartingInvoice { get; init; }

    /// <summary>How zero reads in the currency's places.</summary>
    public string ZeroText { get; init; } = "0.00";

    private bool _isTicked;

    public bool IsTicked
    {
        get => _isTicked;
        set
        {
            if (!value && IsStartingInvoice)
            {
                OnPropertyChanged();
                return;
            }

            if (SetProperty(ref _isTicked, value) && !value)
                Applied = ZeroText;
        }
    }

    /// <summary>The amount applied to this invoice, as typed, like the payment's own amount.</summary>
    [ObservableProperty]
    private string _applied = "0.00";
}
