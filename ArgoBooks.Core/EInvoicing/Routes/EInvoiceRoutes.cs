using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.Incoming;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Outbox;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Settings;

namespace ArgoBooks.Core.EInvoicing.Routes;

/// <summary>A written e-invoice file.</summary>
public sealed class EInvoiceFile
{
    public byte[] Content { get; init; } = [];
    public string FileName { get; init; } = string.Empty;
    public EInvoiceFormat Format { get; init; }
    public string MediaType { get; init; } = "application/xml";
}

/// <summary>What a route needs to reach its tax system: the company, its settings and secrets, an HTTP client and a clock.</summary>
public sealed class EInvoiceRouteContext
{
    public required CompanyData Company { get; init; }
    public required EInvoiceCountry Country { get; init; }
    public required EInvoiceCountrySettings Settings { get; init; }
    public required EInvoiceCredentials Credentials { get; init; }
    public required HttpClient Http { get; init; }
    public TimeProvider Clock { get; init; } = TimeProvider.System;

    /// <summary>The HTTP client routes share unless a test hands in its own.</summary>
    public static HttpClient SharedHttp { get; internal set; } = new() { Timeout = TimeSpan.FromSeconds(60) };

    public static EInvoiceRouteContext For(CompanyData data, EInvoiceCountry country, HttpClient? http = null, TimeProvider? clock = null)
    {
        var settings = data.Settings.EInvoicing ??= new EInvoicingSettings();
        return new EInvoiceRouteContext
        {
            Company = data,
            Country = country,
            Settings = settings.Ensure(country),
            Credentials = settings.Credentials,
            Http = http ?? SharedHttp,
            Clock = clock ?? TimeProvider.System
        };
    }
}

/// <summary>One document handed to a route.</summary>
public sealed class EInvoiceSubmission
{
    public required EInvoiceDocumentKind Kind { get; init; }
    public required string DocumentId { get; init; }
    public required EInvoiceRecord Record { get; init; }
    public required EInvoiceDocument Document { get; init; }
    public required EInvoiceFile File { get; init; }
}

/// <summary>A route's answer to a send, poll or follow-up.</summary>
public sealed class EInvoiceRouteResult
{
    public EInvoiceStatus Status { get; init; }

    /// <summary>True when nothing final happened and the outbox should try again later, such as on a timeout or an outage.</summary>
    public bool TryAgain { get; init; }

    /// <summary>When a document is still Sending, or a follow-up keeps watching it, how long before asking again.</summary>
    public TimeSpan? CheckAgainAfter { get; init; }

    /// <summary>A plain-English history line, translated when shown.</summary>
    public string? HistoryText { get; init; }

    /// <summary>Identifiers to copy onto the record; only the ones set are copied.</summary>
    public EInvoiceIdentifiers? Ids { get; init; }

    public List<EInvoiceReceipt> Receipts { get; init; } = [];
    public List<EInvoiceProblem> Problems { get; init; } = [];

    /// <summary>The technical error behind a TryAgain, for the log.</summary>
    public string? Error { get; init; }

    /// <summary>Steps the country needs next, such as Greece's income-classification after a MARK, which the outbox queues as follow-ups.</summary>
    public List<string> FollowUps { get; init; } = [];

    public static EInvoiceRouteResult Retry(string error) => new() { Status = EInvoiceStatus.WaitingToSend, TryAgain = true, Error = error };
}

/// <summary>What Test connection found.</summary>
public sealed class EInvoiceConnectionResult
{
    public bool Ok { get; init; }

    /// <summary>A plain-English line for the status panel, translated when shown.</summary>
    public string Summary { get; init; } = string.Empty;

    public EInvoiceEnvironment? Environment { get; init; }

    /// <summary>When the token or certificate stops working.</summary>
    public DateTime? ValidUntil { get; init; }

    /// <summary>The provider plan the account is on.</summary>
    public string? PlanName { get; init; }
}

/// <summary>Talks to one country's tax system or provider. Every call is made with the business's own credentials.</summary>
public interface IEInvoiceRoute
{
    Task<EInvoiceConnectionResult> TestConnectionAsync(CancellationToken cancellationToken);

    Task<EInvoiceRouteResult> SendAsync(EInvoiceSubmission submission, CancellationToken cancellationToken);

    /// <summary>Asks for the answer to a document that is Sending.</summary>
    Task<EInvoiceRouteResult> PollAsync(EInvoiceSubmission submission, CancellationToken cancellationToken);

