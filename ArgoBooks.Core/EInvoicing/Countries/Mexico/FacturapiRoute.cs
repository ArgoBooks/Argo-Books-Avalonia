using System.Globalization;
using System.Net;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ArgoBooks.Core.EInvoicing.Incoming;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Routes;
using ArgoBooks.Core.EInvoicing.Settings;

namespace ArgoBooks.Core.EInvoicing.Mexican;

/// <summary>Stamps Mexican CFDIs through the business's own Facturapi organization, follows each to its answer, cancels them with the SAT and stamps payment complements.</summary>
public sealed partial class FacturapiRoute(EInvoiceRouteContext context) : IEInvoiceRoute
{
    /// <summary>The receipt kind the stamped CFDI XML is kept under.</summary>
    public const string CfdiReceipt = "CFDI";

    // Facturapi asks the SAT again every 10 minutes while a stamp it couldn't finish is pending.
    private static readonly TimeSpan StampPendingCheck = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan StampBusyCheck = TimeSpan.FromMinutes(1);

    private string? Key => context.Credentials.FacturapiKey?.Trim() is { Length: > 0 } key ? key : null;

    private MexicoEInvoiceSettings? Mexico => context.Settings as MexicoEInvoiceSettings;

    private DateTime Now => context.Clock.GetUtcNow().UtcDateTime;

    public async Task<EInvoiceConnectionResult> TestConnectionAsync(CancellationToken cancellationToken)
    {
        if (Key is not { } key)
            return NotConnected(FacturapiMessages.NoKey);
        if (FacturapiClient.IsUserKey(key))
            return NotConnected(FacturapiMessages.UserKey);
        if (!FacturapiClient.IsTestKey(key) && !FacturapiClient.IsLiveKey(key))
            return NotConnected(FacturapiMessages.KeyRefused);

        var answer = await new FacturapiClient(context.Http, key).GetAsync("/organizations/me", cancellationToken);
        if (answer.Passing)
            return NotConnected(FacturapiMessages.Unavailable);
        if (!answer.Ok || answer.Json is not JsonObject organization)
            return NotConnected(FacturapiMessages.KeyRefused);

        var legal = organization["legal"] as JsonObject;
        var theirs = CfdiPayload.Rfc(TextOf(legal?["tax_id"]));
        var ours = CfdiPayload.Rfc(EInvoiceSettingsDraft.HomeRegistration(context.Company)?.Number);
        if (theirs != null && ours != null && theirs != ours)
            return NotConnected(FacturapiMessages.OtherRfc);

        if (Mexico is { } mexico)
        {
            mexico.OrganizationName = TextOf(legal?["name"]) ?? TextOf(legal?["legal_name"]) ?? mexico.OrganizationName;
            mexico.PendingSteps = PendingStepsOf(organization);
            if (string.IsNullOrWhiteSpace(mexico.LegalName) && TextOf(legal?["legal_name"]) is { } legalName)
                mexico.LegalName = legalName;
            if (string.IsNullOrWhiteSpace(mexico.PostalCode) && TextOf(legal?["address"]?["zip"]) is { } zip)
                mexico.PostalCode = zip;
        }

        var live = FacturapiClient.IsLiveKey(key);
        if (live && organization["is_production_ready"] is JsonValue ready && ready.TryGetValue<bool>(out var isReady) && !isReady)
            return NotConnected(FacturapiMessages.LiveNotReady);
        return new EInvoiceConnectionResult
        {
            Ok = true,
            Environment = live ? EInvoiceEnvironment.Production : EInvoiceEnvironment.Test,
            Summary = live ? FacturapiMessages.ConnectedLive : FacturapiMessages.ConnectedTest
        };
    }

    public Task<EInvoiceRouteResult> SendAsync(EInvoiceSubmission submission, CancellationToken cancellationToken) =>
        MexicoDocuments.KindOf(context.Company, submission) switch
        {
            CfdiKind.PaymentComplement => SendComplementAsync(submission, cancellationToken),
            CfdiKind.Cancellation => SendCancellationAsync(submission, cancellationToken),
            _ => StampAsync(submission, cancellationToken)
        };

    public Task<EInvoiceRouteResult> PollAsync(EInvoiceSubmission submission, CancellationToken cancellationToken) =>
        MexicoDocuments.KindOf(context.Company, submission) switch
        {
            CfdiKind.PaymentComplement => PollComplementAsync(submission, cancellationToken),
            CfdiKind.Cancellation => PollCancellationAsync(submission, cancellationToken),
            _ => PollStampAsync(submission, cancellationToken)
        };

