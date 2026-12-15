using ArgoBooks.Core.Enums;

namespace ArgoBooks.Core.Models.Contractors;

/// <summary>One contractor's 1099-NEC for one tax year, built on demand from the expenses paid to them.</summary>
public class Form1099NecSlip
{
    public string SupplierId { get; set; } = string.Empty;

    public ContractorKind Kind { get; set; } = ContractorKind.Person;

    public string GivenName { get; set; } = string.Empty;

    public string Surname { get; set; } = string.Empty;

    /// <summary>The registered name of a business.</summary>
    public string BusinessName { get; set; } = string.Empty;

    /// <summary>The name shown to the user and at the start of a message about this contractor.</summary>
    public string DisplayName { get; set; } = string.Empty;

    /// <summary>The recipient's SSN or EIN, digits only.</summary>
    public string Tin { get; set; } = string.Empty;

    public Common.Address Address { get; set; } = new();

    /// <summary>What the expenses add up to, before any saved amount replaces it.</summary>
    public decimal WorkedAmount { get; set; }

    /// <summary>Box 1a, the amount on the form: the saved amount when there is one, else the worked amount.</summary>
    public decimal Compensation { get; set; }

    /// <summary>True when <see cref="Compensation"/> is a saved amount rather than the worked one.</summary>
    public bool IsEdited { get; set; }

    /// <summary>Foreign payments still waiting on an exchange rate, which are not in the amount.</summary>
    public int PendingPayments { get; set; }
}

/// <summary>A whole year's 1099-NEC filing: every form plus the payer details.</summary>
public class Form1099NecReturn
{
    public int TaxYear { get; set; }

    public string PayerName { get; set; } = string.Empty;

    public Common.Address PayerAddress { get; set; } = new();

    /// <summary>The payer's EIN, digits only.</summary>
    public string PayerEin { get; set; } = string.Empty;

    public string PayerPhone { get; set; } = string.Empty;

    public List<Form1099NecSlip> Slips { get; set; } = [];

    /// <summary>Display names of contractors paid as corporations, who get no 1099-NEC.</summary>
    public List<string> LeftOutCorporations { get; set; } = [];

    public decimal TotalCompensation => Slips.Sum(s => s.Compensation);
}