    /// <summary>Supplier invoices received since the given time, where the system offers them.</summary>
    Task<IReadOnlyList<IncomingEInvoice>> FetchIncomingAsync(DateTime since, CancellationToken cancellationToken);

    /// <summary>A step the country needs after acceptance, such as Greece's income classification. Most routes have none.</summary>
    Task<EInvoiceRouteResult> FollowUpAsync(EInvoiceSubmission submission, string followUp, CancellationToken cancellationToken) =>
        Task.FromResult(new EInvoiceRouteResult { Status = submission.Record.Status });
}

/// <summary>A route with work of its own on every outbox pass, such as France's status feed, Encaissées and e-reporting.</summary>
public interface IEInvoiceBackgroundWork
{
    /// <summary>Does what is due; <paramref name="now"/> does the hourly part whatever the hour, as Check now asks.</summary>
    Task RunAsync(EInvoiceOutboxPass pass, bool now, CancellationToken cancellationToken);
}

/// <summary>A route that tells the tax system the business refuses a supplier's invoice, as Croatia and Greece let it.</summary>
public interface IEInvoiceRejectsIncoming
{
    Task<EInvoiceConnectionResult> RejectIncomingAsync(IncomingEInvoice item, string reason, CancellationToken cancellationToken);
}

/// <summary>A business's details as its tax system holds them, found from its tax number.</summary>
public sealed class EInvoiceCustomerFound
{
    public string Name { get; init; } = string.Empty;
    public string? TaxNumber { get; init; }
    public string? VatNumber { get; init; }
    public string? Street { get; init; }
    public string? City { get; init; }
    public string? PostalCode { get; init; }

    /// <summary>The region code, such as a Romanian county (RO-B).</summary>
    public string? Subdivision { get; init; }

    public string? CountryCode { get; init; }

    /// <summary>Whether the tax system says the business is registered for VAT.</summary>
    public bool? VatRegistered { get; init; }
}

/// <summary>A country whose tax system fills a customer's details from its tax number, such as NAV's queryTaxpayer or ANAF's CUI lookup.</summary>
public interface IEInvoiceCustomerLookup
{
    Task<EInvoiceCustomerFound?> LookUpCustomerAsync(EInvoiceRouteContext context, string taxNumber, CancellationToken cancellationToken);
}

/// <summary>One country's rules and formats: which file it writes, what it checks, and the route that sends it.</summary>
public interface IEInvoiceCountryModule
{
    EInvoiceCountry Country { get; }

    /// <summary>Adds what only this country carries to a document the shared builder made.</summary>
    void Prepare(CompanyData data, EInvoiceDocument document);

    EInvoiceFormat FormatFor(CompanyData data, EInvoiceDocument document);

    /// <summary>The country's own rules on top of EN 16931's, run before anything is saved or sent.</summary>
    IReadOnlyList<EInvoiceProblem> Check(CompanyData data, EInvoiceDocument document);

    EInvoiceFile Write(CompanyData data, EInvoiceDocument document, EInvoiceRecord record);

    /// <summary>The route that sends files, or null when the company saves files to upload itself.</summary>
    IEInvoiceRoute? CreateRoute(EInvoiceRouteContext context);
}

/// <summary>Reads one e-invoice format back into the shared model.</summary>
public interface IEInvoiceReader
{
    EInvoiceSourceFormat Format { get; }

    bool CanRead(byte[] content, string? fileName);

    EInvoiceDocument Read(byte[] content);
}

/// <summary>A reader whose files can hold several invoices, as an Italian batch file does.</summary>
public interface IEInvoiceBatchReader : IEInvoiceReader
{
    IReadOnlyList<EInvoiceDocument> ReadAll(byte[] content);
}

/// <summary>Every country module and reader. Each country registers itself in its own file through a partial method.</summary>
public static partial class EInvoiceModules
{
    private static readonly Lazy<(Dictionary<EInvoiceCountry, IEInvoiceCountryModule> Modules, List<IEInvoiceReader> Readers)> Registry = new(Build);
    private static readonly Dictionary<EInvoiceCountry, IEInvoiceCountryModule> Overrides = [];

    public static IEInvoiceCountryModule? For(EInvoiceCountry country) =>
        Overrides.TryGetValue(country, out var replaced) ? replaced : Registry.Value.Modules.GetValueOrDefault(country);

    public static IReadOnlyList<IEInvoiceReader> Readers => Registry.Value.Readers;

