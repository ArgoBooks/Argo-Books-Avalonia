using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using ArgoBooks.Core.EInvoicing.Incoming;
using ArgoBooks.Core.EInvoicing.Issuing;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Routes;
using ArgoBooks.Core.EInvoicing.Settings;

namespace ArgoBooks.Core.EInvoicing.Peruvian;

/// <summary>Sends Peruvian comprobantes to the business's own Nubefact account, follows each to SUNAT's answer, boletas through the daily summary, and voids them with a comunicación de baja.</summary>
public sealed class NubefactRoute(EInvoiceRouteContext context) : IEInvoiceRoute
{
    /// <summary>The follow-up that sends a comprobante's baja and waits for SUNAT's answer to it.</summary>
    public const string BajaFollowUp = "peru-baja";

    public const string XmlReceipt = "XML";
    public const string CdrReceipt = "CDR";

    // Nubefact passes a factura to SUNAT within minutes, and a boleta only in the daily summary it sends once a day.
    private static readonly TimeSpan SunatCheck = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan SummaryCheck = TimeSpan.FromHours(3);
    private static readonly TimeSpan BajaCheck = TimeSpan.FromMinutes(20);

    private PeruEInvoiceSettings? Peru => context.Settings as PeruEInvoiceSettings;

    private string? Ruta => Peru?.Ruta?.Trim() is { Length: > 0 } ruta ? ruta : null;

    private string? Token => context.Credentials.NubefactToken?.Trim() is { Length: > 0 } token ? token : null;

    private DateTime Now => context.Clock.GetUtcNow().UtcDateTime;

    public async Task<EInvoiceConnectionResult> TestConnectionAsync(CancellationToken cancellationToken)
    {
        if (Ruta is not { } ruta || Token is not { } token)
            return NotConnected(NubefactMessages.NoAccount);
        if (!NubefactClient.IsRuta(ruta))
            return NotConnected(NubefactMessages.NotARuta);

        // Asking for a number no series reaches shows whether the ruta and token work without touching a real comprobante.
        var serie = Peru?.Series.FirstOrDefault(s => s.Type == PeruDocumentType.Factura && s.Serie.Length == 4)?.Serie ?? "F001";
        NubefactAnswer answer;
        try
        {
            answer = await new NubefactClient(context.Http, ruta, token).PostAsync(Consult(PeruDocumentType.Factura, serie, 99999999), cancellationToken);
        }
        catch (NubefactUnreachableException)
        {
            return NotConnected(NubefactMessages.Unavailable);
        }
        if (answer.Passing)
            return NotConnected(NubefactMessages.Unavailable);
        return answer.ErrorCode switch
        {
            NubefactAnswer.TokenRefused => NotConnected(NubefactMessages.TokenRefused),
            NubefactAnswer.RutaWrong => NotConnected(NubefactMessages.RutaRefused),
            NubefactAnswer.Suspended or NubefactAnswer.SuspendedForPayment => NotConnected(NubefactMessages.Suspended),
            _ when answer.Json == null => NotConnected(NubefactMessages.Unavailable),
            _ => new EInvoiceConnectionResult { Ok = true, Summary = NubefactMessages.Connected }
        };
    }

    /// <summary>Sends the stored comprobante; when Nubefact already has its number from an earlier try, asks for that one instead, so nothing is issued twice.</summary>
    public async Task<EInvoiceRouteResult> SendAsync(EInvoiceSubmission submission, CancellationToken cancellationToken)
    {
        if (AccountProblem() is { } problem)
            return new EInvoiceRouteResult { Status = EInvoiceStatus.Rejected, Problems = [problem] };
        if (submission.Record.Peru is not { } track)
            return new EInvoiceRouteResult { Status = EInvoiceStatus.Rejected, Problems = [NoTrack()] };

        var client = new NubefactClient(context.Http, Ruta!, Token!);
        try
        {
            var answer = await client.PostRawAsync(submission.File.Content, cancellationToken);
            if (answer.ErrorCode == NubefactAnswer.AlreadyExists)
            {
                var taken = answer;
                answer = await client.PostAsync(Consult(track), cancellationToken);
                if (answer.Ok && !(IsThisSale(submission.File.Content, answer.Json!) ?? TriedBefore(submission.Record)))
                    return NumberTaken(track, taken);
            }
            if (answer.Passing)
                return Retry($"Nubefact answered {(int)answer.Status} {answer.ErrorCode}".Trim());
            if (!answer.Ok)
                return Refused(answer);
            return await FromAnswerAsync(client, submission, track, answer.Json!, first: true, cancellationToken);
        }
        catch (NubefactUnreachableException ex)
        {
            return Retry(ex.Message);
        }
    }

