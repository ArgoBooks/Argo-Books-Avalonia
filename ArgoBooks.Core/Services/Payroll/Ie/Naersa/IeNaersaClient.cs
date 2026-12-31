using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using ArgoBooks.Core.Services.Payroll.Ie.Ros;

namespace ArgoBooks.Core.Services.Payroll.Ie.Naersa;

/// <summary>NAERSA's MyFutureFund payroll API v1 over REST (design 7.5), signed with the same ROS certificate as Revenue's calls; made only through <see cref="Create"/>.</summary>
public sealed class IeNaersaClient : IDisposable
{
    /// <summary>The production address in NAERSA's Payroll API Production URLs document.</summary>
    public const string LiveBaseUrl = "https://b2b.myfuturefund.ie/payrollapi/v1";

    /// <summary>NAERSA's EXT test environment, which only NAERSA's test access opens.</summary>
    public const string TestBaseUrl = "https://b2b.myfuturefund-nonprod.ie/payrollapi/v1";

    /// <summary>The longest period one reconciliation summary covers (MFFERR108).</summary>
    public const int MaxReconMonths = 3;

    /// <summary>The highest batch number NAERSA's schemas allow, which stops a runaway loop.</summary>
    public const int MaxBatches = 999;

    private const string ContentType = "application/json; charset=UTF-8";

