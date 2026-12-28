namespace ArgoBooks.Core.Services.Payroll.India;

/// <summary>Thrown when Indian pay can't be worked out, such as for a pay date no edition covers; the message is worded to show to the user.</summary>
public class IndiaPayrollNotSupportedException(string message) : Exception(message);