    // Facturapi doesn't collect supplier CFDIs, so they come in as files the business adds.
    public Task<IReadOnlyList<IncomingEInvoice>> FetchIncomingAsync(DateTime since, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<IncomingEInvoice>>([]);

    /// <summary>Stamps the stored request, first looking for the CFDI an earlier try already made, so a document is never stamped twice.</summary>
    private async Task<EInvoiceRouteResult> StampAsync(EInvoiceSubmission submission, CancellationToken cancellationToken)
    {
        if (StampKeyProblem(submission.Record) is { } problem)
            return new EInvoiceRouteResult { Status = EInvoiceStatus.Rejected, Problems = [problem] };

        var client = new FacturapiClient(context.Http, Key!);
        try
        {
            var (earlier, busy) = await EarlierStampAsync(client, submission, cancellationToken);
            if (busy != null)
                return busy;
            if (earlier != null)
                return await FromStampAsync(client, submission, earlier, cancellationToken);

            var answer = await client.PostRawAsync("/invoices", submission.File.Content, cancellationToken);
            if (answer.Ok && answer.Json is JsonObject created)
                return await FromStampAsync(client, submission, created, cancellationToken);
            if (answer.Code == "idempotency_key_in_use")
                return new EInvoiceRouteResult { Status = EInvoiceStatus.Sending, CheckAgainAfter = StampBusyCheck };
            if (answer.Passing || answer.Code is "invoice_stamping_service_unavailable" or "stamping_in_progress" or "rate_limit_exceeded")
                return StampBusy(answer);
            return StampRefused(answer);
        }
        catch (FacturapiUnreachableException ex)
        {
            return StampRetry(ex.Message, FacturapiMessages.Unreachable);
        }
    }

    // A pending stamp is followed by asking for the same CFDI again, which also finishes one whose XML didn't download.
    private Task<EInvoiceRouteResult> PollStampAsync(EInvoiceSubmission submission, CancellationToken cancellationToken) =>
        StampAsync(submission, cancellationToken);

    /// <summary>The CFDI an earlier try made for this document, found by its Facturapi ID or by Argo's ID with the same series and folio.</summary>
    private async Task<(JsonObject? Invoice, EInvoiceRouteResult? Busy)> EarlierStampAsync(FacturapiClient client, EInvoiceSubmission submission,
        CancellationToken cancellationToken)
    {
        var record = submission.Record;
        if (record.Ids.FacturapiId is { Length: > 0 } id)
        {
            var known = await client.GetAsync("/invoices/" + Uri.EscapeDataString(id), cancellationToken);
            if (known.Passing)
                return (null, StampBusy(known));
            if (known.Ok && known.Json is JsonObject found && StatusOf(found) is "valid" or "pending")
                return (found, null);
        }

        var sent = JsonNode.Parse(submission.File.Content) as JsonObject;
        if (TextOf(sent?["external_id"]) is not { } externalId)
            return (null, null);
        var listed = await client.GetAsync("/invoices?external_id=" + Uri.EscapeDataString(externalId), cancellationToken);
        if (listed.Passing)
            return (null, StampBusy(listed));
        if (!listed.Ok || listed.Json?["data"] is not JsonArray data)
            return (null, null);

        var same = data.OfType<JsonObject>()
            .Where(i => TextOf(i["series"]) == TextOf(sent?["series"]) && TextOf(i["folio_number"]) == TextOf(sent?["folio_number"]))
            .ToList();
        // A failed CFDI only counts when this file made it, so a document refused earlier and fixed since can be stamped again.
        return (same.FirstOrDefault(i => StatusOf(i) == "valid")
                ?? same.FirstOrDefault(i => StatusOf(i) == "pending")
                ?? same.FirstOrDefault(i => StatusOf(i) == "failed" && (record.IssuedAt is not { } issued || CreatedAt(i) >= issued.AddMinutes(-1))), null);
    }

    private async Task<EInvoiceRouteResult> FromStampAsync(FacturapiClient client, EInvoiceSubmission submission, JsonObject invoice,
        CancellationToken cancellationToken)
    {
        var id = TextOf(invoice["id"]);
        // Kept on the record straight away, so a try that fails after this point finds the CFDI instead of stamping again.
        if (id != null)
            submission.Record.Ids.FacturapiId = id;

        return StatusOf(invoice) switch
        {
            "valid" when id != null => await AcceptStampAsync(client, submission, invoice, id, cancellationToken),
            "pending" => new EInvoiceRouteResult
            {
                Status = EInvoiceStatus.Sending, CheckAgainAfter = StampPendingCheck, HistoryText = FacturapiMessages.StampPending,
                Ids = new EInvoiceIdentifiers { FacturapiId = id }
            },
            _ => new EInvoiceRouteResult
            {
                Status = EInvoiceStatus.Rejected,
                Problems = [StampProblem("invoice_stamping_failed", null, FacturapiMessages.StampFailed, FacturapiMessages.StampFailedStep, null)]
            }
        };
    }

    private async Task<EInvoiceRouteResult> AcceptStampAsync(FacturapiClient client, EInvoiceSubmission submission, JsonObject invoice, string id,
        CancellationToken cancellationToken)
    {
        var uuid = TextOf(invoice["uuid"]);
        var ids = new EInvoiceIdentifiers
        {
            FacturapiId = id,
            Uuid = uuid,
            SatCertificateNumber = TextOf(invoice["stamp"]?["sat_cert_number"]),
            QrUrl = TextOf(invoice["verification_url"])
        };

        var live = FacturapiClient.IsLiveKey(Key!);
        var stamped = live ? FacturapiMessages.Stamped : FacturapiMessages.StampedTest;
        var xml = await client.GetAsync($"/invoices/{Uri.EscapeDataString(id)}/xml", cancellationToken);
        if (xml.Passing)
            return StampRetry($"Facturapi answered {(int)xml.Status} to the XML download.", FacturapiMessages.FetchingXml);
        List<EInvoiceReceipt> receipts = xml.Ok && xml.Body.Length > 0
            ? [new EInvoiceReceipt { At = Now, Kind = CfdiReceipt, FileName = XmlFileName(submission, uuid ?? id), Content = xml.Body, Summary = stamped }]
            : [];
        if (receipts.Count > 0 && CfdiStamp.Read(xml.Body) is { } stamp)
        {
            ids.Uuid = string.IsNullOrEmpty(ids.Uuid) ? stamp.Uuid : ids.Uuid;
            ids.SatCertificateNumber = string.IsNullOrEmpty(ids.SatCertificateNumber) ? stamp.SatCertificateNumber : ids.SatCertificateNumber;
        }

        var history = stamped;
        // A test CFDI never reaches the SAT, so it isn't emailed to a real customer either.
        if (live && HasEmail(submission))
        {
            submission.Record.Log(Now, stamped);
            history = await EmailStampAsync(client, id, cancellationToken) ? FacturapiMessages.EmailedToCustomer : FacturapiMessages.EmailFailed;
        }

        return new EInvoiceRouteResult { Status = EInvoiceStatus.Accepted, Ids = ids, Receipts = receipts, HistoryText = history };
    }

    private static async Task<bool> EmailStampAsync(FacturapiClient client, string id, CancellationToken cancellationToken)
    {
        try
        {
            return (await client.PostAsync($"/invoices/{Uri.EscapeDataString(id)}/email", null, cancellationToken)).Ok;
        }
        catch (FacturapiUnreachableException)
        {
            return false;
        }
    }

    private static bool HasEmail(EInvoiceSubmission submission) =>
        TextOf((JsonNode.Parse(submission.File.Content) as JsonObject)?["customer"]?["email"]) != null;

    private string XmlFileName(EInvoiceSubmission submission, string uuid)
    {
        var number = string.Concat(submission.Document.Number.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '-' : c));
        return CfdiPayload.Rfc(EInvoiceSettingsDraft.HomeRegistration(context.Company)?.Number) is { } rfc
            ? $"{rfc}_{number}_{uuid}.xml"
            : $"{number}_{uuid}.xml";
    }