    /// <summary>Asks Nubefact for SUNAT's answer to a comprobante it holds, sending it again if Nubefact never received it.</summary>
    public async Task<EInvoiceRouteResult> PollAsync(EInvoiceSubmission submission, CancellationToken cancellationToken)
    {
        if (AccountProblem() is { } problem)
            return new EInvoiceRouteResult { Status = EInvoiceStatus.Rejected, Problems = [problem] };
        if (submission.Record.Peru is not { } track)
            return new EInvoiceRouteResult { Status = EInvoiceStatus.Rejected, Problems = [NoTrack()] };

        var client = new NubefactClient(context.Http, Ruta!, Token!);
        try
        {
            var answer = await client.PostAsync(Consult(track), cancellationToken);
            if (answer.ErrorCode == NubefactAnswer.NotFound)
                return await SendAsync(submission, cancellationToken);
            if (answer.Passing)
                return Retry($"Nubefact answered {(int)answer.Status} {answer.ErrorCode}".Trim());
            if (!answer.Ok)
                return Refused(answer);
            return await FromAnswerAsync(client, submission, track, answer.Json!, first: false, cancellationToken);
        }
        catch (NubefactUnreachableException ex)
        {
            return Retry(ex.Message);
        }
    }

    // Supplier comprobantes come from SUNAT's own portal, which Nubefact doesn't read.
    public Task<IReadOnlyList<IncomingEInvoice>> FetchIncomingAsync(DateTime since, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<IncomingEInvoice>>([]);

    public Task<EInvoiceRouteResult> FollowUpAsync(EInvoiceSubmission submission, string followUp, CancellationToken cancellationToken) =>
        followUp == BajaFollowUp
            ? BajaAsync(submission, cancellationToken)
            : Task.FromResult(new EInvoiceRouteResult { Status = submission.Record.Status });

    /// <summary>Sends the baja the owner asked for, then asks for SUNAT's answer to it until there is one.</summary>
    private async Task<EInvoiceRouteResult> BajaAsync(EInvoiceSubmission submission, CancellationToken cancellationToken)
    {
        var record = submission.Record;
        if (record.Peru is not { Baja: { State: PeruBajaState.Sent } baja } track || AccountProblem() != null)
            return new EInvoiceRouteResult { Status = record.Status };

        var client = new NubefactClient(context.Http, Ruta!, Token!);
        try
        {
            var sending = baja.Ticket == null;
            var answer = await client.PostAsync(sending ? VoidRequest(track, baja) : ConsultVoid(track), cancellationToken);
            if (sending && answer.ErrorCode == NubefactAnswer.AlreadyExists)
            {
                sending = false;
                answer = await client.PostAsync(ConsultVoid(track), cancellationToken);
            }
            if (answer.Passing)
                return Retry($"Nubefact answered {(int)answer.Status} {answer.ErrorCode}".Trim(), record.Status);
            if (!answer.Ok)
            {
                baja.State = PeruBajaState.Rejected;
                baja.AnsweredAt = Now;
                baja.SunatDescription = answer.Error;
                return new EInvoiceRouteResult { Status = record.Status, HistoryText = NubefactMessages.BajaRefused };
            }

            var json = answer.Json!;
            baja.Ticket ??= Text(json["sunat_ticket_numero"]);
            var code = Code(json);
            if (Bool(json["aceptada_por_sunat"]))
            {
                baja.State = PeruBajaState.Accepted;
                baja.AnsweredAt = Now;
                baja.SunatDescription = Text(json["sunat_description"]);
                if (sending)
                    record.Log(Now, NubefactMessages.BajaSent);
                return new EInvoiceRouteResult { Status = record.Status, HistoryText = NubefactMessages.BajaAccepted };
            }
            if (code is >= 100 and < 4000 && !Transient(code.Value))
            {
                baja.State = PeruBajaState.Rejected;
                baja.AnsweredAt = Now;
                baja.SunatDescription = Text(json["sunat_description"]) ?? Text(json["sunat_soap_error"]);
                return new EInvoiceRouteResult { Status = record.Status, HistoryText = NubefactMessages.BajaRejected };
            }
            return new EInvoiceRouteResult
            {
                Status = record.Status, CheckAgainAfter = BajaCheck, HistoryText = sending ? NubefactMessages.BajaSent : null
            };
        }
        catch (NubefactUnreachableException ex)
        {
            return Retry(ex.Message, record.Status);
        }
    }

    /// <summary>What Nubefact's answer says about SUNAT's: accepted, observed, rejected, or still on its way, as a boleta is until the daily summary.</summary>
    private async Task<EInvoiceRouteResult> FromAnswerAsync(NubefactClient client, EInvoiceSubmission submission, PeruTrack track, JsonObject json, bool first,
        CancellationToken cancellationToken)
    {
        var record = submission.Record;
        track.Hash ??= Text(json["codigo_hash"]);
        track.QrText ??= Text(json["cadena_para_codigo_qr"]);
        track.Link ??= Text(json["enlace"]);
        var code = Code(json);
        var accepted = Bool(json["aceptada_por_sunat"]);
        var rejected = !accepted && code is >= 100 and < 4000 && !Transient(code.Value);
        var receipts = await ReceiptsAsync(client, record, track, json, accepted || rejected, cancellationToken);
        if (first)
            record.Log(Now, NubefactMessages.SentToNubefact);

        if (accepted)
        {
            var note = Text(json["sunat_note"]);
            var observed = note != null || code >= 4000;
            track.Answer = observed ? PeruSunatAnswer.AcceptedWithObservations : PeruSunatAnswer.Accepted;
            track.SunatCode = observed ? ObservationCode(note) ?? Pad(code) : Text(json["sunat_responsecode"]) ?? "0";
            track.SunatDescription = Text(json["sunat_description"]);
            track.SunatNote = note;
            return new EInvoiceRouteResult
            {
                Status = EInvoiceStatus.Accepted, Receipts = receipts,
                HistoryText = track.InDailySummary ? NubefactMessages.SummaryAccepted
                    : observed ? NubefactMessages.AcceptedWithObservation : NubefactMessages.Accepted
            };
        }

        if (rejected)
        {
            track.Answer = PeruSunatAnswer.Rejected;
            track.SunatCode = Pad(code);
            track.SunatDescription = Text(json["sunat_description"]) ?? Text(json["sunat_soap_error"]);
            return new EInvoiceRouteResult
            {
                Status = EInvoiceStatus.Rejected, Receipts = receipts, HistoryText = NubefactMessages.Rejected,
                Problems = [SunatProblem(track)]
            };
        }

        return new EInvoiceRouteResult
        {
            Status = EInvoiceStatus.Sending, Receipts = receipts,
            CheckAgainAfter = track.InDailySummary ? SummaryCheck : SunatCheck,
            HistoryText = track.InDailySummary ? NubefactMessages.InDailySummary : NubefactMessages.WaitingForSunat
        };
    }

    /// <summary>The signed XML, and SUNAT's CDR once it has answered, as Nubefact links them; a file that isn't there yet is fetched on a later answer.</summary>
    private async Task<List<EInvoiceReceipt>> ReceiptsAsync(NubefactClient client, EInvoiceRecord record, PeruTrack track, JsonObject json, bool answered,
        CancellationToken cancellationToken)
    {
        var receipts = new List<EInvoiceReceipt>();
        var name = $"{Ruc()}-{PeruDocuments.SunatCode(track.Type)}-{track.Number}".TrimStart('-');
        // A comprobante sent again under a new number still lists the rejected number's files, so only its own count.
        var own = record.Receipts.Where(r => r.At >= (record.IssuedAt ?? DateTime.MinValue)).ToList();
        if (own.All(r => r.Kind != XmlReceipt) && await client.DownloadAsync(Text(json["enlace_del_xml"]), cancellationToken) is { } xml)
            receipts.Add(new EInvoiceReceipt { At = Now, Kind = XmlReceipt, FileName = name + ".xml", Content = xml });
        if (answered && own.All(r => r.Kind != CdrReceipt) && await client.DownloadAsync(Text(json["enlace_del_cdr"]), cancellationToken) is { } cdr)
        {
            var extension = cdr.Length > 1 && cdr[0] == (byte)'P' && cdr[1] == (byte)'K' ? ".zip" : ".xml";
            receipts.Add(new EInvoiceReceipt { At = Now, Kind = CdrReceipt, FileName = "R-" + name + extension, Content = cdr });
        }
        return receipts;
    }

    /// <summary>SUNAT's rejection as a problem: 0154, the missing OSE registration, gets its own steps.</summary>
    private static EInvoiceProblem SunatProblem(PeruTrack track) => track.SunatCode == "0154"
        ? new EInvoiceProblem
        {
            Source = EInvoiceProblemSource.TaxSystem, Code = "0154", SystemText = track.SunatDescription, Meaning = NubefactMessages.OseMissing,
            WhatToDo = [NubefactMessages.OseMissingStep, NubefactMessages.OseTickStep, NubefactMessages.SunatRejectedStep],
            Field = new EInvoiceFieldRef { Target = EInvoiceFieldTarget.Settings, Name = "PeruOseRegistered" }
        }
        : new EInvoiceProblem
        {
            Source = EInvoiceProblemSource.TaxSystem, Code = track.SunatCode ?? "sunat", SystemText = track.SunatDescription,
            Meaning = NubefactMessages.SunatRejected, WhatToDo = [NubefactMessages.SunatRejectedStep]
        };

    /// <summary>Nubefact's refusal, before SUNAT saw the comprobante, so it keeps its number when it is sent again.</summary>
    private static EInvoiceRouteResult Refused(NubefactAnswer answer)
    {
        var (meaning, step, field) = answer.ErrorCode switch
        {
            NubefactAnswer.TokenRefused => (NubefactMessages.TokenNotAccepted, NubefactMessages.TokenStep, "NubefactToken"),
            NubefactAnswer.RutaWrong => (NubefactMessages.RutaNotFound, NubefactMessages.RutaStep, "NubefactRuta"),
            NubefactAnswer.Suspended or NubefactAnswer.SuspendedForPayment => (NubefactMessages.AccountSuspended, NubefactMessages.AccountStep, (string?)null),
            NubefactAnswer.OutOfPeriod => (NubefactMessages.OutOfPeriod, NubefactMessages.OutOfPeriodStep, "IssueDate"),
            _ => (NubefactMessages.Refused, NubefactMessages.RefusedStep, null)
        };
        return new EInvoiceRouteResult
        {
            Status = EInvoiceStatus.Rejected,
            Problems =
            [
                new EInvoiceProblem
                {
                    Source = EInvoiceProblemSource.TaxSystem,
                    Code = "NUBEFACT-" + (answer.ErrorCode?.ToString(CultureInfo.InvariantCulture) ?? ((int)answer.Status).ToString(CultureInfo.InvariantCulture)),
                    SystemText = answer.Error ?? $"Nubefact answered {(int)answer.Status}.",
                    Meaning = meaning, WhatToDo = [step],
                    Field = field == null ? null
                        : new EInvoiceFieldRef { Target = field == "IssueDate" ? EInvoiceFieldTarget.Invoice : EInvoiceFieldTarget.Settings, Name = field }
                }
            ]
        };
    }

    // A number Nubefact holds from outside Argo is used up, so the comprobante goes again under the next one.
    private static EInvoiceRouteResult NumberTaken(PeruTrack track, NubefactAnswer answer)
    {
        track.Answer = PeruSunatAnswer.Rejected;
        return new EInvoiceRouteResult
        {
            Status = EInvoiceStatus.Rejected,
            Problems =
            [
                new EInvoiceProblem
                {
                    Source = EInvoiceProblemSource.TaxSystem, Code = "NUBEFACT-23", SystemText = answer.Error,
                    Meaning = NubefactMessages.NumberTaken, WhatToDo = [NubefactMessages.NumberTakenStep],
                    Field = new EInvoiceFieldRef { Target = EInvoiceFieldTarget.Settings, Name = "Series" }
                }
            ]
        };
    }

    /// <summary>Why the settings can't reach Nubefact, or null when they can.</summary>
    private EInvoiceProblem? AccountProblem() => Ruta == null || Token == null || !NubefactClient.IsRuta(Ruta)
        ? new EInvoiceProblem
        {
            Source = EInvoiceProblemSource.Check, Code = "ARGO-PE-NUBEFACT", Meaning = PeruModule.NubefactText, WhatToDo = [PeruModule.NubefactStep],
            Field = new EInvoiceFieldRef { Target = EInvoiceFieldTarget.Settings, Name = "NubefactToken" }
        }
        : null;

    private static EInvoiceProblem NoTrack() => new()
    {
        Source = EInvoiceProblemSource.Check, Code = "ARGO-PE-NO-SERIES", Meaning = EInvoiceIssuer.NoPeruSeriesMeaning, WhatToDo = [EInvoiceIssuer.NoPeruSeriesStep],
        Field = new EInvoiceFieldRef { Target = EInvoiceFieldTarget.Settings, Name = "Series" }
    };

    /// <summary>Whether the comprobante Nubefact holds under the number has this sale's total, customer document and date; null when the answer names none of them.</summary>
    internal static bool? IsThisSale(byte[] sent, JsonObject held)
    {
        JsonObject? body;
        try
        {
            body = JsonNode.Parse(sent) as JsonObject;
        }
        catch (JsonException)
        {
            return null;
        }
        if (body == null)
            return null;
        // RUC | tipo | serie | número | IGV | total | fecha | tipo de documento | número de documento | hash
        var qr = (Text(held["cadena_para_codigo_qr"]) ?? string.Empty).Split('|').Select(p => p.Trim()).ToArray();
        string? Part(int index) => index < qr.Length && qr[index].Length > 0 ? qr[index] : null;
        var total = Text(held["total"]) ?? Part(5);
        var person = Text(held["cliente_numero_de_documento"]) ?? Part(8);
        var day = Text(held["fecha_de_emision"]) ?? Part(6);
        if (total == null && person == null && day == null)
            return null;
        return (total == null || Amount(total) == Amount(Text(body["total"])))
               && (person == null || Person(person) == Person(Text(body["cliente_numero_de_documento"])))
               && (day == null || Day(day) == Day(Text(body["fecha_de_emision"])));
    }

    private static decimal? Amount(string? text) =>
        decimal.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out var amount) ? Math.Round(amount, 2, MidpointRounding.AwayFromZero) : null;

