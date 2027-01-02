namespace ArgoBooks.Core.Services.Payroll.Sg;

/// <summary>Thrown when Singapore pay can't be worked out, such as for a wage month no edition covers; the message is worded to show to the user.</summary>
public sealed class SgPayrollNotSupportedException(string message) : Exception(message);
