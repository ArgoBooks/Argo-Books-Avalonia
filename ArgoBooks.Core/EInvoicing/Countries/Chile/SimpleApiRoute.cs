using System.Globalization;
using System.Text.Json.Nodes;
using ArgoBooks.Core.EInvoicing.Incoming;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Routes;
using ArgoBooks.Core.EInvoicing.Settings;

namespace ArgoBooks.Core.EInvoicing.Chilean;

/// <summary>
/// Signs each DTE with the business's certificado digital and its CAF through its own SimpleAPI account, sends it to the SII in an envío,
/// follows the envío to the SII's answer, and then follows a factura through the buyer's eight days in the SII's registry.
/// </summary>
public sealed class SimpleApiRoute(EInvoiceRouteContext context) : IEInvoiceRoute
{
    /// <summary>The follow-up that reads the buyer's events on a factura until it is accepted, claimed or past its eight days.</summary>
    public const string BuyerFollowUp = "chile-buyer";

    public const string DteReceipt = "XML";

    /// <summary>The SII's RUT, which every envío names as its receiver.</summary>
    public const string SiiRut = "60803000-K";

    // The SII processes an envío within minutes; the buyer has days, so the registry is read a few times a day.
    private static readonly TimeSpan SiiCheck = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan BuyerCheck = TimeSpan.FromHours(6);

    private ChileEInvoiceSettings? Chile => context.Settings as ChileEInvoiceSettings;

    private string? Key => context.Credentials.SimpleApiKey?.Trim() is { Length: > 0 } key ? key : null;

    private DateTime Now => context.Clock.GetUtcNow().UtcDateTime;

    public async Task<EInvoiceConnectionResult> TestConnectionAsync(CancellationToken cancellationToken)
    {
        if (Key is not { } key)
            return NotConnected(SimpleApiMessages.NoKey);
        SimpleApiAnswer answer;
        try
        {
            answer = await new SimpleApiClient(context.Http, key).GetAsync("/api/v1/Suscripcion/status", cancellationToken);
        }
        catch (SimpleApiUnreachableException)
        {
            return NotConnected(SimpleApiMessages.Unavailable);
        }
        if (answer.KeyRefused)
            return NotConnected(SimpleApiMessages.KeyRefused);
        if (!answer.Ok)
            return NotConnected(SimpleApiMessages.Unavailable);

        // The subscription lists each service with what it allows a month, such as 500 DTE requests on the free key.
        var plan = answer.Json is JsonArray services
            ? string.Join(", ", services.OfType<JsonObject>()
                .Select(s => (Name: SimpleApiJson.Text(SimpleApiJson.Field(s, "servicio")), Max: SimpleApiJson.Number(SimpleApiJson.Field(s, "maximo"))))
                .Where(s => s.Name != null)
                .Select(s => s.Max is { } max ? $"{s.Name} {max.ToString(CultureInfo.InvariantCulture)}" : s.Name))
            : null;
        if (Chile is { } chile && !string.IsNullOrEmpty(plan))
            chile.PlanName = plan;
        return new EInvoiceConnectionResult
        {
            Ok = true,
            PlanName = string.IsNullOrEmpty(plan) ? null : plan,
            Summary = context.Credentials.ChileCertificate is { Length: > 0 } ? SimpleApiMessages.Connected : SimpleApiMessages.ConnectedNoCertificate
        };
    }

