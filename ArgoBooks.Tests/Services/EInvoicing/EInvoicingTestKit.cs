using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Checks;
using ArgoBooks.Core.EInvoicing.Incoming;
using ArgoBooks.Core.EInvoicing.Issuing;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Routes;
using ArgoBooks.Core.EInvoicing.Settings;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Transactions;
using Xunit;

namespace ArgoBooks.Tests.Services.EInvoicing;

/// <summary>Tests that change the e-invoicing release switches, country modules or issuing clock run one at a time, because every test reads them.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public class EInvoicingStaticsCollection
{
    public const string Name = "EInvoicingStatics";
}

/// <summary>A clock a test moves by hand.</summary>
internal sealed class ManualClock(DateTimeOffset now) : TimeProvider
{
    public DateTimeOffset Now { get; set; } = now;

    public override DateTimeOffset GetUtcNow() => Now;

    public void Advance(TimeSpan by) => Now += by;
}

/// <summary>Puts stand-in country modules, release switches and a manual clock in place for one test, and puts back what was there when disposed.</summary>
internal sealed class EInvoicingScope : IDisposable
{
    private readonly Dictionary<EInvoiceCountry, bool> _released = EInvoiceCountries.All.ToDictionary(c => c, EInvoicingRelease.IsOn);
    private readonly List<EInvoiceCountry> _overridden = [];
    private readonly TimeProvider _issuerClock = EInvoiceIssuer.Clock;

    public ManualClock Clock { get; } = new(new DateTimeOffset(2027, 3, 10, 9, 0, 0, TimeSpan.Zero));

    public EInvoicingScope() => EInvoiceIssuer.Clock = Clock;

    /// <summary>Switches the country on and gives it a stand-in module.</summary>
    public FakeModule Use(EInvoiceCountry country, FakeModule? module = null)
    {
        EInvoicingRelease.Set(country, true);
        module ??= new FakeModule(country);
        EInvoiceModules.Override(country, module);
        _overridden.Add(country);
        return module;
    }

    public void Dispose()
    {
        foreach (var (country, on) in _released)
            EInvoicingRelease.Set(country, on);
        foreach (var country in _overridden)
            EInvoiceModules.Override(country, null);
        EInvoiceIssuer.Clock = _issuerClock;
    }
}

/// <summary>A country module that writes a small file, finds the problems a test gives it and sends through a <see cref="FakeRoute"/>.</summary>
internal class FakeModule(EInvoiceCountry country) : IEInvoiceCountryModule, IEInvoiceCoreProfile
{
    public EInvoiceCountry Country => country;

    public List<EInvoiceProblem> Problems { get; } = [];

    /// <summary>The rule set the core checks run, none by default so a test's problems are the only ones.</summary>
    public EInvoiceProfile? Profile { get; set; }

    public EInvoiceProfile? CoreProfile(CompanyData data, EInvoiceDocument document) => Profile;

    public FakeRoute Route { get; } = new();

    public List<EInvoiceDocument> Written { get; } = [];

    public void Prepare(CompanyData data, EInvoiceDocument document)
    {
    }

    public EInvoiceFormat FormatFor(CompanyData data, EInvoiceDocument document) => EInvoiceFormat.UblPeppol;

    public IReadOnlyList<EInvoiceProblem> Check(CompanyData data, EInvoiceDocument document) => Problems;

    public EInvoiceFile Write(CompanyData data, EInvoiceDocument document, EInvoiceRecord record)
    {
        Written.Add(document);
        return new EInvoiceFile
        {
            Content = System.Text.Encoding.UTF8.GetBytes($"<Invoice number=\"{document.Number}\" type=\"{document.TypeCode}\" file=\"{record.FileCount}\"/>"),
            FileName = $"{document.Number.Replace('/', '-')}.xml",
            Format = EInvoiceFormat.UblPeppol
        };
    }

    public IEInvoiceRoute? CreateRoute(EInvoiceRouteContext context) => Route;
}

/// <summary>A module whose printed document carries the tax system's answer, as Croatia's consumer receipts do.</summary>
internal sealed class AnsweringModule(EInvoiceCountry country) : FakeModule(country), IEInvoiceAnswersBeforePrinting
{
    public bool NeedsAnswerBeforePrinting(CompanyData data, EInvoiceDocument document) => true;
}

/// <summary>A route that answers each call the way a test says and keeps what it was asked.</summary>
internal sealed class FakeRoute : IEInvoiceRoute
{
    public Func<EInvoiceSubmission, CancellationToken, Task<EInvoiceRouteResult>> OnSend { get; set; } =
        (_, _) => Task.FromResult(new EInvoiceRouteResult { Status = EInvoiceStatus.Accepted, Ids = new EInvoiceIdentifiers { KsefNumber = "KSEF-1" } });

