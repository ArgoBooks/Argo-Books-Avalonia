namespace ArgoBooks.Core.Services.Payroll.Ie.Naersa;

/// <summary>What went wrong with a call, by the HTTP status NAERSA's error register gives each code.</summary>
public enum IeNaersaErrorKind
{
    /// <summary>No answer: no connection, or the call timed out.</summary>
    Unreachable,

    /// <summary>400 or 422, or an error in a 200 answer: NAERSA refused the request or the file, with its codes.</summary>
    Rejected,

    /// <summary>401: the signature, certificate or date wasn't accepted, such as MFFINTERR0050 when the clock is out by more than 90 minutes.</summary>
    Unauthenticated,

    /// <summary>403: Revenue refused the certificate for NAERSA (MFFINTERR0065).</summary>
    Forbidden,

    /// <summary>404: no such address.</summary>
    NotFound,

    /// <summary>405: the method isn't supported at that address.</summary>
    MethodNotAllowed,

    /// <summary>500 and the other 5xx: a fault at NAERSA, which the spec says can be sent again unchanged.</summary>
    ServerFault,

    /// <summary>502 or 503: Revenue's services, which NAERSA checks the certificate with, are down (MFFINTERR0038, 0039, 0041, 0099).</summary>
    RevenueUnavailable,

    /// <summary>Any other status.</summary>
    Unexpected,

    /// <summary>A success whose body isn't the JSON NAERSA documents.</summary>
    Unreadable,
}

/// <summary>One entry of an answer's errorDetails, with the leading spaces some of NAERSA's samples carry taken off.</summary>
public sealed record IeNaersaMessage(string Code, string Message);

/// <summary>A failed call: NAERSA's codes and messages, the body as it came, and the X-trace-id NAERSA's support asks for.</summary>
public sealed record IeNaersaError(IeNaersaErrorKind Kind, int? StatusCode, IReadOnlyList<IeNaersaMessage> Messages, string Body, string TraceId)
{
    public bool Has(string code) => Messages.Any(m => string.Equals(m.Code, code.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>The call can go again as it was: a 5xx, as NAERSA's spec allows, or no answer at all.</summary>
    public bool CanRetry => Kind is IeNaersaErrorKind.Unreachable or IeNaersaErrorKind.ServerFault or IeNaersaErrorKind.RevenueUnavailable;

    internal static IeNaersaError For(int status, IReadOnlyList<IeNaersaMessage> messages, string body, string traceId) => new(status switch
    {
        >= 200 and < 300 or 400 or 422 => IeNaersaErrorKind.Rejected,
        401 => IeNaersaErrorKind.Unauthenticated,
        403 => IeNaersaErrorKind.Forbidden,
        404 => IeNaersaErrorKind.NotFound,
        405 => IeNaersaErrorKind.MethodNotAllowed,
        502 or 503 => IeNaersaErrorKind.RevenueUnavailable,
        >= 500 => IeNaersaErrorKind.ServerFault,
        _ => IeNaersaErrorKind.Unexpected,
    }, status, messages, body, traceId);
}

public sealed class IeNaersaException(IeNaersaError error, Exception? inner = null)
    : Exception($"NAERSA answered {error.Kind}" + (error.StatusCode is { } status ? $" ({status})." : "."), inner)
{
    public IeNaersaError Error { get; } = error;
}

/// <summary>NAERSA's codes the live route acts on, from its error register.</summary>
public static class IeNaersaCodes
{
    /// <summary>Nothing matches the request, which NAERSA sends for an empty answer rather than a failure.</summary>
    public const string NoDataFound = "MFFERR091";

    /// <summary>A payroll run reference and submissionID NAERSA already holds for the employer and tax year.</summary>
    public const string DuplicateSubmission = "MFFERR020";

    public const string InvalidEmployerReg = "MFFINTERR0004";

    /// <summary>Authentication failed, including a Date more than 90 minutes out.</summary>
    public const string AuthenticationFailed = "MFFINTERR0050";
}
