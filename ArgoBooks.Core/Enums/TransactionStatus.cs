namespace ArgoBooks.Core.Enums;

/// <summary>
/// Status of a transaction (expense or revenue).
/// </summary>
public enum TransactionStatus
{
    Completed,
    Pending,
    PartialReturn,
    Returned,
    Cancelled
}

/// <summary>
/// Extension methods for TransactionStatus.
/// </summary>
public static class TransactionStatusExtensions
{
    public static string GetDisplayName(this TransactionStatus status)
    {
        return status switch
        {
            TransactionStatus.PartialReturn => "Partial Return",
            _ => status.ToString()
        };
    }
}