    /// <summary>Signs the DTE, draws its timbre, puts it in an envío and sends that to the SII; a DTE already sent is only asked about.</summary>
    public async Task<EInvoiceRouteResult> SendAsync(EInvoiceSubmission submission, CancellationToken cancellationToken)
    {
        var record = submission.Record;
        if (AccountProblem() is { } problem)
            return Rejected(problem);
        if (record.Chile is not { } track)
            return Rejected(Check("ARGO-CL-CAF", ChileModule.NoFoliosText, ChileModule.NoFoliosStep, "Cafs"));
        if (track.TrackId != null)
            return await PollAsync(submission, cancellationToken);

        var client = new SimpleApiClient(context.Http, Key!);
        try
        {
            var dte = record.Receipts.LastOrDefault(r => r.Kind == DteReceipt && r.At >= (record.IssuedAt ?? DateTime.MinValue))?.Content;
            if (dte == null)
            {
                if (CafFor(track) is not { Length: > 0 } caf)
                    return Rejected(Check("ARGO-CL-CAF-FILE", SimpleApiMessages.CafMissing, SimpleApiMessages.CafStep, "Cafs"));
                if (JsonNode.Parse(submission.File.Content) is not JsonObject input)
                    return Rejected(Check("ARGO-CL-FILE", SimpleApiMessages.Refused, SimpleApiMessages.RefusedStep, "Cafs"));
                input["Certificado"] = Certificate();
                var signed = await client.PostAsync("/api/v1/dte/generar", input,
                    [CertificateFile(), new SimpleApiFile($"CAF_{track.DteType}_{track.Folio}.xml", caf, "application/xml")], cancellationToken);
                if (Refusal(signed) is { } refused)
                    return refused;
                dte = signed.Body;
                // Kept on the record straight away, so a later step that fails sends this same signed DTE.
                record.Receipts.Add(new EInvoiceReceipt { At = Now, Kind = DteReceipt, FileName = $"DTE_{track.DteType}_{track.Folio}.xml", Content = dte });
            }

            if (track.Timbre is not { Length: > 0 })
                track.Timbre = await TimbreAsync(client, dte, track, cancellationToken);

            var envio = await client.PostAsync("/api/v1/envio/generar", new JsonObject
            {
                ["Certificado"] = Certificate(),
                ["Tipo"] = EnvioType(track),
                ["Caratula"] = new JsonObject
                {
                    ["RutEmisor"] = Plain(CompanyRut()), ["RutReceptor"] = SiiRut,
                    ["FechaResolucion"] = Chile?.ResolutionDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    ["NumeroResolucion"] = Chile?.ResolutionNumber ?? 0
                }
            }, [CertificateFile(), new SimpleApiFile($"DTE_{track.DteType}_{track.Folio}.xml", dte, "application/xml")], cancellationToken);
            if (Refusal(envio) is { } envioRefused)
                return envioRefused;

            var sent = await client.PostAsync("/api/v1/envio/enviar", new JsonObject
            {
                ["Certificado"] = Certificate(), ["Ambiente"] = Ambiente(record), ["Tipo"] = EnvioType(track)
            }, [CertificateFile(), new SimpleApiFile($"EnvioDTE_{track.DteType}_{track.Folio}.xml", envio.Body, "application/xml")], cancellationToken);
            if (sent.Passing)
                return Retry($"SimpleAPI answered {(int)sent.Status} to the envío.");
            var json = sent.Json as JsonObject;
            var trackId = SimpleApiJson.Number(SimpleApiJson.Field(json, "trackId"));
            // A failed envío can still come back with ok set, so the track ID, which the SII gives only to an envío it received, decides.
            if (sent.KeyRefused || trackId is not > 0)
                return sent.KeyRefused ? Rejected(KeyProblem()) : RefusedBy(sent);

            track.TrackId = trackId.Value.ToString(CultureInfo.InvariantCulture);
            track.EnvioState = SimpleApiJson.Text(SimpleApiJson.Field(json, "estado"));
            track.SiiReceivedAt = Now;
            return new EInvoiceRouteResult { Status = EInvoiceStatus.Sending, CheckAgainAfter = SiiCheck, HistoryText = SimpleApiMessages.SentToSii };
        }
        catch (SimpleApiUnreachableException ex)
        {
            return Retry(ex.Message);
        }
    }

