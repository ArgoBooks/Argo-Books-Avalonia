namespace ArgoBooks.Core.Services.Payroll.Za;

/// <summary>Thrown when South African pay can't be worked out, such as for a pay date no edition covers or a pay frequency SARS has no tables for; the message is worded to show to the user.</summary>
public class ZaPayrollNotSupportedException(string message) : Exception(message);
