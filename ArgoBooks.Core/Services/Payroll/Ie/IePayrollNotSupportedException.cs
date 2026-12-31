namespace ArgoBooks.Core.Services.Payroll.Ie;

/// <summary>Thrown when Irish pay can't be worked out, such as for a pay date no edition covers; the message is worded to show to the user.</summary>
public sealed class IePayrollNotSupportedException(string message) : Exception(message);
