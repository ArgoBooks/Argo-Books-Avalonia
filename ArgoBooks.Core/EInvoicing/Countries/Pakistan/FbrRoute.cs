using System.Globalization;
using System.Text.Json.Nodes;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.Incoming;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Routes;
using ArgoBooks.Core.EInvoicing.Settings;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Pakistan;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.Pakistan;

namespace ArgoBooks.Core.EInvoicing.Pakistani;

/// <summary>What FBR said about a buyer's number: its registration type from Get_Reg_Type and its Active Taxpayers List status from statl.</summary>
public sealed record FbrBuyerCheck(bool Answered, bool? Registered, bool? Active, string? Problem);

/// <summary>Posts sales tax invoices and debit notes to FBR through PRAL with the business's own token, validating each first.</summary>
public sealed class FbrRoute(EInvoiceRouteContext context) : IEInvoiceRoute
{
    private CompanyData Data => context.Company;
    private PakistanEInvoiceSettings? Settings => context.Settings as PakistanEInvoiceSettings;
    private DateTime Now => context.Clock.GetUtcNow().UtcDateTime;

    /// <summary>How long a post waits for FBR's answer, whatever the caller waits for, so a short wait before printing never cuts a post off.</summary>
    internal static TimeSpan PostTimeout { get; set; } = TimeSpan.FromSeconds(60);

    /// <summary>The token for the environment: the sandbox token never reaches production, and the other way round (STGO 46 para 1(4)).</summary>
    public static string? TokenFor(EInvoiceCredentials? credentials, EInvoiceEnvironment environment) =>
        (environment == EInvoiceEnvironment.Production ? credentials?.FbrProductionToken : credentials?.FbrSandboxToken)?.Trim() is { Length: > 0 } token
            ? token
            : null;

    public async Task<EInvoiceConnectionResult> TestConnectionAsync(CancellationToken cancellationToken)
    {
        if (!FbrDigitalInvoicing.IsNtnOrCnic(FbrDigitalInvoicing.SellerNtn(Data)))
            return NotConnected(PakistanModule.NtnMissing);
        // The production token is used once IRIS has issued it; until then the sandbox token posts the scenarios.
        var environment = TokenFor(context.Credentials, EInvoiceEnvironment.Production) != null ? EInvoiceEnvironment.Production : EInvoiceEnvironment.Test;
        if (TokenFor(context.Credentials, environment) is not { } token)
            return NotConnected(PakistanModule.TokenMissing);

        var client = new FbrClient(context.Http, token);
        try
        {
            var provinces = await client.GetAsync(FbrClient.ProvincesUrl, cancellationToken);
            if (provinces.Unauthorized)
                return NotConnected(TokenRefused);
            if (!provinces.Ok)
                return NotConnected(PralDown);
            await ReadListsAsync(client, cancellationToken);
            var summary = environment == EInvoiceEnvironment.Production ? ConnectedProduction : ConnectedSandbox;
            if (environment == EInvoiceEnvironment.Test && Settings is { } settings)
                summary = await PostScenariosAsync(client, settings, cancellationToken) switch
                {
                    0 when FbrDigitalInvoicing.ScenariosFor(settings.Activity, settings.Sector).All(s => settings.ScenariosPassed.ContainsKey(s.Id)) => AllScenariosPassed,
                    0 => ConnectedSandbox,
                    _ => ScenariosPosted
                };
            return new EInvoiceConnectionResult { Ok = true, Environment = environment, Summary = summary, ValidUntil = Settings?.TokenValidTo };
        }
        catch (FbrUnreachableException)
        {
            return NotConnected(Unreachable);
        }
    }

