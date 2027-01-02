using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Integrations;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.Integrations;

namespace ArgoBooks.Tests.Services.Integrations;

/// <summary>
/// argorobots.com's feed read endpoint and Qonto's file links, answering with Qonto's JSON as its documentation gives it,
/// filled with Maison Corbel's accounts and lines from the feed screens.
/// </summary>
internal sealed class QontoFeedFake : HttpMessageHandler
{
    public const string Main = "7a9c1e52-4d1b-4c1f-9b3e-0f2a6d8e4821";
    public const string Reserve = "b3e07c2d-61f4-4a8e-a0d5-93c1f7e29037";
    public const string FilesHost = "qonto-files.test";

    /// <summary>The organization answer's bank_accounts, which a test can change.</summary>
    public JsonArray BankAccounts { get; } =
    [
        Account(Main, "Compte principal", "FR7616958000010000000004821", 24318.72m, main: true),
        Account(Reserve, "Réserve TVA", "FR7616958000010000000009037", 6450.00m, main: false)
    ];

    /// <summary>Each account's transactions in the order Qonto lists them, by last change.</summary>
    public Dictionary<string, List<JsonObject>> Transactions { get; } = new()
    {
        [Main] = [],
        [Reserve] = []
    };

    /// <summary>The receipt files Qonto holds, by attachment id.</summary>
    public Dictionary<string, (string FileName, string ContentType, byte[] Bytes)> Files { get; } = [];

    public int PageSize { get; set; } = 100;

    /// <summary>Lists declined and reversed payments too, which argorobots.com does not ask Qonto for today.</summary>
    public bool ListsDeclined { get; set; }

    /// <summary>An answer to give instead, by op, or by "transactions:{account id}".</summary>
    public Dictionary<string, (HttpStatusCode Status, string Code, string? Reason)> Failures { get; } = [];

    /// <summary>Thrown instead of answering, as when the network is down.</summary>
    public bool Offline { get; set; }

    public List<(string Op, JsonElement Params)> Reads { get; } = [];

    public int Downloads { get; private set; }

    public FeedApiClient Api() => new(new HttpClient(this, disposeHandler: false), (_, _) => Task.CompletedTask);

    public HttpClient FileClient() => new(this, disposeHandler: false);

    public IEnumerable<JsonElement> TransactionReads(string accountId) =>
        Reads.Where(r => r.Op == "transactions" && r.Params.GetProperty("bank_account_id").GetString() == accountId).Select(r => r.Params);

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        if (Offline)
            throw new HttpRequestException("No route to host.");

        if (request.RequestUri!.Host == FilesHost)
        {
            var id = request.RequestUri.AbsolutePath.Trim('/');
            if (!Files.TryGetValue(id, out var file))
                return new HttpResponseMessage(HttpStatusCode.Forbidden);
            Downloads++;
            var content = new ByteArrayContent(file.Bytes);
            content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(file.ContentType);
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
        }

