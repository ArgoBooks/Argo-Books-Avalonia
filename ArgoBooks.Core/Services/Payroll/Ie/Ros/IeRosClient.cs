using System.Globalization;
using System.IO.Compression;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ArgoBooks.Core.Services.Payroll.Ie.Ros;

/// <summary>How the client names itself to Revenue and how long it waits for a submission to be checked.</summary>
/// <param name="SoftwareVersion">The app's version, which every call carries.</param>
public sealed record IeRosClientOptions(string SoftwareVersion)
{
    public string SoftwareUsed { get; init; } = IeFileText.SoftwareUsed;

    /// <summary>The agent's TAIN, which every call needs when an agent's certificate signs.</summary>
    public string? AgentTain { get; init; }

    public TimeSpan PollInterval { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>How many times a check is asked before the submission is left as sent with its answer to fetch later.</summary>
    public int MaxPolls { get; init; } = 60;

    /// <summary>Bodies larger than this many bytes go zipped as Revenue's compression guide describes; null sends every body as it is.</summary>
    public int? CompressRequestsOver { get; init; }

    public TimeProvider Clock { get; init; } = TimeProvider.System;

    internal Func<TimeSpan, CancellationToken, Task> Delay { get; init; } = Task.Delay;
}

/// <summary>ROS's PAYE web services over REST (design 5.4 and 6.6), each call signed with the employer's certificate; made only through <see cref="IeLiveConnection.CreateRosClient"/>.</summary>
public sealed class IeRosClient : IDisposable
{
    public const string LiveBaseUrl = "https://www.ros.ie/paye-employers/v1/rest";

    /// <summary>Revenue's PIT3 test environment, which runs the live version.</summary>
    public const string TestBaseUrl = "https://softwaretest.ros.ie/paye-employers/v1/rest";

    /// <summary>The longest address a Look up RPN GET uses before it switches to a POST with the method override, as the integration guide advises against truncation.</summary>
    public const int MaxUrlLength = 2000;

    internal static readonly JsonSerializerOptions ReadOptions = new() { PropertyNameCaseInsensitive = true };

    private static readonly JsonSerializerOptions BodyOptions = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private readonly HttpClient _http;
    private readonly IeRosCertificate _certificate;
    private readonly IeRosClientOptions _options;
    private readonly string _baseUrl;

    internal IeRosClient(HttpMessageHandler handler, IeRosCertificate certificate, IeRosClientOptions options, string baseUrl = LiveBaseUrl)
    {
        _http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(60) };
        _certificate = certificate;
        _options = options;
        _baseUrl = baseUrl.TrimEnd('/');
    }

    /// <summary>The connectivity handshake: a signed call that proves the certificate works, and with an employer number that it may act for that employer.</summary>
    public Task<IeRosReply<IeHandshakeResponse>> HandshakeAsync(string? employerRegistrationNumber = null, CancellationToken cancellationToken = default)
    {
        var query = new List<KeyValuePair<string, string>>();
        if (!string.IsNullOrEmpty(employerRegistrationNumber))
            query.Add(new("employerRegistrationNumber", employerRegistrationNumber));
        return GetAsync<IeHandshakeResponse>("/handshake", query, cancellationToken);
    }

    /// <summary>Look up RPN for the RPN window's existing employees, the same people its request file lists.</summary>
    /// <exception cref="ArgumentException">Nobody is to be looked up, or a problem from <see cref="IeRpnFiles.Problems"/> stops it.</exception>
    public Task<IeRosReply<IeLookupRpnResponse>> LookUpRpnsAsync(IeRpnRequest request, CancellationToken cancellationToken = default)
    {
        JsonNode envelope = JsonNode.Parse(IeRpnFiles.WriteLookup(request))!;
        List<string> ids = [.. envelope["employeeIDs"]!.AsArray().Select(id => id!.GetValue<string>())];
        return LookUpRpnsAsync(request.EmployerRegistrationNumber, request.TaxYear, ids, null, cancellationToken);
    }