    /// <summary>Why the stored key can't stamp this document, or null when it can.</summary>
    private EInvoiceProblem? StampKeyProblem(EInvoiceRecord record)
    {
        (string Meaning, string Step)? found = Key switch
        {
            null => (MexicoChecks.KeyMissing, MexicoChecks.KeyStep),
            { } key when FacturapiClient.IsUserKey(key) => (MexicoChecks.UserKey, MexicoChecks.UserKeyStep),
            { } key when !FacturapiClient.IsTestKey(key) && !FacturapiClient.IsLiveKey(key) => (MexicoChecks.KeyMissing, MexicoChecks.KeyStep),
            { } key when FacturapiClient.IsLiveKey(key) != (record.Environment == EInvoiceEnvironment.Production) =>
                (MexicoChecks.KeyModeWrong, MexicoChecks.KeyModeStep),
            _ => null
        };
        return found is not { } problem ? null : new EInvoiceProblem
        {
            Source = EInvoiceProblemSource.Check, Code = "ARGO-MX-KEY", Meaning = problem.Meaning, WhatToDo = [problem.Step],
            Field = new EInvoiceFieldRef { Target = EInvoiceFieldTarget.Settings, Name = "FacturapiKey" }
        };
    }

    private static EInvoiceRouteResult StampRetry(string error, string history) =>
        new() { Status = EInvoiceStatus.WaitingToSend, TryAgain = true, Error = error, HistoryText = history };

