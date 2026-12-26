namespace ArgoBooks.Core.Services.Payroll.Us.Engine;

/// <summary>A pay line needs a state or local tax that the edition lacks or the app cannot work out yet.</summary>
public class UsPayrollNotSupportedException(string message) : Exception(message);