    /// <summary>Look up RPN by employer: every RPN for the year, or the employments named as "PPSN-Employment ID", or those updated since a day.</summary>
    public Task<IeRosReply<IeLookupRpnResponse>> LookUpRpnsAsync(string employerRegistrationNumber, int taxYear, IReadOnlyList<string>? employeeIds = null,
        DateTime? dateLastUpdated = null, CancellationToken cancellationToken = default)
    {
        string path = $"/rpn/{Segment(employerRegistrationNumber)}/{Year(taxYear)}";
        var filters = new List<KeyValuePair<string, string>>();
        if (dateLastUpdated is { } since)
            filters.Add(new("dateLastUpdated", IeFileText.Date(since)));
        List<KeyValuePair<string, string>> named = [.. (employeeIds ?? []).Select(id => new KeyValuePair<string, string>("employeeIDs", id))];

        Uri asGet = Address(path, [.. filters, .. named]);
        if (named.Count == 0 || asGet.AbsoluteUri.Length <= MaxUrlLength)
            return SendAsync<IeLookupRpnResponse>(HttpMethod.Get, asGet, null, cancellationToken);

        byte[] form = Encoding.UTF8.GetBytes(Query(named));
        return SendAsync<IeLookupRpnResponse>(HttpMethod.Post, Address(path, filters), new Payload(form, "application/x-www-form-urlencoded", Override: true), cancellationToken);
    }

    /// <summary>New RPN for one of the RPN window's new-employee files, posting the same request body.</summary>
    /// <exception cref="ArgumentException">There is no such file, or a problem from <see cref="IeRpnFiles.Problems"/> stops it.</exception>
    public Task<IeRosReply<IeNewRpnResponse>> NewRpnAsync(IeRpnRequest request, int file = 1, CancellationToken cancellationToken = default) =>
        NewRpnAsync(request.EmployerRegistrationNumber, request.TaxYear, RequestBody(IeRpnFiles.WriteNew(request, file)), cancellationToken);

    public Task<IeRosReply<IeNewRpnResponse>> NewRpnAsync(string employerRegistrationNumber, int taxYear, JsonNode body, CancellationToken cancellationToken = default) =>
        PostJsonAsync<IeNewRpnResponse>($"/rpn/{Segment(employerRegistrationNumber)}/{Year(taxYear)}", body, cancellationToken);

    /// <summary>Posts a payroll submission's request body to its run reference and submission id.</summary>
    /// <exception cref="ArgumentException">The submission has problems.</exception>
    public Task<IeRosReply<IeRosAcknowledgement>> SubmitPayrollAsync(IePayrollSubmission submission, CancellationToken cancellationToken = default) =>
        PostJsonAsync<IeRosAcknowledgement>(PayrollPath(submission.EmployerRegistrationNumber, submission.TaxYear, submission.PayrollRunReference, submission.SubmissionId),
            RequestBody(IePayrollSubmissionFile.Write(submission)), cancellationToken);

    /// <summary>Check Payroll Submission: pending, or completed with Revenue's totals and any refused payslips.</summary>
    public Task<IeRosReply<IeCheckPayrollSubmissionResponse>> CheckPayrollSubmissionAsync(string employerRegistrationNumber, int taxYear, string payrollRunReference,
        string submissionId, CancellationToken cancellationToken = default) =>
        GetAsync<IeCheckPayrollSubmissionResponse>(PayrollPath(employerRegistrationNumber, taxYear, payrollRunReference, submissionId), [], cancellationToken);

    /// <summary>Checks the submission until Revenue has finished with it or the polls run out, and returns the last answer.</summary>
    public Task<IeRosReply<IeCheckPayrollSubmissionResponse>> WaitForPayrollSubmissionAsync(string employerRegistrationNumber, int taxYear, string payrollRunReference,
        string submissionId, CancellationToken cancellationToken = default) =>
        PollAsync(() => CheckPayrollSubmissionAsync(employerRegistrationNumber, taxYear, payrollRunReference, submissionId, cancellationToken), r => r.IsPending, cancellationToken);