    private static EInvoiceRouteResult StampBusy(FacturapiAnswer answer) =>
        StampRetry($"Facturapi answered {(int)answer.Status} {answer.Code}".Trim(), FacturapiMessages.Unreachable);

    /// <summary>Facturapi's refusal as problems, each with Facturapi's own words, what it means and the field that fixes it.</summary>
    private static EInvoiceRouteResult StampRefused(FacturapiAnswer answer)
    {
        var (meaning, step) = RefusalOf(answer);
        var problems = answer.Errors
            .Select(e => StampProblem(e.Code ?? answer.Code, e.Path, SpecificMeaning(e.Code) ?? meaning, SpecificStep(e.Code) ?? step, e.Message))
            .ToList();
        if (problems.Count == 0)
            problems.Add(StampProblem(answer.Code ?? ((int)answer.Status).ToString(CultureInfo.InvariantCulture), null, meaning, step,
                $"Facturapi answered {(int)answer.Status}."));
        return new EInvoiceRouteResult { Status = EInvoiceStatus.Rejected, Problems = problems };
    }

    private static (string Meaning, string Step) RefusalOf(FacturapiAnswer answer) => answer.Code switch
    {
        _ when answer.Status == HttpStatusCode.Unauthorized => (FacturapiMessages.KeyNotAccepted, FacturapiMessages.KeyNotAcceptedStep),
        "api_key_invalid" or "unauthorized" or "missing_credentials" => (FacturapiMessages.KeyNotAccepted, FacturapiMessages.KeyNotAcceptedStep),
        "organization_incomplete" => (FacturapiMessages.NotReady, FacturapiMessages.NotReadyStep),
        "subscription_required" or "subscription_live_access_required" or "user_suspended_payment" or "live_api_key_required" =>
            (FacturapiMessages.NoPlan, FacturapiMessages.NoPlanStep),
        "invoice_stamping_failed" => (FacturapiMessages.StampFailed, FacturapiMessages.StampFailedStep),
        { } code when SpecificMeaning(code) is { } specific => (specific, SpecificStep(code)!),
        _ => (FacturapiMessages.Refused, FacturapiMessages.RefusedStep)
    };

    private static string? SpecificMeaning(string? code) => code switch
    {
        "legal_name_mismatch" => FacturapiMessages.NameMismatch,
        "tax_address_zip_mismatch" => FacturapiMessages.PostalCodeMismatch,
        "tax_id_not_found" => FacturapiMessages.RfcNotFound,
        "tax_system_not_allowed_for_tax_id" => FacturapiMessages.RegimenMismatch,
        _ => null
    };

    private static string? SpecificStep(string? code) => code switch
    {
        "legal_name_mismatch" => FacturapiMessages.NameMismatchStep,
        "tax_address_zip_mismatch" => FacturapiMessages.PostalCodeMismatchStep,
        "tax_id_not_found" => FacturapiMessages.RfcNotFoundStep,
        "tax_system_not_allowed_for_tax_id" => FacturapiMessages.RegimenMismatchStep,
        _ => null
    };

    private static EInvoiceProblem StampProblem(string? code, string? path, string meaning, string step, string? systemText) => new()
    {
        Source = EInvoiceProblemSource.TaxSystem,
        Code = code ?? "facturapi",
        SystemText = systemText,
        Meaning = meaning,
        WhatToDo = [step],
        Field = FieldOf(code, path)
    };

