namespace ArgoBooks.Core.Services.Integrations;

/// <summary>A file picked for the Wise statement import: its name, for messages, and its bytes.</summary>
public sealed record WiseStatementFile(string Name, byte[] Content);

/// <summary>One Wise balance's statement in its own currency, from one file or several files of the same balance.</summary>
public sealed class WiseStatement
{
    public required string Currency { get; init; }

    /// <summary>The balance's IBAN or account number, which Wise's CAMT.053 files give and its CSV files do not.</summary>
    public string? AccountNumber { get; set; }

    /// <summary>The business the balance belongs to, when the file names it.</summary>
    public string? HolderName { get; set; }

    public decimal? OpeningBalance { get; set; }

    public decimal? ClosingBalance { get; set; }

    public DateTime? StartDate { get; set; }

    /// <summary>The last day the statement covers.</summary>
    public DateTime? EndDate { get; set; }

    /// <summary>The lines, oldest first.</summary>
    public List<WiseStatementLine> Lines { get; } = [];
}

/// <summary>One line of a Wise statement as the file writes it, before it goes into Bank Matching.</summary>
public sealed class WiseStatementLine
{
    /// <summary>Wise's own id for the transaction, such as TRANSFER-1234 or CARD-249281; both halves of a conversion carry the same one.</summary>
    public required string Id { get; init; }

    public DateTime Date { get; init; }

    /// <summary>The moment Wise gives the transaction, which only orders the lines of one day.</summary>
    public DateTime? Time { get; init; }

    /// <summary>What left or reached the balance with any fee inside it: negative for money out.</summary>
    public decimal Amount { get; init; }

    /// <summary>Wise's fees inside the amount, or 0.</summary>
    public decimal Fees { get; init; }

    public decimal? RunningBalance { get; init; }

    public string Description { get; init; } = string.Empty;

    public string? Reference { get; init; }

    public string? CounterpartyName { get; init; }

    public string? CounterpartyAccount { get; init; }

    /// <summary>Wise's own fee on a line of its own, as Wise's accounting statements write fees.</summary>
    public bool IsFee { get; init; }

    /// <summary>One half of a currency conversion between two of the business's Wise balances.</summary>
    public bool IsConversion { get; init; }

    public string? SourceCurrency { get; init; }

    public decimal? SourceAmount { get; init; }

    public string? TargetCurrency { get; init; }

    public decimal? TargetAmount { get; init; }
}

/// <summary>The statements read from the picked files, one per currency, and the files that are not Wise statements.</summary>
public sealed class WiseStatementReadResult
{
    public List<WiseStatement> Statements { get; } = [];

    /// <summary>The names of the files, or of the files inside a zip, that are not Wise statements.</summary>
    public List<string> NotWise { get; } = [];
}