    internal static readonly JsonSerializerOptions ReadOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        NumberHandling = JsonNumberHandling.AllowReadingFromString,
    };

    private readonly HttpClient _http;
    private readonly IeRosCertificate _certificate;
    private readonly IeRosClientOptions _options;
    private readonly string _baseUrl;
    private readonly Func<Guid> _traceIds;

    internal IeNaersaClient(HttpMessageHandler handler, IeRosCertificate certificate, IeRosClientOptions options, string baseUrl = LiveBaseUrl, Func<Guid>? traceIds = null)
    {
        _http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(60) };
        _certificate = certificate;
        _options = options;
        _baseUrl = baseUrl.TrimEnd('/');
        _traceIds = traceIds ?? Guid.NewGuid;
    }

    /// <summary>The client for NAERSA's live services, signing every call with the employer's or agent's ROS certificate.</summary>
    /// <exception cref="IePayrollNotSupportedException">The switch is off.</exception>
    public static IeNaersaClient Create(IeRosCertificate certificate, IeRosClientOptions options)
    {
        IeLiveConnection.EnsureEnabled();
        return new IeNaersaClient(new HttpClientHandler(), certificate, options);
    }

    /// <summary>The connectivity guide's unsigned check that NAERSA can be reached, which answers "Connected successfully to NAERSA, Thanks.".</summary>
    /// <exception cref="IeNaersaException">NAERSA couldn't be reached or refused the call.</exception>
    public async Task<string> TestConnectionAsync(CancellationToken cancellationToken = default)
    {
        var address = new Uri(_baseUrl + "/testconnection/" + Segment(_options.SoftwareUsed));
        (int status, string text, string traceId) = await ExchangeAsync(HttpMethod.Get, address, null, false, cancellationToken);
        if (!IsSuccess(status))
            throw new IeNaersaException(IeNaersaError.For(status, PlainMessages(text), text, traceId));
        return Plain(text);
    }

    /// <summary>The connectivity guide's signed handshake: the employer's certificate names the employer, an agent's names only the agent's TAIN.</summary>
    /// <exception cref="ArgumentException">There is neither an employer number nor an agent TAIN.</exception>
    /// <exception cref="IeNaersaException">NAERSA couldn't be reached or refused the certificate.</exception>
    public async Task<IeNaersaReply<IeNaersaHandshake>> HandshakeAsync(string? employerRegistrationNumber, CancellationToken cancellationToken = default)
    {
        bool agent = !string.IsNullOrEmpty(_options.AgentTain);
        if (!agent && string.IsNullOrWhiteSpace(employerRegistrationNumber))
            throw new ArgumentException("NAERSA's handshake needs the employer registration number, or an agent TAIN.", nameof(employerRegistrationNumber));

        Uri address = Address("/handshake", agent ? [] : [new("employerReg", employerRegistrationNumber!)]);
        (int status, string text, string traceId) = await ExchangeAsync(HttpMethod.Get, address, null, true, cancellationToken);
        if (!IsSuccess(status))
            throw new IeNaersaException(IeNaersaError.For(status, PlainMessages(text), text, traceId));
        return new IeNaersaReply<IeNaersaHandshake>(new IeNaersaHandshake { Message = Plain(text) }, text, traceId) { StatusCode = status };
    }

    /// <summary>One batch of the employer's AEPN; the first is asked for without a batch number, as the spec's first call is.</summary>
    /// <exception cref="IeNaersaException">NAERSA couldn't be reached or refused the call.</exception>
    public Task<IeNaersaReply<IeNaersaAepnBatch>> DownloadAepnBatchAsync(string employerRegistrationNumber, int batchNumber = 1, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(batchNumber, 1);
        return GetAsync<IeNaersaAepnBatch>($"/aepn/downloadpayrollaepn/{Segment(employerRegistrationNumber)}", Batch(batchNumber), cancellationToken);
    }

    /// <summary>The whole AEPN: the first batch, then every other batch it counts, stopping at one NAERSA has no data for.</summary>
    /// <exception cref="IeNaersaException">NAERSA couldn't be reached or refused a call.</exception>
    public Task<IReadOnlyList<IeNaersaReply<IeNaersaAepnBatch>>> DownloadAepnAsync(string employerRegistrationNumber, CancellationToken cancellationToken = default) =>
        AllBatchesAsync(batch => DownloadAepnBatchAsync(employerRegistrationNumber, batch, cancellationToken), r => r.MaxBatchNumber);

    /// <summary>Posts X1's contribution file, the same JSON the portal takes, to its tax year, employer, pay run and submission.</summary>
    /// <exception cref="ArgumentException">The file has problems, so nothing is sent.</exception>
    /// <exception cref="IeNaersaException">NAERSA couldn't be reached, or refused or didn't acknowledge the file; MFFERR020 means it already has this submission.</exception>
    public async Task<IeNaersaReply<IeNaersaAcknowledgement>> SubmitContributionsAsync(IeMffSubmission submission, CancellationToken cancellationToken = default)
    {
        byte[] body = IeFileText.Bytes(IeMyFutureFundFile.Write(submission));
        string path = "/contributions/updatecontributions/" + SubmissionPath(submission.TaxYear, submission.EmployerRegistrationNumber, submission.PayrollRunReference, submission.SubmissionId);
        Uri address = Address(path, [new("fileDate", IeFileText.Date(submission.MadeAt))]);

        IeNaersaReply<IeNaersaAcknowledgement> reply = await SendAsync<IeNaersaAcknowledgement>(HttpMethod.Post, address, body, cancellationToken);
        if (!reply.Value.FileAcknowledged)
            throw new IeNaersaException(new IeNaersaError(IeNaersaErrorKind.Rejected, reply.StatusCode, reply.Messages, reply.Body, reply.TraceId));
        return reply;
    }

    /// <summary>checkstatus: whether NAERSA has finished with a submission and how it went.</summary>
    /// <exception cref="IeNaersaException">NAERSA couldn't be reached or refused the call.</exception>
    public async Task<IeNaersaReply<IeNaersaStatus>> CheckStatusAsync(int taxYear, string employerRegistrationNumber, string payrollRunReference, string submissionId,
        CancellationToken cancellationToken = default)
    {
        IeNaersaReply<IeNaersaStatus> reply = await GetAsync<IeNaersaStatus>(
            "/contributions/checkstatus/" + SubmissionPath(taxYear, employerRegistrationNumber, payrollRunReference, submissionId), [], cancellationToken);
        return reply.NoData && reply.Value.Status != IeNaersaUploadStatus.NoDataFound
            ? reply with { Value = new IeNaersaStatus { ContributionUploadStatus = IeNaersaStatus.NoDataFoundText } }
            : reply;
    }

    /// <summary>Asks checkstatus until NAERSA has the submission and has finished validating it, or until the last poll.</summary>
    /// <exception cref="IeNaersaException">NAERSA couldn't be reached or refused the call.</exception>
    public async Task<IeNaersaReply<IeNaersaStatus>> WaitForStatusAsync(int taxYear, string employerRegistrationNumber, string payrollRunReference, string submissionId,
        CancellationToken cancellationToken = default)
    {
        for (int attempt = 1; ; attempt++)
        {
            IeNaersaReply<IeNaersaStatus> reply = await CheckStatusAsync(taxYear, employerRegistrationNumber, payrollRunReference, submissionId, cancellationToken);
            if (!(reply.NoData || reply.Value.IsPending) || attempt >= _options.MaxPolls)
                return reply;
            await _options.Delay(_options.PollInterval, cancellationToken);
        }
    }

    /// <summary>errordetails: the file's and each line's errors and warnings, after checkstatus reports some.</summary>
    /// <exception cref="IeNaersaException">NAERSA couldn't be reached or refused the call.</exception>
    public Task<IeNaersaReply<IeNaersaErrorDetails>> ErrorDetailsAsync(int taxYear, string employerRegistrationNumber, string payrollRunReference, string submissionId,
        CancellationToken cancellationToken = default) =>
        GetAsync<IeNaersaErrorDetails>("/contributions/errordetails/" + SubmissionPath(taxYear, employerRegistrationNumber, payrollRunReference, submissionId), [], cancellationToken);

    /// <summary>reconsummary: the pay runs and contribution totals NAERSA holds for up to three months.</summary>
    /// <exception cref="ArgumentException">The period ends before it starts or runs past three months, so nothing is sent.</exception>
    /// <exception cref="IeNaersaException">NAERSA couldn't be reached or refused the call.</exception>
    public async Task<IeNaersaReply<IeNaersaReconSummary>> ReconSummaryAsync(string employerRegistrationNumber, DateTime periodStart, DateTime periodEnd,
        CancellationToken cancellationToken = default)
    {
        if (periodEnd.Date < periodStart.Date || periodEnd.Date > periodStart.Date.AddMonths(MaxReconMonths))
            throw new ArgumentException("NAERSA's reconciliation summary covers up to three months, ending on or after the day it starts.", nameof(periodEnd));
        string path = $"/contributions/reconsummary/{Segment(employerRegistrationNumber)}/{IeFileText.Date(periodStart)}/{IeFileText.Date(periodEnd)}";
        return await GetAsync<IeNaersaReconSummary>(path, [], cancellationToken);
    }

    /// <summary>One batch of recondetails: each line NAERSA holds for a pay run.</summary>
    /// <exception cref="IeNaersaException">NAERSA couldn't be reached or refused the call.</exception>
    public Task<IeNaersaReply<IeNaersaReconDetails>> ReconDetailsBatchAsync(int taxYear, string employerRegistrationNumber, string payrollRunReference, int batchNumber = 1,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(batchNumber, 1);
        string path = $"/contributions/recondetails/{Year(taxYear)}/{Segment(employerRegistrationNumber)}/{Segment(payrollRunReference)}";
        return GetAsync<IeNaersaReconDetails>(path, Batch(batchNumber), cancellationToken);
    }

    /// <summary>Every batch of recondetails for a pay run.</summary>
    /// <exception cref="IeNaersaException">NAERSA couldn't be reached or refused a call.</exception>
    public Task<IReadOnlyList<IeNaersaReply<IeNaersaReconDetails>>> ReconDetailsAsync(int taxYear, string employerRegistrationNumber, string payrollRunReference,
        CancellationToken cancellationToken = default) =>
        AllBatchesAsync(batch => ReconDetailsBatchAsync(taxYear, employerRegistrationNumber, payrollRunReference, batch, cancellationToken), r => r.MaxBatchNumber);

    public void Dispose() => _http.Dispose();

    private static string SubmissionPath(int taxYear, string employerRegistrationNumber, string payrollRunReference, string submissionId) =>
        $"{Year(taxYear)}/{Segment(employerRegistrationNumber)}/{Segment(payrollRunReference)}/{Segment(submissionId)}";

    private static string Segment(string value) => Uri.EscapeDataString(value);

    private static string Year(int taxYear) => taxYear.ToString(CultureInfo.InvariantCulture);

    private static KeyValuePair<string, string>[] Batch(int batchNumber) =>
        batchNumber > 1 ? [new("batchNumber", batchNumber.ToString(CultureInfo.InvariantCulture))] : [];

    private static bool IsSuccess(int status) => status is >= 200 and < 300;

    /// <summary>The address with the software's name and version first, then any agent TAIN, then the service's own parameters, as each sample signs them.</summary>
    private Uri Address(string path, IEnumerable<KeyValuePair<string, string>> parameters)
    {
        var query = new List<KeyValuePair<string, string>>
        {
            new("softwareUsed", _options.SoftwareUsed),
            new("softwareVersion", _options.SoftwareVersion),
        };
        if (!string.IsNullOrEmpty(_options.AgentTain))
            query.Add(new("agentTAIN", _options.AgentTain));
        query.AddRange(parameters);
        return new Uri(_baseUrl + path + "?" + string.Join('&', query.Select(p => Uri.EscapeDataString(p.Key) + "=" + Uri.EscapeDataString(p.Value))));
    }

    private static async Task<IReadOnlyList<IeNaersaReply<T>>> AllBatchesAsync<T>(Func<int, Task<IeNaersaReply<T>>> fetch, Func<T, int> maxBatch)
    {
        var replies = new List<IeNaersaReply<T>> { await fetch(1) };
        int last = Math.Min(maxBatch(replies[0].Value), MaxBatches);
        for (int batch = 2; batch <= last && !replies[^1].NoData; batch++)
            replies.Add(await fetch(batch));
        return replies;
    }

    private Task<IeNaersaReply<T>> GetAsync<T>(string path, IEnumerable<KeyValuePair<string, string>> parameters, CancellationToken cancellationToken) where T : new() =>
        SendAsync<T>(HttpMethod.Get, Address(path, parameters), null, cancellationToken);

    /// <summary>Sends a signed call and reads NAERSA's envelope: an error in it fails the call whatever the status, except MFFERR091, which is an empty answer.</summary>
    private async Task<IeNaersaReply<T>> SendAsync<T>(HttpMethod method, Uri address, byte[]? body, CancellationToken cancellationToken) where T : new()
    {
        (int status, string text, string traceId) = await ExchangeAsync(method, address, body, true, cancellationToken);
        JsonObject? envelope = Envelope(text);
        IReadOnlyList<IeNaersaMessage> messages = MessagesIn(envelope);
        bool noData = messages.Count > 0 && messages.All(m => m.Code == IeNaersaCodes.NoDataFound) && (IsSuccess(status) || status == 422);

        if (!noData && !IsSuccess(status))
            throw new IeNaersaException(IeNaersaError.For(status, messages, text, traceId));
        if (envelope == null)
            throw new IeNaersaException(new IeNaersaError(IeNaersaErrorKind.Unreadable, status, [], text, traceId));
        if (!noData && (messages.Count > 0 || envelope["errors"] is JsonObject { } errors && errors["empty"] is JsonValue flag && flag.TryGetValue(out bool empty) && !empty))
            throw new IeNaersaException(IeNaersaError.For(status, messages, text, traceId));

        try
        {
            T value = envelope["data"] is JsonObject data ? data.Deserialize<T>(ReadOptions) ?? new T() : new T();
            return new IeNaersaReply<T>(value, text, traceId) { StatusCode = status, NoData = noData, Messages = messages };
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException)
        {
            throw new IeNaersaException(new IeNaersaError(IeNaersaErrorKind.Unreadable, status, messages, text, traceId), e);
        }
    }

    /// <summary>Sends a call with every header the spec marks mandatory, the Content-Type included on a GET, and returns the status, text and trace id.</summary>
    private async Task<(int Status, string Text, string TraceId)> ExchangeAsync(HttpMethod method, Uri address, byte[]? body, bool signed, CancellationToken cancellationToken)
    {
        string traceId = _traceIds().ToString("D");
        using var request = new HttpRequestMessage(method, address);
        request.Headers.TryAddWithoutValidation("Accept", "application/json");
        request.Headers.TryAddWithoutValidation("Cache-Control", "no-cache");
        request.Headers.TryAddWithoutValidation("X-trace-id", traceId);
        request.Content = new ByteArrayContent(body ?? []);
        request.Content.Headers.TryAddWithoutValidation("Content-Type", ContentType);
        if (signed)
            IeNaersaSignature.Sign(request, body, _certificate, _options.Clock.GetUtcNow());

        HttpResponseMessage response;
        try
        {
            response = await _http.SendAsync(request, cancellationToken);
        }
        catch (HttpRequestException e)
        {
            throw new IeNaersaException(new IeNaersaError(IeNaersaErrorKind.Unreachable, null, [], string.Empty, traceId), e);
        }
        catch (TaskCanceledException e) when (!cancellationToken.IsCancellationRequested)
        {
            throw new IeNaersaException(new IeNaersaError(IeNaersaErrorKind.Unreachable, null, [], string.Empty, traceId), e);
        }

        using (response)
        {
            byte[] bytes = await response.Content.ReadAsByteArrayAsync(cancellationToken);
            string text = new UTF8Encoding(false).GetString(bytes).TrimStart('\uFEFF');
            string echoed = response.Headers.TryGetValues("X-trace-id", out IEnumerable<string>? values) ? values.FirstOrDefault() ?? traceId : traceId;
            return ((int)response.StatusCode, text, echoed);
        }
    }

    /// <summary>The answer as a JSON object with the spaces some of NAERSA's sample names end in taken off; null when it isn't one.</summary>
    private static JsonObject? Envelope(string text)
    {
        if (!IeFileText.LooksLikeJson(text))
            return null;
        try
        {
            return JsonNode.Parse(text, documentOptions: new JsonDocumentOptions { AllowTrailingCommas = true }) is JsonObject root ? (JsonObject)Trimmed(root)! : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static JsonNode? Trimmed(JsonNode? node)
    {
        switch (node)
        {
            case JsonObject obj:
                var copy = new JsonObject();
                foreach ((string name, JsonNode? value) in obj)
                    copy[name.Trim()] = Trimmed(value);
                return copy;
            case JsonArray array:
                return new JsonArray([.. array.Select(Trimmed)]);
            default:
                return node?.DeepClone();
        }
    }

    private static IReadOnlyList<IeNaersaMessage> MessagesIn(JsonObject? envelope)
    {
        if (envelope?["errors"] is not JsonObject errors || errors["errorDetails"] is not JsonArray details)
            return [];
        return [.. details.OfType<JsonObject>()
            .Select(d => new IeNaersaMessage(TextOf(d["errorCode"]), TextOf(d["message"])))
            .Where(m => m.Code.Length > 0 || m.Message.Length > 0)];
    }

    private static string TextOf(JsonNode? node) => node switch
    {
        JsonValue value when value.TryGetValue(out string? text) => text.Trim(),
        null => string.Empty,
        _ => node.ToJsonString().Trim(),
    };

    /// <summary>The messages of a JSON error answer, or else the sentence of one like the handshake's {"Invalid Signature"}.</summary>
    private static IReadOnlyList<IeNaersaMessage> PlainMessages(string text)
    {
        if (Envelope(text) is { } envelope)
            return MessagesIn(envelope);
        string sentence = Plain(text);
        return sentence.Length > 0 ? [new IeNaersaMessage(string.Empty, sentence)] : [];
    }

    /// <summary>A sentence NAERSA sends quoted in braces, such as {"Handshake successful."}, without them.</summary>
    private static string Plain(string text) => text.Trim().TrimStart('{').TrimEnd('}').Trim().Trim('"').Trim();
}