    /// <summary>Validates the stored request, then posts it, and accepts it only when FBR answers 00 for the invoice and every item.</summary>
    public async Task<EInvoiceRouteResult> SendAsync(EInvoiceSubmission submission, CancellationToken cancellationToken)
    {
        var record = submission.Record;
        var production = record.Environment == EInvoiceEnvironment.Production;
        if (TokenFor(context.Credentials, record.Environment) is not { } token)
            return Refused(Problem("ARGO-PK-TOKEN", PakistanModule.TokenMissing, PakistanModule.TokenStep, "Token"));

        var client = new FbrClient(context.Http, token);
        var body = submission.File.Content;
        FbrAnswer validated;
        try
        {
            validated = await client.PostAsync(production ? FbrDigitalInvoicing.ProductionValidateUrl : FbrDigitalInvoicing.SandboxValidateUrl, body, cancellationToken);
        }
        catch (FbrUnreachableException ex)
        {
            return Retry(ex.Message, Unreachable);
        }
        if (Answered(validated) is { } notValid)
            return notValid;

        record.Log(Now, production ? PostedProduction : PostedSandbox);
        // FBR may take a post it doesn't answer, so the record waits for the owner until a clear answer comes back.
        record.AwaitsOwner = true;
        FbrAnswer posted;
        using (var post = new CancellationTokenSource(PostTimeout))
        {
            try
            {
                posted = await client.PostAsync(production ? FbrDigitalInvoicing.ProductionPostUrl : FbrDigitalInvoicing.SandboxPostUrl, body, post.Token);
            }
            catch (Exception ex)
            {
                return Unanswered(ex is OperationCanceledException ? "PRAL did not answer the post within 60 seconds." : ex.Message);
            }
        }
        if (posted.Passing)
            return Unanswered($"PRAL answered {(int)posted.Status}.");
        if (!posted.Unauthorized && FbrResponse.Read(posted.Json) == null)
            return Unanswered("PRAL answered with something that isn't FBR's answer.");
        record.AwaitsOwner = false;
        if (Answered(posted) is { } notPosted)
            return notPosted;

        var response = FbrResponse.Read(posted.Json)!;
        if (string.IsNullOrWhiteSpace(response.InvoiceNumber))
        {
            record.AwaitsOwner = true;
            return Unanswered("FBR answered without an invoice number.");
        }
        if (!production && Settings is { } settings && ScenarioOf(body) is { } scenario)
            settings.ScenariosPassed.TryAdd(scenario, Now);
        return new EInvoiceRouteResult
        {
            Status = EInvoiceStatus.Accepted,
            HistoryText = production ? Accepted : AcceptedSandbox,
            Ids = new EInvoiceIdentifiers
            {
                FbrInvoiceNumber = response.InvoiceNumber,
                FbrItemNumbers = [.. response.Items.OrderBy(i => i.Line).Select(i => i.InvoiceNo ?? string.Empty)]
            }
        };
    }

    // FBR answers each post at once and offers no lookup, so a document still waiting has had no answer and is left to the owner.
    public Task<EInvoiceRouteResult> PollAsync(EInvoiceSubmission submission, CancellationToken cancellationToken)
    {
        submission.Record.AwaitsOwner = true;
        return Task.FromResult(Unanswered("No answer to the post."));
    }

    // Purchases reach Annex-A from the suppliers' own posts, so nothing is fetched.
    public Task<IReadOnlyList<IncomingEInvoice>> FetchIncomingAsync(DateTime since, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<IncomingEInvoice>>([]);

    /// <summary>Asks FBR whether a buyer's NTN or CNIC is registered for sales tax (Get_Reg_Type) and on the Active Taxpayers List on the day (statl).</summary>
    public static async Task<FbrBuyerCheck> CheckBuyerAsync(EInvoiceRouteContext context, string number, DateTime day, CancellationToken cancellationToken)
    {
        var environment = TokenFor(context.Credentials, EInvoiceEnvironment.Production) != null ? EInvoiceEnvironment.Production : EInvoiceEnvironment.Test;
        if (TokenFor(context.Credentials, environment) is not { } token)
            return new FbrBuyerCheck(false, null, null, PakistanModule.TokenMissing);
        if (FbrDigitalInvoicing.Digits(number) is not { } digits || !FbrDigitalInvoicing.IsNtnOrCnic(digits))
            return new FbrBuyerCheck(false, null, null, FbrErrors.Meaning("0002"));

        var client = new FbrClient(context.Http, token);
        try
        {
            var type = await client.PostAsync(FbrClient.RegistrationTypeUrl, new JsonObject { ["Registration_No"] = digits }, cancellationToken);
            if (type.Unauthorized)
                return new FbrBuyerCheck(false, null, null, TokenRefused);
            if (!type.Ok || type.Json is not JsonObject typeBody)
                return new FbrBuyerCheck(false, null, null, PralDown);
            var registered = string.Equals(FbrClient.Text(typeBody["REGISTRATION_TYPE"]), "Registered", StringComparison.OrdinalIgnoreCase);

            var status = await client.PostAsync(FbrClient.ActiveTaxpayerUrl,
                new JsonObject { ["regno"] = digits, ["date"] = day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) }, cancellationToken);
            bool? active = status.Ok && status.Json is JsonObject statusBody && FbrClient.Text(statusBody["status"]) is { } text
                ? string.Equals(text, "Active", StringComparison.OrdinalIgnoreCase)
                : null;
            return new FbrBuyerCheck(true, registered, active, null);
        }
        catch (FbrUnreachableException)
        {
            return new FbrBuyerCheck(false, null, null, Unreachable);
        }
    }

