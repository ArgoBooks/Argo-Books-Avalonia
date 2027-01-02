using System.Globalization;
using System.Net;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ArgoBooks.Core.EInvoicing.Incoming;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Routes;
using ArgoBooks.Core.EInvoicing.Settings;

namespace ArgoBooks.Core.EInvoicing.Colombian;

/// <summary>
/// Sends Colombian invoices, notes and documentos soporte to DIAN through the business's own Dataico account, follows each to
/// DIAN's answer, keeps the CUFE, CUDE or CUDS with the XML and PDF, and watches what the customer says about an invoice in RADIAN.
/// </summary>
public sealed partial class DataicoRoute(EInvoiceRouteContext context) : IEInvoiceRoute
{
    public const string XmlReceipt = "XML";
    public const string PdfReceipt = "PDF";

    /// <summary>The follow-up that reads the customer's acceptance or claim in RADIAN after DIAN validates an invoice.</summary>
    public const string RadianFollowUp = "radian";

    // Annex §12: while DIAN is down a document is asked after every two minutes at first, then every half hour.
    private static readonly TimeSpan DianBusyCheck = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan DianOutageCheck = TimeSpan.FromMinutes(30);
    private static readonly TimeSpan DianBusyFor = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan RadianCheck = TimeSpan.FromHours(12);

    // A customer has three business days after receiving the goods to claim, so a week and a day covers any invoice.
    private static readonly TimeSpan RadianWatch = TimeSpan.FromDays(8);

    private string? Token => context.Credentials.DataicoToken?.Trim() is { Length: > 0 } token ? token : null;

    private ColombiaEInvoiceSettings? Colombia => context.Settings as ColombiaEInvoiceSettings;

    private DateTime Now => context.Clock.GetUtcNow().UtcDateTime;

    public async Task<EInvoiceConnectionResult> TestConnectionAsync(CancellationToken cancellationToken)
    {
        if (Token is not { } token)
            return NotConnected(DataicoMessages.NoToken);
        if (string.IsNullOrWhiteSpace(Colombia?.AccountId))
            return NotConnected(DataicoMessages.NoAccount);
        if (!Guid.TryParse(Colombia.AccountId.Trim(), out _))
            return NotConnected(DataicoMessages.AccountWrong);

        var client = new DataicoClient(context.Http, token);
        DataicoAnswer answer;
        try
        {
            answer = await client.GetAsync("/numberings/invoice", cancellationToken);
        }
        catch (DataicoUnreachableException)
        {
            return NotConnected(DataicoMessages.Unavailable);
        }
        if (answer.Passing)
            return NotConnected(DataicoMessages.Unavailable);
        if (!answer.Ok)
            return NotConnected(DataicoMessages.TokenRefused);

        var read = await SyncResolutionsAsync(client, cancellationToken);
        var live = context.Settings.Environment == EInvoiceEnvironment.Production;
        return new EInvoiceConnectionResult
        {
            Ok = true,
            Environment = context.Settings.Environment,
            Summary = read ? DataicoMessages.ConnectedWithRanges : live ? DataicoMessages.ConnectedLive : DataicoMessages.ConnectedTest
        };
    }

    /// <summary>Reads the numbering ranges DIAN authorised for the software, for invoices and for the documento soporte, into the settings.</summary>
    private async Task<bool> SyncResolutionsAsync(DataicoClient client, CancellationToken cancellationToken)
    {
        if (Colombia is not { } colombia)
            return false;
        var read = false;
        foreach (var (module, kind) in new[] { ("invoice", DianResolutionKind.Invoice), ("support-doc", DianResolutionKind.SupportDocument) })
        {
            try
            {
                var answer = await client.PostAsync("/numberings/sync_dian/" + module, null, cancellationToken);
                if (answer.Ok && answer.Json is JsonObject body)
                    read |= MergeResolutions(colombia, kind, body, IssuedNumbers(kind)) > 0;
            }
            catch (DataicoUnreachableException)
            {
                // A range not read keeps what was typed, so a slow answer never costs the business its numbering.
            }
        }
        return read;
    }