    /// <summary>The Argo field a Facturapi error names, such as customer.tax_id for the customer's RFC or items.0.product.product_key for the first line's product.</summary>
    internal static EInvoiceFieldRef? FieldOf(string? code, string? path)
    {
        var field = code switch
        {
            "legal_name_mismatch" => "customer.legal_name",
            "tax_address_zip_mismatch" => "customer.address.zip",
            "tax_id_not_found" => "customer.tax_id",
            "tax_system_not_allowed_for_tax_id" => "customer.tax_system",
            "organization_incomplete" or "api_key_invalid" or "unauthorized" or "missing_credentials" => "key",
            _ => path
        };
        if (field == null)
            return null;

        var item = ItemPath().Match(field);
        int? line = item.Success ? int.Parse(item.Groups["line"].Value, CultureInfo.InvariantCulture) : null;
        var rest = item.Success ? item.Groups["rest"].Value : field;
        return (line, rest) switch
        {
            (null, "customer.legal_name") => Field(EInvoiceFieldTarget.Customer, "Name"),
            (null, "customer.tax_id") => Field(EInvoiceFieldTarget.Customer, "TaxNumber"),
            (null, "customer.tax_system") => Field(EInvoiceFieldTarget.Customer, "MexicoRegimenFiscal"),
            (null, "customer.address.zip") => Field(EInvoiceFieldTarget.Customer, "MexicoPostalCode"),
            (null, "customer.email") => Field(EInvoiceFieldTarget.Customer, "Email"),
            (null, "use") => Field(EInvoiceFieldTarget.Invoice, "MexicoUsoCfdi"),
            (null, "payment_form") => Field(EInvoiceFieldTarget.Invoice, "MexicoFormaPago"),
            (null, "payment_method") => Field(EInvoiceFieldTarget.Invoice, "MexicoMetodoPago"),
            (null, "date") => Field(EInvoiceFieldTarget.Invoice, "IssueDate"),
            (null, "currency" or "exchange") => Field(EInvoiceFieldTarget.Invoice, "ExchangeRate"),
            (null, "series" or "folio_number") => Field(EInvoiceFieldTarget.Settings, "Numbering"),
            (null, "address.zip") => Field(EInvoiceFieldTarget.Settings, "MexicoPostalCode"),
            (null, "key") => Field(EInvoiceFieldTarget.Settings, "FacturapiKey"),
            ({ } index, "product.product_key") => Field(EInvoiceFieldTarget.Product, "SatProductKey", index),
            ({ } index, "product.unit_key") => Field(EInvoiceFieldTarget.Line, "UnitCode", index),
            ({ } index, "quantity") => Field(EInvoiceFieldTarget.Line, "Quantity", index),
            ({ } index, _) => Field(EInvoiceFieldTarget.Line, "Description", index),
            _ => null
        };
    }

    private static EInvoiceFieldRef Field(EInvoiceFieldTarget target, string name, int? line = null) =>
        new() { Target = target, Name = name, LineIndex = line };

    /// <summary>The steps Facturapi lists before the organization can stamp live, by their type, or in Facturapi's words for a type Argo doesn't know.</summary>
    private static List<string> PendingStepsOf(JsonObject organization) =>
        organization["pending_steps"] is JsonArray steps
            ? [.. steps.OfType<JsonObject>()
                .Select(s => TextOf(s["type"]) is "legal" or "logo" or "certificate" or "manifiesto" ? TextOf(s["type"]) : TextOf(s["description"]))
                .OfType<string>()
                .Distinct()]
            : [];

    private static EInvoiceConnectionResult NotConnected(string summary) => new() { Ok = false, Summary = summary };

    private static string? StatusOf(JsonObject invoice) => TextOf(invoice["status"]);

    private static DateTime CreatedAt(JsonObject invoice) =>
        DateTimeOffset.TryParse(TextOf(invoice["created_at"]), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var at)
            ? at.UtcDateTime
            : DateTime.MinValue;

    private static string? TextOf(JsonNode? node) => FacturapiAnswer.Text(node) is { Length: > 0 } text ? text : null;

    [GeneratedRegex(@"^items\.(?<line>\d+)\.(?<rest>.+)$")]
    private static partial Regex ItemPath();
}
