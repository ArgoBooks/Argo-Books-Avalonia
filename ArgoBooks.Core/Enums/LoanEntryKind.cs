namespace ArgoBooks.Core.Enums;

/// <summary>What a loan entry records: the balance owed when the books began, more money borrowed, or a payment.</summary>
public enum LoanEntryKind
{
    Opening,
    Borrowed,
    Payment
}