    /// <summary>What to tell the outbox about an answer that isn't a clean 00, or null when it is one.</summary>
    private EInvoiceRouteResult? Answered(FbrAnswer answer)
    {
        if (answer.Unauthorized)
            return Refused(FbrErrors.Problem("0401", TokenRefused));
        if (answer.Passing)
            return Retry($"PRAL answered {(int)answer.Status}.", Unreachable);
        if (FbrResponse.Read(answer.Json) is not { } response)
            return answer.Ok ? Retry("PRAL answered with something that isn't FBR's answer.", Unreachable) : Retry($"PRAL answered {(int)answer.Status}.", Unreachable);
        if (response.Valid)
            return null;

        List<EInvoiceProblem> problems = [];
        if (response.ErrorCode != null || response.StatusCode != "00")
            problems.Add(FbrErrors.Problem(response.ErrorCode, response.Error));
        foreach (var item in response.Items.Where(i => !i.Valid))
        {
            if (problems.Any(p => p.Code == item.ErrorCode && p.SystemText == item.Error?.Trim()))
                continue;
            problems.Add(FbrErrors.Problem(item.ErrorCode, item.Error, item.Line - 1));
        }
        if (problems.Count == 0)
            problems.Add(FbrErrors.Problem(null, response.Error));
        return Refused([.. problems]);
    }

    /// <summary>Reads FBR's units and the units it takes for each HS code the business sells, which the product window and the checks use.</summary>
    private async Task ReadListsAsync(FbrClient client, CancellationToken cancellationToken)
    {
        if (Settings is not { } settings)
            return;
        var units = await client.GetAsync(FbrClient.UnitsUrl, cancellationToken);
        if (units.Ok && units.Json is JsonArray list)
        {
            var names = list.OfType<JsonObject>().Select(u => FbrClient.Text(u["description"])).OfType<string>().Distinct().ToList();
            if (names.Count > 0)
                settings.Units = names;
        }
        var codes = Data.Products.Select(p => p.Pakistan?.HsCode).Where(FbrDigitalInvoicing.IsHsCode).OfType<string>().Distinct().ToList();
        var found = new Dictionary<string, List<string>>(settings.HsUnits);
        foreach (var code in codes)
        {
            var answer = await client.GetAsync(FbrClient.HsUnitsUrl(code), cancellationToken);
            if (answer.Ok && answer.Json is JsonArray allowed)
                found[code] = allowed.OfType<JsonObject>().Select(u => FbrClient.Text(u["description"])).OfType<string>().Distinct().ToList();
        }
        settings.HsUnits = found;
        settings.ListsReadAt = Now;
    }

    /// <summary>Posts a sandbox invoice for each scenario still to pass that the company's own customers and products can make. Returns how many passed.</summary>
    private async Task<int> PostScenariosAsync(FbrClient client, PakistanEInvoiceSettings settings, CancellationToken cancellationToken)
    {
        var passed = 0;
        foreach (var scenario in FbrDigitalInvoicing.ScenariosFor(settings.Activity, settings.Sector).Where(s => !settings.ScenariosPassed.ContainsKey(s.Id)))
        {
            if (ScenarioInvoice(settings, scenario.Id) is not { } invoice)
                continue;
            var body = FbrPayload.For(Data, invoice, null, scenario.Id);
            if (invoice.Pakistan?.BuyerType == FbrBuyerType.Unregistered)
                body["buyerNTNCNIC"] = string.Empty;
            var answer = await client.PostAsync(FbrDigitalInvoicing.SandboxPostUrl, body, cancellationToken);
            if (FbrResponse.Read(answer.Json) is { Valid: true, InvoiceNumber.Length: > 0 })
            {
                settings.ScenariosPassed[scenario.Id] = Now;
                passed++;
            }
        }
        return passed;
    }