    /// <summary>Posts an Enhanced Reporting file's request body to its run reference and submission id.</summary>
    /// <exception cref="ArgumentException">The file has problems.</exception>
    public Task<IeRosReply<IeRosAcknowledgement>> SubmitEnhancedReportingAsync(IeErrSubmission submission, CancellationToken cancellationToken = default) =>
        PostJsonAsync<IeRosAcknowledgement>(ErrPath(submission.EmployerRegistrationNumber, submission.TaxYear, submission.RunReference, submission.SubmissionId),
            RequestBody(IeEnhancedReportingFile.Write(submission)), cancellationToken);

    public Task<IeRosReply<IeCheckErrSubmissionResponse>> CheckEnhancedReportingSubmissionAsync(string employerRegistrationNumber, int taxYear, string runReference,
        string submissionId, CancellationToken cancellationToken = default) =>
        GetAsync<IeCheckErrSubmissionResponse>(ErrPath(employerRegistrationNumber, taxYear, runReference, submissionId), [], cancellationToken);

    public Task<IeRosReply<IeCheckErrSubmissionResponse>> WaitForEnhancedReportingSubmissionAsync(string employerRegistrationNumber, int taxYear, string runReference,
        string submissionId, CancellationToken cancellationToken = default) =>
        PollAsync(() => CheckEnhancedReportingSubmissionAsync(employerRegistrationNumber, taxYear, runReference, submissionId, cancellationToken), r => r.IsPending, cancellationToken);

    /// <summary>The returns reconciliation: Revenue's return for the period and each payroll run with pay dates in it.</summary>
    public Task<IeRosReply<IeReturnsReconciliationResponse>> ReturnsReconciliationAsync(string employerRegistrationNumber, DateTime periodStart, DateTime periodEnd,
        CancellationToken cancellationToken = default) =>
        GetAsync<IeReturnsReconciliationResponse>($"/returns_reconciliation/{Segment(employerRegistrationNumber)}",
            [new("periodStartDate", IeFileText.Date(periodStart)), new("periodEndDate", IeFileText.Date(periodEnd))], cancellationToken);

    public void Dispose() => _http.Dispose();

    private static string PayrollPath(string ern, int taxYear, string runReference, string submissionId) =>
        $"/payroll/{Segment(ern)}/{Year(taxYear)}/{Segment(runReference)}/{Segment(submissionId)}";

    private static string ErrPath(string ern, int taxYear, string runReference, string submissionId) =>
        $"/enhanced_reporting/{Segment(ern)}/{Year(taxYear)}/{Segment(runReference)}/{Segment(submissionId)}";

    private static string Segment(string value) => Uri.EscapeDataString(value);

    private static string Year(int taxYear) => taxYear.ToString(CultureInfo.InvariantCulture);

    /// <summary>The REST body inside a ROS upload file's envelope, which X1 and X2 write for the upload route.</summary>
    private static JsonNode RequestBody(string envelope) => JsonNode.Parse(envelope)!["requestBody"]!;

    private static string Query(IEnumerable<KeyValuePair<string, string>> pairs) =>
        string.Join('&', pairs.Select(p => Uri.EscapeDataString(p.Key) + "=" + Uri.EscapeDataString(p.Value)));

    /// <summary>The address with the service's own parameters first, then the software's name and version and any agent TAIN, which every call carries.</summary>
    private Uri Address(string path, IEnumerable<KeyValuePair<string, string>> parameters)
    {
        var query = new List<KeyValuePair<string, string>>(parameters)
        {
            new("softwareUsed", _options.SoftwareUsed),
            new("softwareVersion", _options.SoftwareVersion),
        };
        if (!string.IsNullOrEmpty(_options.AgentTain))
            query.Add(new("agentTain", _options.AgentTain));
        return new Uri(_baseUrl + path + "?" + Query(query));
    }

    private Task<IeRosReply<T>> GetAsync<T>(string path, IEnumerable<KeyValuePair<string, string>> parameters, CancellationToken cancellationToken) =>
        SendAsync<T>(HttpMethod.Get, Address(path, parameters), null, cancellationToken);

