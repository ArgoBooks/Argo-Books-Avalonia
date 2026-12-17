using ArgoBooks.Core.Enums;

namespace ArgoBooks.Core.Models.Payroll;

/// <summary>One contractor's T4A for one tax year, built on demand from the expenses paid to them.</summary>
public class T4ASlip
{
    public string SupplierId { get; set; } = string.Empty;

    public ContractorKind Kind { get; set; } = ContractorKind.Person;

    public string Surname { get; set; } = string.Empty;

    public string GivenName { get; set; } = string.Empty;

    /// <summary>Second given name's initial, if there is one. One character.</summary>
    public string Initial { get; set; } = string.Empty;

    /// <summary>The registered name of a business or corporation.</summary>
    public string BusinessName { get; set; } = string.Empty;

    public string Sin { get; set; } = string.Empty;

    public string BusinessNumber { get; set; } = string.Empty;

    public Common.Address Address { get; set; } = new();

    /// <summary>What the expenses add up to, before any saved amount replaces it.</summary>
    public decimal WorkedAmount { get; set; }

    /// <summary>Box 048, the amount on the slip: the saved amount when there is one, else the worked amount.</summary>
    public decimal Fees { get; set; }

    /// <summary>True when <see cref="Fees"/> is a saved amount rather than the worked one.</summary>
    public bool IsEdited { get; set; }

    /// <summary>Foreign payments still waiting on an exchange rate, which are not in the amount.</summary>
    public int PendingPayments { get; set; }

    /// <summary>The name shown to the user and at the start of a message about this contractor.</summary>
    public string DisplayName { get; set; } = string.Empty;
}

/// <summary>A whole year's T4A filing: every slip plus the payer details the summary needs.</summary>
public class T4AReturn
{
    public int TaxYear { get; set; }

    /// <summary>BN15, in the form 000000000RP0000.</summary>
    public string PayrollAccountNumber { get; set; } = string.Empty;

    public string PayerName { get; set; } = string.Empty;

    public Common.Address PayerAddress { get; set; } = new();

    public string ContactName { get; set; } = string.Empty;

    public string ContactPhone { get; set; } = string.Empty;

    public string ContactEmail { get; set; } = string.Empty;

    /// <summary>The language CRA should correspond in, "E" or "F".</summary>
    public string LanguageCode { get; set; } = "E";

    public List<T4ASlip> Slips { get; set; } = [];

    public T4ReportType ReportType { get; set; } = T4ReportType.Original;

    /// <summary>Why the return was amended; used for report type A only.</summary>
    public string AmendmentNote { get; set; } = string.Empty;

    public decimal TotalFees => Slips.Sum(s => s.Fees);
}