    /// <summary>A one-line invoice for a scenario from the company's own data, or null when it has nothing that fits, such as no product with a retail price.</summary>
    private Invoice? ScenarioInvoice(PakistanEInvoiceSettings settings, string scenario)
    {
        var (saleType, registered) = scenario switch
        {
            "SN001" => (FbrDigitalInvoicing.StandardSaleType, true),
            "SN002" or "SN026" => (FbrDigitalInvoicing.StandardSaleType, false),
            "SN008" or "SN027" => (FbrDigitalInvoicing.ThirdScheduleSaleType, false),
            _ => ((string?)null, false)
        };
        if (saleType == null)
            return null;
        var third = saleType == FbrDigitalInvoicing.ThirdScheduleSaleType;
        var product = Data.Products.FirstOrDefault(p => FbrDigitalInvoicing.IsHsCode(p.Pakistan?.HsCode) && !string.IsNullOrWhiteSpace(p.Pakistan?.FbrUnit)
                                                        && p.UnitPrice > 0 && (!third || p.Pakistan?.RetailPrice > 0));
        var customer = Data.Customers.FirstOrDefault(c => (c.Pakistan?.BuyerType ?? FbrBuyerType.Registered) == FbrBuyerType.Registered
                                                          && FbrDigitalInvoicing.IsNtnOrCnic(FbrDigitalInvoicing.Digits(c.TaxNumber)) && c.Pakistan?.Province != null);
        if (product == null || customer == null)
            return null;
        var today = FbrInvoiceHtml.PakistanTime(Now).Date;
        return new Invoice
        {
            CustomerId = customer.Id,
            IssueDate = today,
            LineItems =
            [
                new LineItem
                {
                    ProductId = product.Id, Description = product.Name, Quantity = 1, UnitPrice = product.UnitPrice,
                    HsnCode = product.Pakistan!.HsCode, Unit = product.Pakistan.FbrUnit!, RetailPrice = product.Pakistan.RetailPrice
                }
            ],
            Pakistan = new InvoicePakistan
            {
                SaleType = saleType, BuyerType = registered ? FbrBuyerType.Registered : FbrBuyerType.Unregistered,
                SellerProvince = settings.Province, BuyerProvince = customer.Pakistan!.Province
            }
        };
    }

    private static string? ScenarioOf(byte[] body)
    {
        try
        {
            return FbrClient.Text((JsonNode.Parse(body) as JsonObject)?["scenarioId"]);
        }
        catch (System.Text.Json.JsonException)
        {
            return null;
        }
    }

    private static EInvoiceRouteResult Retry(string error, string? history) =>
        new() { Status = EInvoiceStatus.WaitingToSend, TryAgain = true, Error = error, HistoryText = history };

    /// <summary>A post FBR may have taken without answering: it stays posted with no answer until the owner enters FBR's number from IRIS or posts it again.</summary>
    private static EInvoiceRouteResult Unanswered(string error) =>
        new() { Status = EInvoiceStatus.Sending, Error = error, HistoryText = NoAnswerToPost };

    private static EInvoiceRouteResult Refused(params EInvoiceProblem[] problems) =>
        new() { Status = EInvoiceStatus.Rejected, HistoryText = RefusedByFbr, Problems = [.. problems] };

    private static EInvoiceProblem Problem(string code, string meaning, string step, string field) => new()
    {
        Source = EInvoiceProblemSource.Check, Code = code, Meaning = meaning, WhatToDo = [step],
        Field = new EInvoiceFieldRef { Target = EInvoiceFieldTarget.Settings, Name = field }
    };

    private static EInvoiceConnectionResult NotConnected(string summary) => new() { Ok = false, Summary = summary };

    // The texts are constants because the windows translate them when they show them, and the translation tool reads constants.
    public const string ConnectedProduction = "Connected to FBR through PRAL with the production token. Invoices post to FBR as they are issued.";
    public const string ConnectedSandbox = "Connected to FBR's sandbox with the sandbox token. Issue an invoice of each kind still listed to pass its scenario.";
    public const string ScenariosPosted = "Connected to FBR's sandbox. Argo posted test invoices for the scenarios your customers and products can make.";
    public const string AllScenariosPassed = "Every scenario has passed. IRIS now shows your production token: paste it here and press Test connection again.";
    public const string TokenRefused = "FBR didn't accept the token. Check it is the one IRIS shows for your NTN, and that this office's internet address is whitelisted.";
    public const string PralDown = "PRAL's gateway isn't answering as it should. Try again in a few minutes.";
    public const string Unreachable = "PRAL's gateway couldn't be reached. Argo keeps the invoice and posts it when the connection is back.";
    public const string NoAnswerToPost = "FBR didn't answer the post, so Argo won't post it again by itself. Check IRIS: if it lists the invoice, enter its FBR number here; if not, choose Post again.";
    public const string PostingAgain = "You chose Post again after checking IRIS";
    public const string NumberFromIris = "You entered the FBR invoice number from IRIS";
    public const string PostedProduction = "Posted to FBR through PRAL with the production token";
    public const string PostedSandbox = "Posted to FBR's sandbox through PRAL with the sandbox token";
    public const string Accepted = "FBR accepted it and gave it its FBR invoice number";
    public const string AcceptedSandbox = "FBR's sandbox accepted it. A sandbox invoice doesn't count for sales tax.";
    public const string RefusedByFbr = "Refused by FBR";
}
