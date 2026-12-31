using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Xml.Linq;
using ArgoBooks.Core.EInvoicing.Records;

namespace ArgoBooks.Core.EInvoicing.Greek;

/// <summary>A call that didn't get an answer to read, such as a timeout, a rate limit or a server error, which is tried again later.</summary>
public sealed class GreekTransportException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>Invopop's answer: the HTTP status and the JSON body, when there is one.</summary>
public sealed record InvopopAnswer(HttpStatusCode Status, JsonNode? Body)
{
    public bool Ok => (int)Status is >= 200 and < 300;

    /// <summary>Invopop's error key and message, such as validation and "invoice: (series: cannot be blank.)."</summary>
    public (string Key, string Message) Error => (GreekMessages.Text(Body?["key"]) ?? GreekMessages.Text(Body?["code"]) ?? ((int)Status).ToString(System.Globalization.CultureInfo.InvariantCulture),
        GreekMessages.Text(Body?["message"]) ?? string.Empty);
}

/// <summary>Calls Invopop's API with the business's own key: the silo for GOBL documents, transform for jobs and workflows, access for the workspace.</summary>
public sealed class InvopopClient(HttpClient http, string apiKey)
{
    public const string BaseAddress = "https://api.invopop.com";

    public Task<InvopopAnswer> GetAsync(string path, CancellationToken cancellationToken) => SendAsync(HttpMethod.Get, path, null, cancellationToken);

    public Task<InvopopAnswer> PutAsync(string path, JsonNode body, CancellationToken cancellationToken) => SendAsync(HttpMethod.Put, path, body, cancellationToken);

    private async Task<InvopopAnswer> SendAsync(HttpMethod method, string path, JsonNode? body, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(method, BaseAddress + path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        request.Headers.UserAgent.Add(new ProductInfoHeaderValue("ArgoBooks", "1.0"));
        if (body != null)
            request.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");

        var (status, text) = await GreekHttp.SendAsync(http, request, cancellationToken);
        if (status == HttpStatusCode.TooManyRequests || (int)status >= 500)
            throw new GreekTransportException($"Invopop HTTP {(int)status}");
        JsonNode? json = null;
        if (!string.IsNullOrWhiteSpace(text))
        {
            try
            {
                json = JsonNode.Parse(text);
            }
            catch (JsonException ex)
            {
                throw new GreekTransportException($"Invopop HTTP {(int)status}: the answer isn't JSON", ex);
            }
        }
        return new InvopopAnswer(status, json);
    }
}

/// <summary>myDATA refused the user id or subscription key.</summary>
public sealed class MyDataAccessException(string message) : Exception(message);

/// <summary>Calls AADE's myDATA REST API on the ERP channel with the business's own user id and subscription key.</summary>
public sealed class MyDataClient(HttpClient http, string userId, string subscriptionKey, EInvoiceEnvironment environment)
{
    /// <summary>AADE's ERP channel: mydatapi for production, mydataapidev for the test environment.</summary>
    public static string BaseAddress(EInvoiceEnvironment environment) =>
        environment == EInvoiceEnvironment.Production ? "https://mydatapi.aade.gr/myDATA/" : "https://mydataapidev.aade.gr/";

    public Task<byte[]> PostAsync(string action, XDocument body, string? query, CancellationToken cancellationToken)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, BaseAddress(environment) + action + (query == null ? string.Empty : "?" + query))
        {
            Content = new ByteArrayContent(MyDataWriter.Bytes(body))
        };
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/xml") { CharSet = "utf-8" };
        return SendAsync(request, cancellationToken);
    }

    public Task<byte[]> GetAsync(string action, IEnumerable<(string Name, string Value)> query, CancellationToken cancellationToken)
    {
        var text = string.Join('&', query.Select(q => q.Name + "=" + Uri.EscapeDataString(q.Value)));
        return SendAsync(new HttpRequestMessage(HttpMethod.Get, BaseAddress(environment) + action + "?" + text), cancellationToken);
    }

    private async Task<byte[]> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        using (request)
        {
            request.Headers.TryAddWithoutValidation("aade-user-id", userId);
            request.Headers.TryAddWithoutValidation("ocp-apim-subscription-key", subscriptionKey);
            var (status, text) = await GreekHttp.SendAsync(http, request, cancellationToken);
            if (status is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
                throw new MyDataAccessException($"myDATA HTTP {(int)status}");
            if (status == HttpStatusCode.TooManyRequests || (int)status >= 500)
                throw new GreekTransportException($"myDATA HTTP {(int)status}");
            if (!text.TrimStart().StartsWith('<'))
                throw new GreekTransportException($"myDATA HTTP {(int)status}: the answer isn't XML");
            return Encoding.UTF8.GetBytes(text);
        }
    }
}

internal static class GreekHttp
{
    public static async Task<(HttpStatusCode Status, string Text)> SendAsync(HttpClient http, HttpRequestMessage request, CancellationToken cancellationToken)
    {
        try
        {
            using var response = await http.SendAsync(request, cancellationToken);
            return (response.StatusCode, await response.Content.ReadAsStringAsync(cancellationToken));
        }
        catch (HttpRequestException ex)
        {
            throw new GreekTransportException(ex.Message, ex);
        }
        catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw new GreekTransportException("The call timed out.", ex);
        }
    }
}
