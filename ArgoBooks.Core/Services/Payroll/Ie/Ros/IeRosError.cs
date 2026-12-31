using System.Net;
using System.Text.Json;

namespace ArgoBooks.Core.Services.Payroll.Ie.Ros;

/// <summary>What went wrong with a call, by the HTTP status Revenue's guides give each failure.</summary>
public enum IeRosErrorKind
{
    /// <summary>No answer: no connection, or the call timed out.</summary>
    Unreachable,

    /// <summary>400 with code "N/A": the request didn't match Revenue's schema.</summary>
    SchemaError,

    /// <summary>400 with Revenue's validation codes: the request fits the schema but breaks a rule.</summary>
    BadRequest,

    /// <summary>401: the signature or certificate wasn't accepted.</summary>
    Unauthenticated,

    /// <summary>403: the certificate may not act for this employer, or lacks the permission.</summary>
    Forbidden,

    /// <summary>404: Revenue has no such resource, such as a submission it never received.</summary>
    NotFound,

    /// <summary>405: the method isn't supported at that address.</summary>
    MethodNotAllowed,

    /// <summary>500 and up: a fault at Revenue.</summary>
    ServerFault,

    /// <summary>Any other status.</summary>
    Unexpected,

    /// <summary>A success whose body isn't the JSON Revenue documents.</summary>
    Unreadable,
}

/// <summary>A failed call, with Revenue's error objects (description, code and path) as its error structure guide gives them.</summary>
public sealed record IeRosError(IeRosErrorKind Kind, int? StatusCode, IReadOnlyList<IeRosMessage> Messages, string Body)
{
    public bool Has(string code) => Messages.Any(m => m.Code == code);

    /// <summary>The error for an HTTP status and the body Revenue sent with it.</summary>
    public static IeRosError From(HttpStatusCode status, string body)
    {
        IReadOnlyList<IeRosMessage> messages = MessagesIn(body);
        int code = (int)status;
        IeRosErrorKind kind = code switch
        {
            400 when messages.Count > 0 && messages.All(m => m.Code == IeRosCodes.NotApplicable) => IeRosErrorKind.SchemaError,
            400 => IeRosErrorKind.BadRequest,
            401 => IeRosErrorKind.Unauthenticated,
            403 => IeRosErrorKind.Forbidden,
            404 => IeRosErrorKind.NotFound,
            405 => IeRosErrorKind.MethodNotAllowed,
            >= 500 => IeRosErrorKind.ServerFault,
            _ => IeRosErrorKind.Unexpected,
        };
        return new IeRosError(kind, code, messages, body);
    }

    private static IReadOnlyList<IeRosMessage> MessagesIn(string body)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(body);
            if (document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty("validationErrors", out JsonElement errors)
                && errors.ValueKind == JsonValueKind.Array)
                return errors.Deserialize<List<IeRosMessage>>(IeRosClient.ReadOptions) ?? [];
        }
        catch (JsonException)
        {
        }
        return [];
    }
}

public sealed class IeRosException(IeRosError error, Exception? inner = null)
    : Exception($"ROS answered {error.Kind}" + (error.StatusCode is { } status ? $" ({status})." : "."), inner)
{
    public IeRosError Error { get; } = error;
}

/// <summary>Revenue's codes the live route acts on, from its sample messages and PIT scenarios.</summary>
public static class IeRosCodes
{
    /// <summary>A schema error, which has no validation code.</summary>
    public const string NotApplicable = "N/A";

    /// <summary>The employer registration number is wrongly formatted (PIT connectivity scenario 4.4).</summary>
    public const string EmployerNumberFormat = "1004";

    /// <summary>The request couldn't be authenticated.</summary>
    public const string Unauthenticated = "1012";

    /// <summary>The certificate hasn't the privileges for the resource.</summary>
    public const string InsufficientPrivileges = "1016";

    public const string NotFound = "1017";

    /// <summary>A payroll submission id Revenue already holds for the employer.</summary>
    public const string DuplicateSubmission = "2001";

    /// <summary>A New RPN request id Revenue already holds for the employer.</summary>
    public const string DuplicateRequest = "4001";
}