        using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct));
        var op = body.RootElement.GetProperty("op").GetString()!;
        var parameters = body.RootElement.GetProperty("params").Clone();
        Reads.Add((op, parameters));

        var key = op == "transactions" ? $"transactions:{parameters.GetProperty("bank_account_id").GetString()}" : op;
        if (Failures.TryGetValue(key, out var failure) || Failures.TryGetValue(op, out failure))
            return Answer(failure.Status, new JsonObject
            {
                ["success"] = false, ["message"] = "Refused.", ["errorCode"] = failure.Code, ["reason"] = failure.Reason, ["timestamp"] = "2027-01-04T08:05:00Z"
            });

        JsonNode data = op switch
        {
            "organization" => new JsonObject
            {
                ["organization"] = new JsonObject
                {
                    ["id"] = "c5d1a0e3-2f8b-4d6a-9e47-maison-corbel",
                    ["name"] = "Maison Corbel",
                    ["slug"] = "maison-corbel-4821",
                    ["legal_name"] = "Maison Corbel",
                    ["locale"] = "fr",
                    ["legal_country"] = "FR",
                    ["bank_accounts"] = BankAccounts.DeepClone()
                }
            },
            "transactions" => Page(parameters),
            "attachment" => Attachment(parameters.GetProperty("id").GetString()!),
            _ => throw new InvalidOperationException(op)
        };
        return Answer(HttpStatusCode.OK, new JsonObject { ["success"] = true, ["data"] = data });
    }

    private JsonObject Page(JsonElement parameters)
    {
        var account = parameters.GetProperty("bank_account_id").GetString()!;
        var page = parameters.GetProperty("page").GetInt32();
        var pending = parameters.GetProperty("include_pending").GetBoolean();
        var listed = Transactions[account].Where(t => (string?)t["status"] switch
        {
            "completed" => true,
            "pending" => pending,
            _ => ListsDeclined
        }).ToList();
        var pages = Math.Max(1, (listed.Count + PageSize - 1) / PageSize);
        return new JsonObject
        {
            ["transactions"] = new JsonArray(listed.Skip((page - 1) * PageSize).Take(PageSize).Select(t => (JsonNode)t.DeepClone()).ToArray()),
            ["meta"] = new JsonObject
            {
                ["current_page"] = page,
                ["next_page"] = page < pages ? page + 1 : null,
                ["prev_page"] = page > 1 ? page - 1 : null,
                ["total_pages"] = pages,
                ["total_count"] = listed.Count,
                ["per_page"] = PageSize
            }
        };
    }

    private JsonObject Attachment(string id)
    {
        var file = Files[id];
        return new JsonObject
        {
            ["attachment"] = new JsonObject
            {
                ["id"] = id,
                ["created_at"] = "2027-01-02T12:20:00.000Z",
                ["file_name"] = file.FileName,
                ["file_size"] = file.Bytes.Length.ToString(),
                ["file_content_type"] = file.ContentType,
                ["url"] = $"https://{FilesHost}/{id}?X-Amz-Expires=1800\u0026X-Amz-Signature=abc",
                ["probative_attachment"] = new JsonObject { ["status"] = "unavailable" }
            }
        };
    }

    private static HttpResponseMessage Answer(HttpStatusCode status, JsonObject body) =>
        new(status) { Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json") };

    public static JsonObject Account(string id, string name, string iban, decimal balance, bool main) => new()
    {
        ["id"] = id,
        ["slug"] = "maison-corbel-" + name.ToLowerInvariant().Replace(' ', '-'),
        ["iban"] = iban,
        ["bic"] = "QNTOFRP1XXX",
        ["currency"] = "EUR",
        ["balance"] = balance,
        ["balance_cents"] = (long)(balance * 100),
        ["authorized_balance"] = balance,
        ["authorized_balance_cents"] = (long)(balance * 100),
        ["name"] = name,
        ["updated_at"] = "2027-01-04T07:58:12.000Z",
        ["status"] = "active",
        ["main"] = main,
        ["is_external_account"] = false,
        ["account_number"] = null
    };

    /// <summary>A transaction as Qonto's list gives it with attachments and VAT details included. Times are noon UTC, the same day everywhere.</summary>
    public static JsonObject Transaction(string id, string accountId, string day, string label, decimal amount, string operationType = "card",
        string status = "completed", decimal? vatAmount = null, decimal? vatRate = null, (decimal Amount, decimal Rate)[]? vatItems = null,
        (string Id, string FileName)[]? attachments = null, string? updatedAt = null, string? reference = null, string? counterpartyIban = null)
    {
        var at = $"{day}T12:00:00.000Z";
        var side = amount < 0 ? "debit" : "credit";
        var size = Math.Abs(amount);
        var transaction = new JsonObject
        {
            ["id"] = id,
            ["transaction_id"] = "maison-corbel-" + id,
            ["amount"] = size,
            ["amount_cents"] = (long)(size * 100),
            ["settled_balance"] = status == "completed" ? 24318.72m : null,
            ["settled_balance_cents"] = status == "completed" ? 2431872 : null,
            ["attachment_ids"] = new JsonArray((attachments ?? []).Select(a => (JsonNode)JsonValue.Create(a.Id)!).ToArray()),
            ["local_amount"] = size,
            ["local_amount_cents"] = (long)(size * 100),
            ["side"] = side,
            ["operation_type"] = operationType,
            ["currency"] = "EUR",
            ["local_currency"] = "EUR",
            ["label"] = label,
            ["clean_counterparty_name"] = label,
            ["settled_at"] = status == "completed" ? at : null,
            ["emitted_at"] = at,
            ["created_at"] = at,
            ["updated_at"] = updatedAt ?? at,
            ["status"] = status,
            ["note"] = null,
            ["reference"] = reference,
            ["vat_amount"] = vatAmount,
            ["vat_amount_cents"] = vatAmount is { } v ? (long)(v * 100) : null,
            ["vat_rate"] = vatRate,
            ["initiator_id"] = null,
            ["label_ids"] = new JsonArray(),
            ["attachment_lost"] = false,
            ["attachment_required"] = true,
            ["card_last_digits"] = operationType == "card" ? "4821" : null,
            ["category"] = "other_expense",
            ["subject_type"] = operationType == "qonto_fee" ? "BillingTransfer" : "Card",
            ["bank_account_id"] = accountId,
            ["is_external_transaction"] = false,
            ["attachments"] = new JsonArray((attachments ?? []).Select(a => (JsonNode)new JsonObject
            {
                ["id"] = a.Id,
                ["created_at"] = at,
                ["file_name"] = a.FileName,
                ["file_size"] = "48213",
                ["file_content_type"] = "application/pdf",
                ["url"] = $"https://{FilesHost}/{a.Id}",
                ["probative_attachment"] = new JsonObject { ["status"] = "unavailable" }
            }).ToArray()),
            ["vat_details"] = new JsonObject
            {
                ["items"] = new JsonArray((vatItems ?? []).Select(i => (JsonNode)new JsonObject
                {
                    ["amount"] = i.Amount,
                    ["amount_cents"] = (long)(i.Amount * 100),
                    ["amount_excluding_vat"] = Math.Round(i.Amount * 100m / i.Rate, 2),
                    ["amount_excluding_vat_cents"] = (long)Math.Round(i.Amount * 10000m / i.Rate),
                    ["rate"] = i.Rate
                }).ToArray())
            }
        };
        if (counterpartyIban != null)
            transaction[side == "credit" ? "income" : "transfer"] = new JsonObject
            {
                ["counterparty_account_number"] = counterpartyIban,
                ["counterparty_account_number_format"] = "IBAN",
                ["counterparty_bank_identifier"] = "QNTOFRP1XXX",
                ["counterparty_bank_identifier_format"] = "SWIFT_BIC"
            };
        return transaction;
    }

    /// <summary>Maison Corbel's lines on 28 December 2026 to 4 January 2027, as the Bank Matching screen shows them.</summary>
    public void AddCorbelLines()
    {
        Transactions[Main].AddRange(
        [
            Transaction("t-leroy", Main, "2026-12-28", "LEROY MERLIN LYON 7E", -86.40m, vatAmount: 14.40m, vatRate: 20m,
                attachments: [("att-leroy", "ticket-leroy-merlin-28-12.jpg")]),
            Transaction("t-fees", Main, "2026-12-31", "Qonto fees, Smart plan", -34.80m, "qonto_fee", vatAmount: 5.80m, vatRate: 20m,
                attachments: [("att-fees", "facture-qonto-decembre-2026.pdf")]),
            Transaction("t-raja", Main, "2027-01-02", "RAJA EMBALLAGES", -118.32m, vatAmount: 19.72m, vatRate: 20m,
                attachments: [("att-raja", "facture-raja-FA2027-0012.pdf")]),
            Transaction("t-sumup", Main, "2027-01-02", "SUMUP PAYOUT", 804.15m, "income", counterpartyIban: "FR7630004000031234567890143"),
            Transaction("t-poste", Main, "2027-01-02", "LA POSTE LYON BELLECOUR", -27.60m, vatAmount: 4.60m, vatRate: 20m,
                attachments: [("att-poste", "la-poste-02-01.pdf")]),
            Transaction("t-urssaf", Main, "2027-01-04", "URSSAF RHONE ALPES", -412.00m, "direct_debit", reference: "COTISATIONS T4 2026")
        ]);
        Transactions[Reserve].Add(
            Transaction("t-virement", Reserve, "2026-12-15", "Virement interne depuis Compte principal", 2000.00m, "transfer",
                counterpartyIban: "FR7616958000010000000004821"));

        foreach (var (id, name) in new[] { ("att-leroy", "ticket-leroy-merlin-28-12.jpg"), ("att-fees", "facture-qonto-decembre-2026.pdf"),
                     ("att-raja", "facture-raja-FA2027-0012.pdf"), ("att-poste", "la-poste-02-01.pdf") })
            Files[id] = (name, name.EndsWith(".jpg") ? "image/jpeg" : "application/pdf", Encoding.UTF8.GetBytes("%PDF-1.7 " + name));
    }

    /// <summary>Maison Corbel in Lyon, registered for VAT, with its fees category and the records its Qonto lines match.</summary>
    public static CompanyData Corbel(CompanyData? data = null)
    {
        data ??= new CompanyData();
        data.Settings.Company.Name = "Maison Corbel";
        data.Settings.Company.Country = "France";
        data.Settings.Company.City = "Lyon";
        data.Settings.Localization.Currency = "EUR";
        data.Settings.Company.SalesTaxRegistrations.Add(new TaxRegistration { Id = "reg-fr", Country = "FR", AgencyId = "fr-dgfip", IsHome = true });
        data.Categories.Add(new Category { Id = "CAT-bank-fees", Name = "Bank fees", Type = CategoryType.Expense });
        data.Expenses.Add(new Expense
        {
            Id = "PUR-2027-00004", Date = new DateTime(2027, 1, 2), Description = "La Poste, parcels to customers", Quantity = 1, UnitPrice = 27.60m,
            Amount = 27.60m, Total = 27.60m, OriginalCurrency = "EUR"
        });
        data.Expenses.Add(new Expense
        {
            Id = "PUR-2027-00005", Date = new DateTime(2027, 1, 4), Description = "URSSAF contributions, quarter 4", Quantity = 1, UnitPrice = 412.00m,
            Amount = 412.00m, Total = 412.00m, OriginalCurrency = "EUR"
        });
        data.Revenues.Add(new Revenue
        {
            Id = "SAL-2027-00004", Date = new DateTime(2027, 1, 2), Description = "Card sales, 31 December", Quantity = 1, UnitPrice = 804.15m,
            Amount = 804.15m, Subtotal = 804.15m, Total = 804.15m, OriginalCurrency = "EUR"
        });

        data.Settings.Integrations.Qonto = new BankFeedSettings
        {
            Connected = true,
            ConnectionToken = "fc_" + new string('a', 48),
            ImportFrom = new DateTime(2026, 9, 1),
            FeesCategoryId = "CAT-bank-fees",
            ConversionsAsTransfers = false,
            AttachReceipts = true,
            UseBankVat = true
        };
        return data;
    }
}