    // A boleta to nobody in particular carries a placeholder such as 00000000 or a dash, so any of them is the same customer.
    private static string Person(string? text) => text?.Trim() is { Length: > 0 } id && id.Trim('0', '-').Length > 0 ? id : string.Empty;

    private static DateOnly? Day(string? text) =>
        DateOnly.TryParseExact(text, ["dd-MM-yyyy", "dd/MM/yyyy", "yyyy-MM-dd"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) ? day : null;

    // An earlier try of this record that may have reached Nubefact left one of these lines, so Nubefact's number is this comprobante's own.
    private static bool TriedBefore(EInvoiceRecord record) =>
        record.History.Any(h => h.At >= (record.IssuedAt ?? DateTime.MinValue)
                                && h.Text is NubefactMessages.Unreachable or EInvoiceResults.CouldNotReach or EInvoiceResults.IssuedOffline);

    private static EInvoiceRouteResult Retry(string error, EInvoiceStatus status = EInvoiceStatus.WaitingToSend) =>
        new() { Status = status, TryAgain = true, Error = error, HistoryText = NubefactMessages.Unreachable };

    private static JsonObject Consult(PeruTrack track) => Consult(track.Type, track.Serie, track.Numero);

    private static JsonObject Consult(PeruDocumentType type, string serie, int numero) => new()
    {
        ["operacion"] = "consultar_comprobante", ["tipo_de_comprobante"] = (int)type, ["serie"] = serie, ["numero"] = numero
    };

    private static JsonObject VoidRequest(PeruTrack track, PeruBaja baja) => new()
    {
        ["operacion"] = "generar_anulacion", ["tipo_de_comprobante"] = (int)track.Type, ["serie"] = track.Serie, ["numero"] = track.Numero,
        ["motivo"] = baja.Reason.Length > 100 ? baja.Reason[..100] : baja.Reason, ["codigo_unico"] = $"ARGO-BAJA-{PeruDocuments.SunatCode(track.Type)}-{track.Number}"
    };

    private static JsonObject ConsultVoid(PeruTrack track) => new()
    {
        ["operacion"] = "consultar_anulacion", ["tipo_de_comprobante"] = (int)track.Type, ["serie"] = track.Serie, ["numero"] = track.Numero
    };

    private string Ruc() => EInvoiceSettingsDraft.HomeRegistration(context.Company)?.Number?.Trim() ?? string.Empty;

    // SUNAT's "the system can't answer" codes mean it hasn't processed the comprobante, so Nubefact sends it again by itself.
    internal static bool Transient(int code) => code is 100 or 109 or (>= 130 and <= 138) or (>= 200 and <= 204);

    private static int? Code(JsonObject json) =>
        int.TryParse(Text(json["sunat_responsecode"]), NumberStyles.Integer, CultureInfo.InvariantCulture, out var code) && code != 0 ? code : null;

    private static string? Pad(int? code) => code?.ToString("0000", CultureInfo.InvariantCulture);

    /// <summary>The code an observation starts with, such as 4019 in "4019 - El cálculo del IGV es incorrecto".</summary>
    internal static string? ObservationCode(string? note)
    {
        var digits = new string((note ?? string.Empty).TrimStart().TakeWhile(char.IsAsciiDigit).ToArray());
        return digits.Length == 4 ? digits : null;
    }

    private static bool Bool(JsonNode? node) => node is JsonValue value && (value.TryGetValue<bool>(out var flag) ? flag
        : value.TryGetValue<string>(out var text) && text.Trim().Equals("true", StringComparison.OrdinalIgnoreCase));

    private static string? Text(JsonNode? node) => NubefactAnswer.Text(node);

    private static EInvoiceConnectionResult NotConnected(string summary) => new() { Ok = false, Summary = summary };
}