    private Task<IeRosReply<T>> PostJsonAsync<T>(string path, JsonNode body, CancellationToken cancellationToken)
    {
        byte[] json = Encoding.UTF8.GetBytes(body.ToJsonString(BodyOptions));
        Payload payload = _options.CompressRequestsOver is { } limit && json.Length > limit
            ? new Payload(Zip(json), "application/json", Zipped: true)
            : new Payload(json, "application/json", CharSet: "UTF-8");
        return SendAsync<T>(HttpMethod.Post, Address(path, []), payload, cancellationToken);
    }

    private async Task<IeRosReply<T>> PollAsync<T>(Func<Task<IeRosReply<T>>> check, Func<T, bool> pending, CancellationToken cancellationToken)
    {
        for (int attempt = 1; ; attempt++)
        {
            IeRosReply<T> reply = await check();
            if (!pending(reply.Value) || attempt >= _options.MaxPolls)
                return reply;
            await _options.Delay(_options.PollInterval, cancellationToken);
        }
    }

    private async Task<IeRosReply<T>> SendAsync<T>(HttpMethod method, Uri address, Payload? payload, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(method, address);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        request.Headers.AcceptEncoding.Add(new StringWithQualityHeaderValue("gzip"));
        if (payload != null)
        {
            request.Content = new ByteArrayContent(payload.Bytes);
            request.Content.Headers.ContentType = new MediaTypeHeaderValue(payload.ContentType) { CharSet = payload.CharSet };
            if (payload.Zipped)
                request.Content.Headers.TryAddWithoutValidation("Content-Transfer-Encoding", "base64");
            if (payload.Override)
                request.Headers.TryAddWithoutValidation(IeHttpSignature.OverrideHeader, "GET");
        }
        IeHttpSignature.Sign(request, payload?.Bytes, _certificate, _options.Clock.GetUtcNow());

        HttpResponseMessage response;
        try
        {
            response = await _http.SendAsync(request, cancellationToken);
        }
        catch (HttpRequestException e)
        {
            throw new IeRosException(new IeRosError(IeRosErrorKind.Unreachable, null, [], string.Empty), e);
        }
        catch (TaskCanceledException e) when (!cancellationToken.IsCancellationRequested)
        {
            throw new IeRosException(new IeRosError(IeRosErrorKind.Unreachable, null, [], string.Empty), e);
        }

        using (response)
        {
            string text = await Text(response, cancellationToken);
            if (!response.IsSuccessStatusCode)
                throw new IeRosException(IeRosError.From(response.StatusCode, text));

            try
            {
                T value = JsonSerializer.Deserialize<T>(text, ReadOptions) ?? throw new JsonException("The answer was empty.");
                return new IeRosReply<T>(value, text);
            }
            catch (JsonException e)
            {
                throw new IeRosException(new IeRosError(IeRosErrorKind.Unreadable, (int)response.StatusCode, [], text), e);
            }
        }
    }

    /// <summary>The answer's text, unzipped when Revenue compressed it as asked.</summary>
    private static async Task<string> Text(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        byte[] bytes = await response.Content.ReadAsByteArrayAsync(cancellationToken);
        if (response.Content.Headers.ContentEncoding.Contains("gzip", StringComparer.OrdinalIgnoreCase))
        {
            using var zipped = new MemoryStream(bytes);
            using var gzip = new GZipStream(zipped, CompressionMode.Decompress);
            using var plain = new MemoryStream();
            await gzip.CopyToAsync(plain, cancellationToken);
            bytes = plain.ToArray();
        }
        return new UTF8Encoding(false).GetString(bytes).TrimStart('\uFEFF');
    }

    /// <summary>The body zipped then Base64 encoded, as Revenue's compression guide sends it.</summary>
    private static byte[] Zip(byte[] json)
    {
        using var zipped = new MemoryStream();
        using (var gzip = new GZipStream(zipped, CompressionLevel.Optimal, leaveOpen: true))
            gzip.Write(json);
        return Encoding.ASCII.GetBytes(Convert.ToBase64String(zipped.ToArray()));
    }

    private sealed record Payload(byte[] Bytes, string ContentType, string? CharSet = null, bool Override = false, bool Zipped = false);
}
