using ArgoBooks.Core.Enums;

namespace ArgoBooks.Core.Models.Contractors;

/// <summary>One contractor's line on Australia's taxable payments annual report, built on demand from the expenses paid to them.</summary>
public class TaxablePaymentsPayee
{
    public string SupplierId { get; set; } = string.Empty;

    public ContractorKind Kind { get; set; } = ContractorKind.Person;

    /// <summary>The name shown to the user and at the start of a message about this contractor.</summary>
    public string DisplayName { get; set; } = string.Empty;

    public string GivenName { get; set; } = string.Empty;

    public string Surname { get; set; } = string.Empty;

    /// <summary>The business name, for a contractor who isn't a person.</summary>
    public string BusinessName { get; set; } = string.Empty;

    /// <summary>The contractor's ABN, digits only, or empty when they haven't quoted one.</summary>
    public string Abn { get; set; } = string.Empty;

    public Common.Address Address { get; set; } = new();

    public string Phone { get; set; } = string.Empty;

    /// <summary>Everything paid in the year in whole Australian dollars, GST included.</summary>
    public decimal GrossPaid { get; set; }

    /// <summary>The GST inside <see cref="GrossPaid"/>, in whole Australian dollars.</summary>
    public decimal Gst { get; set; }

    /// <summary>Tax withheld because no ABN was quoted, which Argo Books doesn't record, so it stays 0.</summary>
    public decimal TaxWithheld { get; set; }

    /// <summary>Foreign payments still waiting on an exchange rate, which are not in the amounts.</summary>
    public int PendingPayments { get; set; }

    public bool IsPerson => Kind == ContractorKind.Person;
}

/// <summary>A whole financial year's taxable payments annual report: the payer's details and one line per contractor.</summary>
public class TaxablePaymentsReport
{
    /// <summary>The calendar year the financial year ends in, so 2026 is the year from 1 July 2025 to 30 June 2026.</summary>
    public int YearEnding { get; set; }

    public DateTime Start { get; set; }

    public DateTime End { get; set; }

    public string PayerName { get; set; } = string.Empty;

    /// <summary>The payer's ABN, digits only.</summary>
    public string PayerAbn { get; set; } = string.Empty;

    public Common.Address PayerAddress { get; set; } = new();

    public string ContactName { get; set; } = string.Empty;

    public string ContactPhone { get; set; } = string.Empty;

    public List<TaxablePaymentsPayee> Payees { get; set; } = [];

    /// <summary>Contractors left off because they refunded more in the year than they were paid, so the report for the year they were paid needs correcting.</summary>
    public List<TaxablePaymentsPayee> RefundedMoreThanPaid { get; set; } = [];

    /// <summary>Whether a foreign payment in the year still waits on an exchange rate, so the amounts are not final yet.</summary>
    public bool IsWaitingOnRates => Payees.Any(p => p.PendingPayments > 0);

    public decimal TotalGrossPaid => Payees.Sum(p => p.GrossPaid);

    public decimal TotalGst => Payees.Sum(p => p.Gst);

    public decimal TotalTaxWithheld => Payees.Sum(p => p.TaxWithheld);
}