    /// <summary>
    /// Puts each DIAN range Dataico read in the settings, by prefix and resolution number so an expired resolution stays beside its successor.
    /// Dataico's answer carries no next number, so a new range takes the one after the highest of <paramref name="issued"/> in it, or none,
    /// and waits for the business to confirm it. Returns how many ranges it read.
    /// </summary>
    public static int MergeResolutions(ColombiaEInvoiceSettings colombia, DianResolutionKind kind, JsonObject body, IEnumerable<string>? issued = null)
    {
        var numbers = (issued ?? []).ToList();
        var count = 0;
        foreach (var numbering in (body["numberings"] as JsonArray ?? []).OfType<JsonObject>())
        {
            var prefix = TextOf(numbering["prefix"]) ?? string.Empty;
            foreach (var found in (numbering["dian_resolutions"] as JsonArray ?? numbering["dian-resolutions"] as JsonArray ?? []).OfType<JsonObject>())
            {
                if (TextOf(found["number"]) is not { } number || Long(found["end"]) is not { } to)
                    continue;
                var existing = colombia.Resolutions.FirstOrDefault(r => r.Document == kind && r.Prefix == prefix && r.Number == number);
                var from = Long(found["start"]) ?? existing?.From ?? 1;
                var validFrom = Day(found["start-date"] ?? found["start_date"]) ?? existing?.ValidFrom;
                var validTo = Day(found["end-date"] ?? found["end_date"]) ?? existing?.ValidTo;
                var highest = numbers.Select(n => ConsecutiveOf(n, prefix)).Where(c => c >= from && c <= to).DefaultIfEmpty().Max();
                long? next = highest > 0 ? highest + 1 : null;
                var confirmed = existing is { Confirmed: true, Next: not null } && validFrom != null && validTo != null;
                colombia.Resolutions.RemoveAll(r => r.Document == kind && r.Prefix == prefix && r.Number == number);
                colombia.Resolutions.Add(new DianResolution
                {
                    Document = kind,
                    Number = number,
                    Date = existing?.Date ?? validFrom ?? default,
                    Prefix = prefix,
                    From = from,
                    To = to,
                    ValidFrom = validFrom ?? default,
                    ValidTo = validTo ?? default,
                    TechnicalKey = TextOf(found["technical-key"] ?? found["technical_key"]) ?? existing?.TechnicalKey,
                    Next = confirmed ? Math.Max(existing!.Next!.Value, next ?? 0) : next,
                    Confirmed = confirmed
                });
                count++;
            }
        }
        return count;
    }

    /// <summary>The numbers this company already gave documents of a kind, which a range read from Dataico takes its next number after.</summary>
    private IEnumerable<string> IssuedNumbers(DianResolutionKind kind) => kind == DianResolutionKind.Invoice
        ? context.Company.Invoices.Select(i => i.InvoiceNumber)
        : context.Company.Expenses.Select(e => e.SelfInvoice).Where(s => s is { DocumentType: ColombiaDocuments.SupportDocumentType }).Select(s => s!.Number);

    private static long ConsecutiveOf(string number, string prefix) =>
        number.StartsWith(prefix, StringComparison.Ordinal)
        && long.TryParse(number[prefix.Length..], NumberStyles.None, CultureInfo.InvariantCulture, out var consecutive) ? consecutive : 0;

    public Task<EInvoiceRouteResult> SendAsync(EInvoiceSubmission submission, CancellationToken cancellationToken) =>
        SendOrFollowAsync(submission, resend: true, cancellationToken);

    public Task<EInvoiceRouteResult> PollAsync(EInvoiceSubmission submission, CancellationToken cancellationToken) =>
        SendOrFollowAsync(submission, resend: false, cancellationToken);