    /// <summary>Asks the SII, through SimpleAPI, what became of the envío the DTE went in.</summary>
    public async Task<EInvoiceRouteResult> PollAsync(EInvoiceSubmission submission, CancellationToken cancellationToken)
    {
        var record = submission.Record;
        if (record.Chile is not { TrackId: { } trackId } track)
            return await SendAsync(submission, cancellationToken);
        if (AccountProblem() is { } problem)
            return Rejected(problem);

        var boleta = DteTypes.IsBoleta(track.DteType);
        try
        {
            var client = new SimpleApiClient(context.Http, Key!);
            // A timbre SimpleAPI couldn't draw when the DTE was signed is asked for again, since the printed copy needs it.
            if (track.Timbre is not { Length: > 0 } && record.Receipts.LastOrDefault(r => r.Kind == DteReceipt)?.Content is { } dte)
                track.Timbre = await TimbreAsync(client, dte, track, cancellationToken);
            var answer = await client.PostAsync("/api/v1/consulta/envio", new JsonObject
            {
                ["Certificado"] = Certificate(), ["RutEmpresa"] = Plain(CompanyRut()),
                ["TrackId"] = long.Parse(trackId, CultureInfo.InvariantCulture), ["Ambiente"] = Ambiente(record), ["ServidorBoletaREST"] = boleta
            }, [CertificateFile()], cancellationToken);
            if (answer.KeyRefused)
                return Rejected(KeyProblem());
            if (!answer.Ok || answer.Json is not JsonObject json)
                return Retry($"SimpleAPI answered {(int)answer.Status} to the envío's state.", EInvoiceStatus.Sending);
            if (IsRepeated(json, track))
                return await RepeatedAsync(client, submission, track, json, cancellationToken);
            return FromEnvio(record, track, json);
        }
        catch (SimpleApiUnreachableException ex)
        {
            return Retry(ex.Message, EInvoiceStatus.Sending);
        }
    }