    public Func<EInvoiceSubmission, EInvoiceRouteResult> OnPoll { get; set; } =
        _ => new EInvoiceRouteResult { Status = EInvoiceStatus.Accepted };

    public List<IncomingEInvoice> Incoming { get; } = [];

    public List<EInvoiceSubmission> Sent { get; } = [];
    public List<EInvoiceSubmission> Polled { get; } = [];
    public List<string> FollowUps { get; } = [];
    public List<DateTime> FetchedSince { get; } = [];

    public Task<EInvoiceConnectionResult> TestConnectionAsync(CancellationToken cancellationToken) =>
        Task.FromResult(new EInvoiceConnectionResult { Ok = true });

    public Task<EInvoiceRouteResult> SendAsync(EInvoiceSubmission submission, CancellationToken cancellationToken)
    {
        Sent.Add(submission);
        return OnSend(submission, cancellationToken);
    }

    public Task<EInvoiceRouteResult> PollAsync(EInvoiceSubmission submission, CancellationToken cancellationToken)
    {
        Polled.Add(submission);
        return Task.FromResult(OnPoll(submission));
    }

    public Task<IReadOnlyList<IncomingEInvoice>> FetchIncomingAsync(DateTime since, CancellationToken cancellationToken)
    {
        FetchedSince.Add(since);
        return Task.FromResult<IReadOnlyList<IncomingEInvoice>>([.. Incoming]);
    }

    public Task<EInvoiceRouteResult> FollowUpAsync(EInvoiceSubmission submission, string followUp, CancellationToken cancellationToken)
    {
        FollowUps.Add(followUp);
        return Task.FromResult(new EInvoiceRouteResult { Status = submission.Record.Status, HistoryText = "Income classified" });
    }
}

internal static class EInvoicingKit
{
    public static readonly DateTime IssueDay = new(2027, 3, 10);

    /// <summary>A company in <paramref name="country"/> with e-invoicing turned on for <paramref name="eCountry"/>.</summary>
    public static CompanyData Company(string country, EInvoiceCountry eCountry, DateTime? start = null, EInvoiceRouteChoice? route = null)
    {
        var data = new CompanyData();
        data.Settings.Company.Country = country;
        var settings = (data.Settings.EInvoicing ??= new EInvoicingSettings()).Ensure(eCountry);
        settings.Enabled = true;
        settings.StartDate = start;
        if (route != null)
            settings.Route = route.Value;
        data.Customers.Add(new Customer { Id = "CUS-1", Name = "Kowalski Sp. z o.o.", Email = "faktury@kowalski.test" });
        return data;
    }

    /// <summary>A company with no e-invoicing, as every company outside the eight countries is.</summary>
    public static CompanyData Plain(string country)
    {
        var data = new CompanyData();
        data.Settings.Company.Country = country;
        data.Customers.Add(new Customer { Id = "CUS-1", Name = "Maple Leaf Supplies", Email = "billing@maple.test" });
        return data;
    }

    /// <summary>An invoice about to be issued, numbered the way a draft is before e-invoicing gives it its number.</summary>
    public static Invoice Invoice(CompanyData data, DateTime? issueDate = null, decimal unitPrice = 100m, decimal quantity = 2m, string id = "INV-2027-00001")
    {
        var invoice = new Invoice
        {
            Id = id,
            InvoiceNumber = "#" + id,
            CustomerId = "CUS-1",
            IssueDate = issueDate ?? IssueDay,
            DueDate = (issueDate ?? IssueDay).AddDays(14),
            TaxRate = 23m,
            OriginalCurrency = "EUR",
            Status = InvoiceStatus.Draft,
            LineItems = [new LineItem { Description = "Consulting", Quantity = quantity, UnitPrice = unitPrice }]
        };
        invoice.Subtotal = quantity * unitPrice;
        invoice.TaxAmount = Math.Round(invoice.Subtotal * 0.23m, 2);
        invoice.Total = invoice.Subtotal + invoice.TaxAmount;
        invoice.Balance = invoice.Total;
        return invoice;
    }

    /// <summary>Issues the invoice through e-invoicing, adds it to the books as sent and completes the issue.</summary>
    public static EInvoiceIssue Issue(CompanyData data, Invoice invoice)
    {
        var issue = EInvoiceIssuer.Begin(data, invoice) ?? throw new InvalidOperationException("E-invoicing did not apply.");
        Assert.False(issue.Stopped);
        invoice.Status = InvoiceStatus.Sent;
        if (!data.Invoices.Contains(invoice))
            data.Invoices.Add(invoice);
        issue.Complete();
        return issue;
    }

    public static EInvoiceProblem Problem(string code = "BR-CO-10") => new()
    {
        Source = EInvoiceProblemSource.Check,
        Code = code,
        Meaning = "The line totals don't add up to the invoice total.",
        WhatToDo = ["Check each line's quantity and price."]
    };
}