    // Dataico keeps supplier invoices in its own reception inbox, where the business works through them.
    public Task<IReadOnlyList<IncomingEInvoice>> FetchIncomingAsync(DateTime since, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<IncomingEInvoice>>([]);

    /// <summary>Reads the customer's acceptance or claim of a validated invoice in RADIAN, twice a day for the days they have to answer.</summary>
    public async Task<EInvoiceRouteResult> FollowUpAsync(EInvoiceSubmission submission, string followUp, CancellationToken cancellationToken)
    {
        var record = submission.Record;
        var unchanged = new EInvoiceRouteResult { Status = record.Status };
        if (followUp != RadianFollowUp || Token is not { } token || record.Ids.DataicoId is not { Length: > 0 } id)
            return unchanged;
        var later = record.DecidedAt is { } decided && Now - decided < RadianWatch ? RadianCheck : (TimeSpan?)null;
        try
        {
            var answer = await new DataicoClient(context.Http, token).GetAsync(PathOf(ColombiaDocuments.KindOf(context.Company, submission)) + "/" + Uri.EscapeDataString(id), cancellationToken);
            if (!answer.Ok)
                return new EInvoiceRouteResult { Status = record.Status, CheckAgainAfter = later };
            return TextOf(DocumentOf(answer.Json)?["customer_status"]) switch
            {
                "CLIENTE_ACEPTADO" => new EInvoiceRouteResult { Status = record.Status, HistoryText = DataicoMessages.CustomerAccepted },
                "CLIENTE_RECHAZADO" => new EInvoiceRouteResult { Status = EInvoiceStatus.RejectedByCustomer, HistoryText = DataicoMessages.CustomerRejected },
                _ => new EInvoiceRouteResult { Status = record.Status, CheckAgainAfter = later }
            };
        }
        catch (DataicoUnreachableException)
        {
            return new EInvoiceRouteResult { Status = record.Status, CheckAgainAfter = later };
        }
    }

    /// <summary>
    /// Finds the document an earlier try already gave Dataico, so nothing is sent twice, and sends the stored request when there is none.
    /// A send goes again over one DIAN rejected, since the business fixed it; a poll only reads the answer.
    /// </summary>
    private async Task<EInvoiceRouteResult> SendOrFollowAsync(EInvoiceSubmission submission, bool resend, CancellationToken cancellationToken)
    {
        if (TokenProblem() is { } problem)
            return new EInvoiceRouteResult { Status = EInvoiceStatus.Rejected, Problems = [problem] };

        var kind = ColombiaDocuments.KindOf(context.Company, submission);
        var client = new DataicoClient(context.Http, Token!);
        try
        {
            var (earlier, stop) = await EarlierAsync(client, kind, submission, cancellationToken);
            if (stop != null)
                return stop;
            if (earlier != null && (!resend || StatusOf(earlier) != "DIAN_RECHAZADO"))
                return await FromDocumentAsync(client, kind, submission, earlier, cancellationToken);

            // Marked before the request goes, so a try whose answer is lost looks the document up by its number next time.
            submission.Record.SentAt ??= Now;
            var answer = await client.PostRawAsync(PathOf(kind), submission.File.Content, cancellationToken);
            if (answer.Ok && DocumentOf(answer.Json) is { } created)
                return await FromDocumentAsync(client, kind, submission, created, cancellationToken);
            if (answer.Passing)
                return Retry($"Dataico answered {(int)answer.Status}.");
            return Refused(answer);
        }
        catch (DataicoUnreachableException ex)
        {
            return Retry(ex.Message);
        }
    }

    /// <summary>
    /// The document Dataico already holds for this one: by its Dataico id, or by its number once an earlier try may have reached Dataico.
    /// One found by number is taken only when its buyer and total are this document's; another one under the number stops the send.
    /// </summary>
    private async Task<(JsonObject? Document, EInvoiceRouteResult? Stop)> EarlierAsync(DataicoClient client, DianDocumentKind kind,
        EInvoiceSubmission submission, CancellationToken cancellationToken)
    {
        var number = submission.Document.Number;
        var id = submission.Record.Ids.DataicoId is { Length: > 0 } known ? known : null;
        string path;
        if (id != null && kind != DianDocumentKind.SupportDocument)
            path = PathOf(kind) + "/" + Uri.EscapeDataString(id);
        else if (id == null && submission.Record.SentAt == null)
            return (null, null);
        else if (kind == DianDocumentKind.SupportDocument)
        {
            var (prefix, consecutive) = ColombiaDocuments.Split(number);
            path = $"/support_docs?prefix={Uri.EscapeDataString(prefix)}&number={Uri.EscapeDataString(consecutive)}";
        }
        else
            path = PathOf(kind) + "?number=" + Uri.EscapeDataString(number);

        var answer = await client.GetAsync(path, cancellationToken);
        if (answer.Passing)
            return (null, Retry($"Dataico answered {(int)answer.Status}."));
        if (!answer.Ok || DocumentOf(answer.Json) is not { } found || StatusOf(found) == null)
            return (null, null);
        var ours = id != null && (kind != DianDocumentKind.SupportDocument || TextOf(found["uuid"]) == id);
        if (ours || SameDocument(found, submission))
            return (found, null);
        return (null, NumberClash());
    }

    /// <summary>Whether a document Dataico holds under this number has the buyer and the total of the one Argo would send.</summary>
    internal static bool SameDocument(JsonObject found, EInvoiceSubmission submission)
    {
        JsonObject? sent;
        try
        {
            sent = DocumentOf(JsonNode.Parse(submission.File.Content));
        }
        catch (System.Text.Json.JsonException)
        {
            return false;
        }
        return sent != null && BuyerOf(found) is { } buyer && buyer == BuyerOf(sent)
               && TotalOf(found) is { } total && TotalOf(sent) is { } expected && Math.Abs(total - expected) <= 1m;
    }

    private static string? BuyerOf(JsonObject document) =>
        document["customer"] is JsonObject customer && TextOf(customer["party_identification"] ?? customer["party-identification"]) is { } id
            ? DianIds.Digits(id) is { Length: > 0 } digits ? digits : id.Trim().ToUpperInvariant()
            : null;

    /// <summary>A document's total with its taxes, worked out from its lines the same way for what Argo sends and what Dataico holds.</summary>
    internal static decimal? TotalOf(JsonObject document)
    {
        if (document["items"] is not JsonArray { Count: > 0 } items)
            return null;
        var total = 0m;
        foreach (var item in items.OfType<JsonObject>())
        {
            if (Number(item["quantity"]) is not { } quantity || Number(item["price"]) is not { } price)
                return null;
            var discount = Number(item["discount_rate"] ?? item["discount-rate"]) ?? 0m;
            var taxes = (item["taxes"] as JsonArray ?? []).OfType<JsonObject>().Sum(t => Number(t["tax_rate"] ?? t["tax-rate"]) ?? 0m);
            total += quantity * price * (1m - discount / 100m) * (1m + taxes / 100m);
        }
        return Math.Round(total, 2);
    }

    private static EInvoiceRouteResult NumberClash() => new()
    {
        Status = EInvoiceStatus.Rejected,
        Problems = [new EInvoiceProblem
        {
            Source = EInvoiceProblemSource.Check, Code = "ARGO-CO-CLASH", Meaning = DataicoMessages.NumberClash, WhatToDo = [DataicoMessages.NumberClashStep],
            Field = Field(EInvoiceFieldTarget.Settings, "ColombiaResolutions")
        }]
    };

    private async Task<EInvoiceRouteResult> FromDocumentAsync(DataicoClient client, DianDocumentKind kind, EInvoiceSubmission submission,
        JsonObject document, CancellationToken cancellationToken)
    {
        var uuid = TextOf(document["uuid"]);
        // Kept on the record straight away, so a try that fails after this point finds the document instead of sending it again.
        if (uuid != null)
            submission.Record.Ids.DataicoId = uuid;

        switch (StatusOf(document))
        {
            case "DIAN_ACEPTADO":
                return await AcceptAsync(client, kind, submission, document, uuid, cancellationToken);
            case "DIAN_RECHAZADO":
                return Rejected(new DataicoAnswer(HttpStatusCode.OK, document, []));
            default:
                var waited = submission.Record.SentAt is { } sent ? Now - sent : TimeSpan.Zero;
                return new EInvoiceRouteResult
                {
                    Status = EInvoiceStatus.Sending,
                    CheckAgainAfter = waited < DianBusyFor ? DianBusyCheck : DianOutageCheck,
                    HistoryText = waited < DianBusyFor ? null : DataicoMessages.DianNotAnswering,
                    Ids = new EInvoiceIdentifiers { DataicoId = uuid }
                };
        }
    }

    private async Task<EInvoiceRouteResult> AcceptAsync(DataicoClient client, DianDocumentKind kind, EInvoiceSubmission submission, JsonObject document,
        string? uuid, CancellationToken cancellationToken)
    {
        var code = TextOf(document["cufe"]) ?? TextOf(document["cude"]) ?? TextOf(document["cuds"]);
        var ids = new EInvoiceIdentifiers
        {
            DataicoId = uuid,
            Cufe = code,
            DianQrText = TextOf(document["qrcode"]) ?? (code == null ? null : DianHashes.SearchAddress + code)
        };

        var live = submission.Record.Environment == EInvoiceEnvironment.Production;
        var validated = live ? DataicoMessages.Validated : DataicoMessages.ValidatedTest;
        var name = SafeName(submission.Document.Number);
        var receipts = new List<EInvoiceReceipt>();
        var xml = Base64(TextOf(document["xml"])) ?? (TextOf(document["xml_url"]) is { } xmlUrl ? await client.DownloadAsync(xmlUrl, cancellationToken) : null);
        if (xml is { Length: > 0 })
            receipts.Add(new EInvoiceReceipt { At = Now, Kind = XmlReceipt, FileName = name + ".xml", Content = xml, Summary = validated });
        if (TextOf(document["pdf_url"]) is { } pdfUrl && await client.DownloadAsync(pdfUrl, cancellationToken) is { Length: > 0 } pdf)
            receipts.Add(new EInvoiceReceipt { At = Now, Kind = PdfReceipt, FileName = name + ".pdf", Content = pdf, Summary = validated });

        var history = validated;
        if (live && TextOf(document["email_status"]) is { } email)
        {
            if (email is "CORREO_ENVIADO" or "CORREO_RECIBIDO" or "CORREO_ABIERTO")
                history = DataicoMessages.EmailedToCustomer;
            else if (email is "CORREO_FALLO" or "CORREO_REBOTADO")
                history = DataicoMessages.EmailFailed;
            if (history != validated)
                submission.Record.Log(Now, validated);
        }

        return new EInvoiceRouteResult
        {
            Status = EInvoiceStatus.Accepted,
            Ids = ids,
            Receipts = receipts,
            HistoryText = history,
            FollowUps = kind == DianDocumentKind.Invoice && live ? [RadianFollowUp] : []
        };
    }

    /// <summary>Why the stored key can't send this document, or null when it can.</summary>
    private EInvoiceProblem? TokenProblem() => Token == null
        ? new EInvoiceProblem
        {
            Source = EInvoiceProblemSource.Check, Code = "ARGO-CO-TOKEN", Meaning = ColombiaChecks.TokenMissing, WhatToDo = [ColombiaChecks.TokenStep],
            Field = Field(EInvoiceFieldTarget.Settings, "DataicoToken")
        }
        : null;

    private static EInvoiceRouteResult Retry(string error) =>
        new() { Status = EInvoiceStatus.WaitingToSend, TryAgain = true, Error = error, HistoryText = DataicoMessages.Unreachable };

    /// <summary>Dataico's refusal of the request, or DIAN's rejection of the document, as problems with their rule, meaning and field.</summary>
    private static EInvoiceRouteResult Refused(DataicoAnswer answer)
    {
        if (answer.TokenRefused)
            return new EInvoiceRouteResult
            {
                Status = EInvoiceStatus.Rejected,
                Problems = [Problem("dataico-" + ((int)answer.Status).ToString(CultureInfo.InvariantCulture), null, null,
                    DataicoMessages.TokenNotAccepted, DataicoMessages.TokenNotAcceptedStep, $"Dataico answered {(int)answer.Status}.")]
            };
        return Rejected(answer);
    }

    private static EInvoiceRouteResult Rejected(DataicoAnswer answer)
    {
        var problems = answer.Errors.Select(ProblemOf).ToList();
        if (problems.Count == 0)
            problems.Add(Problem("dataico", null, null, DataicoMessages.Refused, DataicoMessages.RefusedStep,
                answer.Ok ? "Documento rechazado por la DIAN" : $"Dataico answered {(int)answer.Status}."));
        return new EInvoiceRouteResult { Status = EInvoiceStatus.Rejected, Problems = problems };
    }

    /// <summary>One error as a problem: the DIAN rule names what it means, and the path names the field to change.</summary>
    internal static EInvoiceProblem ProblemOf(DataicoError error)
    {
        var duplicate = DuplicatePattern().IsMatch(error.Message);
        var (meaning, step) = error.Rule switch
        {
            "FAK55" => (DataicoMessages.EmailMissing, DataicoMessages.EmailMissingStep),
            "FAK24" or "FAK25" => (DataicoMessages.CheckDigitWrong, DataicoMessages.CheckDigitWrongStep),
            "FAJ44b" or "FAJ44" => (DataicoMessages.SellerNameWrong, DataicoMessages.SellerNameWrongStep),
            "FAB08a" or "FAB08" => (DataicoMessages.RangeExpired, DataicoMessages.RangeExpiredStep),
            "FAD05c" or "FAD05" => (DataicoMessages.RangeUsedUp, DataicoMessages.RangeUsedUpStep),
            _ when duplicate => (DataicoMessages.Duplicate, DataicoMessages.DuplicateStep),
            _ => (DataicoMessages.Refused, DataicoMessages.RefusedStep)
        };
        return Problem(error.Rule ?? (duplicate ? "dataico-duplicate" : "dataico"), error.Rule, error.Path, meaning, step, error.Message);
    }

    private static EInvoiceProblem Problem(string code, string? rule, string? path, string meaning, string step, string? systemText) => new()
    {
        Source = EInvoiceProblemSource.TaxSystem,
        Code = code,
        SystemText = systemText,
        Meaning = meaning,
        WhatToDo = [step],
        Field = FieldOf(rule, path)
    };

    /// <summary>The Argo field a DIAN rule or a Dataico path names, such as FAK55 for the customer's email or items.0.price for the first line.</summary>
    internal static EInvoiceFieldRef? FieldOf(string? rule, string? path)
    {
        switch (rule)
        {
            case "FAK55": return Field(EInvoiceFieldTarget.Customer, "Email");
            case "FAK24" or "FAK25": return Field(EInvoiceFieldTarget.Customer, "TaxNumber");
            case "FAJ44b" or "FAJ44": return Field(EInvoiceFieldTarget.Settings, "ColombiaLegalName");
            case "FAB08a" or "FAB08" or "FAD05c" or "FAD05": return Field(EInvoiceFieldTarget.Settings, "ColombiaResolutions");
        }
        if (path == null)
            return null;
        var clean = WrapperPattern().Replace(path, string.Empty);
        var item = ItemPattern().Match(clean);
        if (item.Success)
            return Field(EInvoiceFieldTarget.Line, item.Groups["rest"].Value is "quantity" ? "Quantity" : "Description",
                int.Parse(item.Groups["line"].Value, CultureInfo.InvariantCulture));
        return clean switch
        {
            "customer.email" => Field(EInvoiceFieldTarget.Customer, "Email"),
            "customer.party_identification" or "customer.party_identification_type" => Field(EInvoiceFieldTarget.Customer, "TaxNumber"),
            "customer.city" or "customer.department" => Field(EInvoiceFieldTarget.Customer, "ColombiaMunicipality"),
            "customer.party_type" or "customer.company_name" or "customer.first_name" or "customer.family_name" => Field(EInvoiceFieldTarget.Customer, "Name"),
            "dataico_account_id" => Field(EInvoiceFieldTarget.Settings, "DataicoAccountId"),
            "number" or "numbering" or "numbering.prefix" or "numbering.resolution_number" or "prefix" => Field(EInvoiceFieldTarget.Settings, "ColombiaResolutions"),
            "issue_date" => Field(EInvoiceFieldTarget.Invoice, "IssueDate"),
            "payment_means" or "payment_means_type" => Field(EInvoiceFieldTarget.Invoice, "PaymentMeans"),
            _ => null
        };
    }

    private static EInvoiceFieldRef Field(EInvoiceFieldTarget target, string name, int? line = null) =>
        new() { Target = target, Name = name, LineIndex = line };

    private static string PathOf(DianDocumentKind kind) => kind switch
    {
        DianDocumentKind.CreditNote => "/credit_notes",
        DianDocumentKind.DebitNote => "/debit_notes",
        DianDocumentKind.SupportDocument => "/support_docs",
        _ => "/invoices"
    };

    /// <summary>The document in an answer, whether it comes bare, as a create returns it, or inside its name, as a lookup does.</summary>
    internal static JsonObject? DocumentOf(JsonNode? json) => json is not JsonObject body ? null
        : body["invoice"] as JsonObject ?? body["credit_note"] as JsonObject ?? body["debit_note"] as JsonObject ?? body["support_doc"] as JsonObject ?? body;

    private static string? StatusOf(JsonObject document) => TextOf(document["dian_status"]) ?? TextOf(document["dian-status"]);

    private static EInvoiceConnectionResult NotConnected(string summary) => new() { Ok = false, Summary = summary };

    private static string? TextOf(JsonNode? node) => DataicoAnswer.Text(node) is { Length: > 0 } text ? text : null;

    private static decimal? Number(JsonNode? node) =>
        decimal.TryParse(TextOf(node), NumberStyles.Number, CultureInfo.InvariantCulture, out var value) ? value : null;

    private static long? Long(JsonNode? node) =>
        long.TryParse(TextOf(node), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : null;

    private static DateTime? Day(JsonNode? node) =>
        TextOf(node) is { } text && DateTime.TryParseExact(text[..Math.Min(10, text.Length)], ["yyyy-MM-dd", "dd/MM/yyyy"], CultureInfo.InvariantCulture,
            DateTimeStyles.None, out var day) ? day : null;

    private static byte[]? Base64(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;
        var buffer = new byte[text.Length];
        return Convert.TryFromBase64String(text, buffer, out var written) ? buffer[..written] : null;
    }

    private static string SafeName(string number)
    {
        var safe = new string(number.Select(c => char.IsAsciiLetterOrDigit(c) || c is '-' ? c : '_').ToArray()).Trim('_');
        return safe.Length == 0 ? "documento" : safe;
    }

    [GeneratedRegex(@"duplicad|ya existe|already exists", RegexOptions.IgnoreCase)]
    private static partial Regex DuplicatePattern();

    [GeneratedRegex(@"^(invoice|credit_note|debit_note|support_doc)\.")]
    private static partial Regex WrapperPattern();

    [GeneratedRegex(@"^items\.(?<line>\d+)\.(?<rest>.+)$")]
    private static partial Regex ItemPattern();
}