    // Supplier DTEs come from the SII's registro de compras, which is outside what Argo reads from SimpleAPI.
    public Task<IReadOnlyList<IncomingEInvoice>> FetchIncomingAsync(DateTime since, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<IncomingEInvoice>>([]);

    public Task<EInvoiceRouteResult> FollowUpAsync(EInvoiceSubmission submission, string followUp, CancellationToken cancellationToken) =>
        followUp == BuyerFollowUp
            ? BuyerAsync(submission, cancellationToken)
            : Task.FromResult(new EInvoiceRouteResult { Status = submission.Record.Status });

    /// <summary>The SII's word on the envío: still in process, rejected as a whole, or processed with the DTE accepted, accepted with reparos or rejected.</summary>
    internal EInvoiceRouteResult FromEnvio(EInvoiceRecord record, ChileTrack track, JsonObject json)
    {
        var state = SimpleApiJson.Text(SimpleApiJson.Field(json, "estado"))?.ToUpperInvariant() ?? string.Empty;
        track.EnvioState = state.Length == 0 ? track.EnvioState : state;
        var text = DetailFor(json, track) ?? SimpleApiJson.Text(SimpleApiJson.Field(json, "glosa"));

        if (state is "EPR" or "RPR" or "RLV")
        {
            var (_, rejected, reparos) = Counts(json, track.DteType);
            if (rejected > 0 || DetailState(json, track) is "RCH" or "RFR" or "RSC")
                return SiiRejected(track, text);
            if (reparos > 0 || state is "RPR" or "RLV" || DetailState(json, track) is "RPR" or "RLV")
            {
                track.Answer = ChileSiiAnswer.AcceptedWithReparos;
                track.SiiText = text;
                return AcceptedResult(track, SimpleApiMessages.AcceptedWithReparos);
            }
            track.Answer = ChileSiiAnswer.Accepted;
            return AcceptedResult(track, SimpleApiMessages.Accepted);
        }
        // An envío state starting with R, other than received, is the SII refusing the whole envío: schema, signature or carátula.
        if (state.Length > 0 && state[0] == 'R' && state is not ("REC" or "RPR" or "RLV"))
            return SiiRejected(track, text ?? state);

        track.Answer = ChileSiiAnswer.Received;
        return new EInvoiceRouteResult { Status = EInvoiceStatus.Sending, CheckAgainAfter = SiiCheck, HistoryText = SimpleApiMessages.WaitingForSii };
    }

    /// <summary>Whether the SII turned the DTE away as one it already has, as it does when an earlier try's answer was lost and the same folio went again.</summary>
    internal static bool IsRepeated(JsonObject json, ChileTrack track)
    {
        var state = SimpleApiJson.Text(SimpleApiJson.Field(json, "estado"))?.ToUpperInvariant();
        var text = string.Join(" ", new[] { DetailFor(json, track), SimpleApiJson.Text(SimpleApiJson.Field(json, "glosa")) }.OfType<string>());
        return state == "RPT" || DetailState(json, track) == "RPT" || text.Contains("repetid", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Asks the SII about the folio it already holds and keeps that DTE when its total, date and receiver are this one's; otherwise the rejection stands.</summary>
    private async Task<EInvoiceRouteResult> RepeatedAsync(SimpleApiClient client, EInvoiceSubmission submission, ChileTrack track, JsonObject envio,
        CancellationToken cancellationToken)
    {
        var record = submission.Record;
        var header = (JsonNode.Parse(submission.File.Content) as JsonObject)?["Documento"]?["Encabezado"];
        var answer = await client.PostAsync("/api/v1/consulta/dte", new JsonObject
        {
            ["Certificado"] = Certificate(), ["RutEmpresa"] = Plain(CompanyRut()), ["RutReceptor"] = SimpleApiJson.Text(header?["Receptor"]?["Rut"]),
            ["Tipo"] = track.DteType, ["Folio"] = track.Folio, ["FechaDTE"] = SimpleApiJson.Text(header?["IdentificacionDTE"]?["FechaEmision"]),
            ["Total"] = SimpleApiJson.Number(header?["Totales"]?["MontoTotal"]) ?? 0, ["Ambiente"] = Ambiente(record),
            ["ServidorBoletaREST"] = DteTypes.IsBoleta(track.DteType)
        }, [CertificateFile()], cancellationToken);
        if (answer.KeyRefused)
            return Rejected(KeyProblem());
        if (!answer.Ok || answer.Json is not JsonObject json)
            return Retry($"SimpleAPI answered {(int)answer.Status} to the DTE's state.", EInvoiceStatus.Sending);
        // DOK is the SII's "received, and the data match what it holds".
        if (SimpleApiJson.Text(SimpleApiJson.Field(json, "estado"))?.ToUpperInvariant() != "DOK")
            return FromEnvio(record, track, envio);
        track.EnvioState = SimpleApiJson.Text(SimpleApiJson.Field(envio, "estado"))?.ToUpperInvariant() ?? track.EnvioState;
        track.Answer = ChileSiiAnswer.Accepted;
        return AcceptedResult(track, SimpleApiMessages.AcceptedEarlier);
    }

    /// <summary>Reads the buyer's events on a factura until one accepts or claims it, or its eight days pass.</summary>
    private async Task<EInvoiceRouteResult> BuyerAsync(EInvoiceSubmission submission, CancellationToken cancellationToken)
    {
        var record = submission.Record;
        if (record.Chile is not { } track || !DteTypes.BuyerAnswers(track.DteType) || AccountProblem() != null)
            return new EInvoiceRouteResult { Status = record.Status };

        SimpleApiAnswer answer;
        try
        {
            answer = await new SimpleApiClient(context.Http, Key!).PostAsync("/api/v1/compras/eventos", new JsonObject
            {
                ["Certificado"] = Certificate(), ["Tipo"] = track.DteType, ["Folio"] = track.Folio,
                ["RutEmpresa"] = Plain(CompanyRut()), ["Ambiente"] = Ambiente(record)
            }, [CertificateFile()], cancellationToken);
        }
        catch (SimpleApiUnreachableException ex)
        {
            return Retry(ex.Message, record.Status);
        }
        if (answer.Passing)
            return Retry($"SimpleAPI answered {(int)answer.Status} to the buyer's events.", record.Status);

        var added = answer.Ok ? AddEvents(track, answer.Json) : 0;
        if (track.BuyerEvents.FirstOrDefault(e => ChileBuyerActions.IsClaim(e.Code)) is { } claim)
        {
            return new EInvoiceRouteResult
            {
                Status = EInvoiceStatus.RejectedByCustomer, HistoryText = SimpleApiMessages.BuyerClaimed,
                Problems =
                [
                    new EInvoiceProblem
                    {
                        Source = EInvoiceProblemSource.Customer, Code = claim.Code, SystemText = ChileBuyerActions.Name(claim.Code),
                        Meaning = SimpleApiMessages.ClaimMeaning, WhatToDo = [SimpleApiMessages.ClaimStep, SimpleApiMessages.ClaimCancelStep]
                    }
                ]
            };
        }
        if (track.IsAcceptedByBuyer)
            return new EInvoiceRouteResult { Status = record.Status, HistoryText = added > 0 ? SimpleApiMessages.BuyerAccepted : null };
        var today = TimeZoneInfo.ConvertTime(context.Clock.GetUtcNow(), TimeZoneInfo.Local).Date;
        if (track.ClaimDeadline is { } deadline && today > deadline)
            return new EInvoiceRouteResult { Status = record.Status, HistoryText = SimpleApiMessages.BuyerDaysPassed };
        return new EInvoiceRouteResult { Status = record.Status, CheckAgainAfter = BuyerCheck };
    }

    /// <summary>Adds the events the registry lists that the track doesn't have yet, and returns how many.</summary>
    internal static int AddEvents(ChileTrack track, JsonNode? json)
    {
        var list = json as JsonArray
                   ?? SimpleApiJson.Field(json as JsonObject, "eventos") as JsonArray
                   ?? SimpleApiJson.Field(json as JsonObject, "listaEventosDoc") as JsonArray
                   ?? [];
        var added = 0;
        foreach (var item in list.OfType<JsonObject>())
        {
            var code = SimpleApiJson.Text(SimpleApiJson.Field(item, "codEvento"))?.ToUpperInvariant();
            if (code is not ("ACD" or "RCD" or "ERM" or "RFP" or "RFT"))
                continue;
            var at = DateTime.TryParse(SimpleApiJson.Text(SimpleApiJson.Field(item, "fechaEvento")), CultureInfo.InvariantCulture, DateTimeStyles.None, out var when)
                ? when
                : DateTime.MinValue;
            if (track.BuyerEvents.Any(e => e.Code == code && e.At == at))
                continue;
            track.BuyerEvents.Add(new ChileBuyerEvent { Code = code, At = at, Rut = SimpleApiJson.Text(SimpleApiJson.Field(item, "rutResponsable")) });
            added++;
        }
        return added;
    }

    private EInvoiceRouteResult AcceptedResult(ChileTrack track, string history) => new()
    {
        Status = EInvoiceStatus.Accepted, HistoryText = history,
        FollowUps = DteTypes.BuyerAnswers(track.DteType) ? [BuyerFollowUp] : []
    };

    private static EInvoiceRouteResult SiiRejected(ChileTrack track, string? text)
    {
        track.Answer = ChileSiiAnswer.Rejected;
        track.SiiText = text;
        return new EInvoiceRouteResult
        {
            Status = EInvoiceStatus.Rejected, HistoryText = SimpleApiMessages.Rejected,
            Problems =
            [
                new EInvoiceProblem
                {
                    Source = EInvoiceProblemSource.TaxSystem, Code = track.EnvioState ?? "SII", SystemText = text,
                    Meaning = SimpleApiMessages.SiiRejected, WhatToDo = [SimpleApiMessages.SiiRejectedStep]
                }
            ]
        };
    }

    // The counts of the DTE's type in the processed envío: estados for a DTE envío, estadistica for boletas.
    private static (long Accepted, long Rejected, long Reparos) Counts(JsonObject json, int type)
    {
        var rows = (SimpleApiJson.Field(json, "estados") as JsonArray ?? SimpleApiJson.Field(json, "estadistica") as JsonArray ?? []).OfType<JsonObject>().ToList();
        var row = rows.FirstOrDefault(r => (SimpleApiJson.Number(SimpleApiJson.Field(r, "tipoDocumento")) ?? SimpleApiJson.Number(SimpleApiJson.Field(r, "tipo"))) == type)
                  ?? rows.FirstOrDefault();
        long Count(params string[] names) => names.Select(n => SimpleApiJson.Number(SimpleApiJson.Field(row, n))).FirstOrDefault(n => n != null) ?? 0;
        return row == null ? (0, 0, 0)
            : (Count("cantidadAceptados", "aceptados"), Count("cantidadRechazados", "rechazados"), Count("cantidadReparos", "reparos"));
    }

    private static JsonObject? DetailRow(JsonObject json, ChileTrack track) =>
        (SimpleApiJson.Field(json, "detalles") as JsonArray ?? []).OfType<JsonObject>()
        .FirstOrDefault(d => SimpleApiJson.Number(SimpleApiJson.Field(d, "folio")) == track.Folio);

    private static string? DetailState(JsonObject json, ChileTrack track) =>
        SimpleApiJson.Text(SimpleApiJson.Field(DetailRow(json, track), "estado"))?.ToUpperInvariant();

    // A boleta's own row says what the SII found on it, with each error's description.
    private static string? DetailFor(JsonObject json, ChileTrack track) => DetailRow(json, track) is { } row
        ? string.Join(" ", new[] { SimpleApiJson.Text(SimpleApiJson.Field(row, "descripcion")), SimpleApiJson.Text(SimpleApiJson.Field(row, "errores")) }.OfType<string>()) is
            { Length: > 0 } text ? text : null
        : null;

    /// <summary>The timbre's PDF417 picture, which SimpleAPI draws from the signed DTE, as a PNG or base64 text; null when it couldn't.</summary>
    private static async Task<byte[]?> TimbreAsync(SimpleApiClient client, byte[] dte, ChileTrack track, CancellationToken cancellationToken)
    {
        var answer = await client.PostAsync("/api/v1/impresion/timbre", null,
            [new SimpleApiFile($"DTE_{track.DteType}_{track.Folio}.xml", dte, "application/xml")], cancellationToken);
        if (!answer.Ok)
            return null;
        if (IsPicture(answer.Body))
            return answer.Body;
        var text = System.Text.Encoding.ASCII.GetString(answer.Body).Trim().Trim('"');
        var comma = text.IndexOf(',');
        if (text.StartsWith("data:", StringComparison.Ordinal) && comma > 0)
            text = text[(comma + 1)..];
        try
        {
            return Convert.FromBase64String(text) is var picture && IsPicture(picture) ? picture : null;
        }
        catch (FormatException)
        {
            return null;
        }
    }

    // The window and the PDF draw the timbre as a picture, so anything else SimpleAPI sends is left for a later check.
    internal static bool IsPicture(byte[] bytes) => bytes.Length > 8 && (bytes.AsSpan(0, 4).SequenceEqual((byte[])[0x89, (byte)'P', (byte)'N', (byte)'G'])
        || (bytes[0] == 0xFF && bytes[1] == 0xD8) || (bytes[0] == (byte)'G' && bytes[1] == (byte)'I' && bytes[2] == (byte)'F') || (bytes[0] == (byte)'B' && bytes[1] == (byte)'M'));

    /// <summary>A refusal of the signing or the envío, before the SII saw the DTE; null when the call went through.</summary>
    private static EInvoiceRouteResult? Refusal(SimpleApiAnswer answer)
    {
        if (answer.Passing)
            return Retry($"SimpleAPI answered {(int)answer.Status}.");
        if (answer.KeyRefused)
            return Rejected(KeyProblem());
        return answer.Ok ? null : RefusedBy(answer);
    }

    private static EInvoiceRouteResult RefusedBy(SimpleApiAnswer answer) => new()
    {
        Status = EInvoiceStatus.Rejected,
        Problems =
        [
            new EInvoiceProblem
            {
                Source = EInvoiceProblemSource.TaxSystem, Code = "SIMPLEAPI-" + ((int)answer.Status).ToString(CultureInfo.InvariantCulture),
                SystemText = answer.Message ?? $"SimpleAPI answered {(int)answer.Status}.", Meaning = SimpleApiMessages.Refused, WhatToDo = [SimpleApiMessages.RefusedStep]
            }
        ]
    };

    /// <summary>Why the settings can't sign or send, or null when they can.</summary>
    private EInvoiceProblem? AccountProblem()
    {
        if (Key == null)
            return Check("ARGO-CL-KEY", SimpleApiMessages.KeyNotAccepted, SimpleApiMessages.KeyStep, "SimpleApiKey");
        if (context.Credentials.ChileCertificate is not { Length: > 0 } || string.IsNullOrEmpty(context.Credentials.ChileCertificatePassword))
            return Check("ARGO-CL-CERT", SimpleApiMessages.CertificateMissing, SimpleApiMessages.CertificateStep, "ChileCertificate");
        if (!ChileRut.IsValid(Chile?.SignerRut))
            return Check("ARGO-CL-SIGNER", SimpleApiMessages.SignerMissing, SimpleApiMessages.SignerStep, "ChileSignerRut");
        if (!ChileRut.IsValid(CompanyRut()))
            return Check("ARGO-CL-RUT-OWN", SimpleApiMessages.CompanyRutMissing, SimpleApiMessages.CompanyRutStep, "TaxNumber");
        return null;
    }

    private static EInvoiceProblem KeyProblem() => Check("ARGO-CL-KEY", SimpleApiMessages.KeyNotAccepted, SimpleApiMessages.KeyStep, "SimpleApiKey");

    private static EInvoiceProblem Check(string code, string meaning, string step, string field) => new()
    {
        Source = EInvoiceProblemSource.Check, Code = code, Meaning = meaning, WhatToDo = [step],
        Field = new EInvoiceFieldRef { Target = EInvoiceFieldTarget.Settings, Name = field }
    };

    private byte[]? CafFor(ChileTrack track) =>
        Chile?.Cafs.FirstOrDefault(c => c.Type == track.DteType && c.From <= track.Folio && track.Folio <= c.To) is { } caf
            ? context.Credentials.ChileCafs?.GetValueOrDefault(caf.Key)
            : null;

    private JsonObject Certificate() => new()
    {
        ["Rut"] = Plain(Chile?.SignerRut), ["Password"] = context.Credentials.ChileCertificatePassword
    };

    private SimpleApiFile CertificateFile() => new("certificado.pfx", context.Credentials.ChileCertificate!, "application/x-pkcs12");

    private string? CompanyRut() => EInvoiceSettingsDraft.HomeRegistration(context.Company)?.Number;

    // An envío of boletas goes to the SII's boleta service; every other DTE in an EnvioDTE.
    private static int EnvioType(ChileTrack track) => DteTypes.IsBoleta(track.DteType) ? 2 : 1;

    // SimpleAPI's Ambiente: 0 sends to the SII's certification environment, 1 to production.
    private static int Ambiente(EInvoiceRecord record) => record.Environment == EInvoiceEnvironment.Production ? 1 : 0;

    /// <summary>A RUT as the SII's files write it, without points: 77482915-6.</summary>
    internal static string Plain(string? rut)
    {
        var clean = new string((rut ?? string.Empty).Where(c => char.IsAsciiDigit(c) || c is 'k' or 'K').ToArray()).ToUpperInvariant();
        return clean.Length < 2 ? clean : clean[..^1] + "-" + clean[^1..];
    }

    private static EInvoiceRouteResult Rejected(EInvoiceProblem problem) => new() { Status = EInvoiceStatus.Rejected, Problems = [problem] };

    private static EInvoiceRouteResult Retry(string error, EInvoiceStatus status = EInvoiceStatus.WaitingToSend) =>
        new() { Status = status, TryAgain = true, Error = error, HistoryText = SimpleApiMessages.Unreachable };

    private static EInvoiceConnectionResult NotConnected(string summary) => new() { Ok = false, Summary = summary };
}