    /// <summary>Reads any supported e-invoice file, or returns null when no reader knows it.</summary>
    public static EInvoiceDocument? TryRead(byte[] content, string? fileName)
    {
        foreach (var reader in Readers)
        {
            if (reader.CanRead(content, fileName))
                return reader.Read(content);
        }

        return null;
    }

    /// <summary>Every invoice in a supported e-invoice file, in the file's order, or none when no reader knows it.</summary>
    public static IReadOnlyList<EInvoiceDocument> TryReadAll(byte[] content, string? fileName)
    {
        foreach (var reader in Readers)
        {
            if (reader.CanRead(content, fileName))
                return reader is IEInvoiceBatchReader batch ? batch.ReadAll(content) : [reader.Read(content)];
        }

        return [];
    }

    /// <summary>Puts a stand-in module in place for a test; null restores the real one.</summary>
    internal static void Override(EInvoiceCountry country, IEInvoiceCountryModule? module)
    {
        if (module == null)
            Overrides.Remove(country);
        else
            Overrides[country] = module;
    }

    private static (Dictionary<EInvoiceCountry, IEInvoiceCountryModule>, List<IEInvoiceReader>) Build()
    {
        var modules = new List<IEInvoiceCountryModule>();
        var readers = new List<IEInvoiceReader>();
        RegisterCore(modules, readers);
        RegisterPoland(modules, readers);
        RegisterHungary(modules, readers);
        RegisterItaly(modules, readers);
        RegisterGreece(modules, readers);
        RegisterRomania(modules, readers);
        RegisterCroatia(modules, readers);
        RegisterSlovakia(modules, readers);
        RegisterGermany(modules, readers);
        RegisterMexico(modules, readers);
        RegisterColombia(modules, readers);
        RegisterFrance(modules, readers);
        RegisterPeru(modules, readers);
        RegisterChile(modules, readers);
        RegisterSpain(modules, readers);
        RegisterSingapore(modules, readers);
        RegisterBrazil(modules, readers);
        RegisterPakistan(modules, readers);
        RegisterSaudiArabia(modules, readers);
        RegisterUae(modules, readers);
        return (modules.ToDictionary(m => m.Country), readers);
    }

    static partial void RegisterCore(List<IEInvoiceCountryModule> modules, List<IEInvoiceReader> readers);
    static partial void RegisterPoland(List<IEInvoiceCountryModule> modules, List<IEInvoiceReader> readers);
    static partial void RegisterHungary(List<IEInvoiceCountryModule> modules, List<IEInvoiceReader> readers);
    static partial void RegisterItaly(List<IEInvoiceCountryModule> modules, List<IEInvoiceReader> readers);
    static partial void RegisterGreece(List<IEInvoiceCountryModule> modules, List<IEInvoiceReader> readers);
    static partial void RegisterRomania(List<IEInvoiceCountryModule> modules, List<IEInvoiceReader> readers);
    static partial void RegisterCroatia(List<IEInvoiceCountryModule> modules, List<IEInvoiceReader> readers);
    static partial void RegisterSlovakia(List<IEInvoiceCountryModule> modules, List<IEInvoiceReader> readers);
    static partial void RegisterGermany(List<IEInvoiceCountryModule> modules, List<IEInvoiceReader> readers);
    static partial void RegisterMexico(List<IEInvoiceCountryModule> modules, List<IEInvoiceReader> readers);
    static partial void RegisterColombia(List<IEInvoiceCountryModule> modules, List<IEInvoiceReader> readers);
    static partial void RegisterFrance(List<IEInvoiceCountryModule> modules, List<IEInvoiceReader> readers);
    static partial void RegisterPeru(List<IEInvoiceCountryModule> modules, List<IEInvoiceReader> readers);
    static partial void RegisterChile(List<IEInvoiceCountryModule> modules, List<IEInvoiceReader> readers);
    static partial void RegisterSpain(List<IEInvoiceCountryModule> modules, List<IEInvoiceReader> readers);
    static partial void RegisterSingapore(List<IEInvoiceCountryModule> modules, List<IEInvoiceReader> readers);
    static partial void RegisterBrazil(List<IEInvoiceCountryModule> modules, List<IEInvoiceReader> readers);
    static partial void RegisterPakistan(List<IEInvoiceCountryModule> modules, List<IEInvoiceReader> readers);
    static partial void RegisterSaudiArabia(List<IEInvoiceCountryModule> modules, List<IEInvoiceReader> readers);
    static partial void RegisterUae(List<IEInvoiceCountryModule> modules, List<IEInvoiceReader> readers);
}
