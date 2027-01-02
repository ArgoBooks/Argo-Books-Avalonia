using System.Xml.Linq;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.Incoming;
using ArgoBooks.Core.EInvoicing.Issuing;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Routes;
using ArgoBooks.Core.EInvoicing.Syntax;

namespace ArgoBooks.Core.EInvoicing.Nav;

/// <summary>What a technical annulment request or check found.</summary>
public sealed record NavAnnulmentResult(bool Ok, string? Status, string Summary, IReadOnlyList<EInvoiceProblem> Problems);

/// <summary>Reports invoices to NAV's Online Számla directly: tokenExchange, manageInvoice, then queryTransactionStatus until DONE or ABORTED.</summary>
public sealed class NavRoute(EInvoiceRouteContext context) : IEInvoiceRoute
{
    /// <summary>How long NAV's lost-transaction procedure (specification 1.9.2) waits before looking for an unanswered submission.</summary>
    public static readonly TimeSpan LostAnswerWait = TimeSpan.FromMinutes(5);

    public static readonly TimeSpan PollEvery = TimeSpan.FromSeconds(30);

    // History and status lines are constants because the details window translates them when it shows them.
    public const string MissingDetails = "Enter the technical user's login, password, signing key and exchange key, and your tax number, to report invoices to NAV";
    public const string Connected = "Connected to NAV Online Számla";
    public const string CouldNotReachNav = "Couldn't reach NAV, trying again soon";
    public const string NavDown = "NAV is down for maintenance, trying again soon";
    public const string LoginRefused = "NAV refused the technical user, check it in Settings";
    public const string WaitingForOriginal = "Waiting for NAV to accept the original invoice first";
    public const string CheckingLost = "Checking whether NAV received the invoice";
    public const string AcceptedWithWarnings = "Accepted by NAV with warnings";
    public const string AnnulmentAsked = "Technical annulment asked for: a primary user approves it in the Online Számla web app";
    public const string AnnulmentPending = "The technical annulment is waiting for a primary user's approval";
    public const string AnnulmentDone = "Technical annulment approved: fix the invoice data and send it again";
    public const string AnnulmentRefused = "The technical annulment was turned down";
    public const string AnnulmentNotPossible = "Only a report NAV has accepted can be annulled";
    public const string AnnulledMeaning = "The report was withdrawn by technical annulment, so NAV no longer holds this invoice's data.";
    public const string AnnulledStep = "Fix the invoice's data and send it again.";
    public const string NotFound = "NAV has no taxpayer with this tax number";

    private EInvoiceEnvironment Environment => context.Settings.Environment;

    private DateTime Now => context.Clock.GetUtcNow().UtcDateTime;

    private NavCredentials Credentials => HungaryModule.Credentials(context.Company, context.Settings, context.Credentials);

    private NavClient Client() => new(context.Http, Credentials, Environment, context.Clock);

    /// <summary>The route for a company's own settings, as the settings page and the customer window call it.</summary>
    public static NavRoute For(CompanyData data, HttpClient? http = null, TimeProvider? clock = null) =>
        new(EInvoiceRouteContext.For(data, EInvoiceCountry.Hungary, http, clock));

    public async Task<EInvoiceConnectionResult> TestConnectionAsync(CancellationToken cancellationToken)
    {
        if (!Credentials.IsComplete)
            return new EInvoiceConnectionResult { Ok = false, Summary = MissingDetails, Environment = Environment };
        try
        {
            var token = await Client().TokenExchangeAsync(cancellationToken);
            return new EInvoiceConnectionResult { Ok = true, Summary = Connected, Environment = Environment, ValidUntil = token.ValidTo };
        }
        catch (NavException ex)
        {
            return new EInvoiceConnectionResult { Ok = false, Summary = NavMessages.For(ex.Code).Meaning, Environment = Environment };
        }
        catch (Exception ex) when (Unreachable(ex, cancellationToken))
        {
            return new EInvoiceConnectionResult { Ok = false, Summary = CouldNotReachNav, Environment = Environment };
        }
    }

    public async Task<EInvoiceRouteResult> SendAsync(EInvoiceSubmission submission, CancellationToken cancellationToken)
    {
        if (!Credentials.IsComplete)
            return new EInvoiceRouteResult { Status = EInvoiceStatus.WaitingToSend, TryAgain = true, HistoryText = MissingDetails, Error = MissingDetails };

        var record = submission.Record;
        var document = submission.Document;
        var hu = document.Country.Hungary ?? new EInvoiceHungaryData();
        if (hu.Operation != "CREATE" && !hu.ModifyWithoutMaster && OriginalRecord(document) is { Status: not EInvoiceStatus.Accepted })
            return new EInvoiceRouteResult { Status = EInvoiceStatus.WaitingToSend, TryAgain = true, HistoryText = WaitingForOriginal, Error = WaitingForOriginal };

        var client = Client();
        try
        {
            if (record.Ids.NavSubmittedAt is { } submitted)
            {
                if (Now - submitted < LostAnswerWait)
                    return new EInvoiceRouteResult { Status = EInvoiceStatus.WaitingToSend, TryAgain = true, HistoryText = CheckingLost, Error = CheckingLost };
                var found = await FindLostAsync(client, record, document.Number, submitted, cancellationToken);
                record.Ids.NavSubmittedAt = null;
                if (found != null)
                    return Sent(found, record.Ids.NavRequestId);
            }

            var token = await client.TokenExchangeAsync(cancellationToken);
            record.Ids.NavSubmittedAt = Now;
            try
            {
                var transactionId = await client.ManageInvoiceAsync(token.Token, [(hu.Operation, submission.File.Content)], cancellationToken);
                record.Ids.NavSubmittedAt = null;
                return Sent(transactionId, client.LastRequestId);
            }
            catch (NavException ex) when (ex.Answered)
            {
                record.Ids.NavSubmittedAt = null;
                throw;
            }
            finally
            {
                record.Ids.NavRequestId = client.LastRequestId;
            }
        }
        catch (NavException ex)
        {
            return Failed(ex, record, rejectOnError: true);
        }
        catch (Exception ex) when (Unreachable(ex, cancellationToken))
        {
            return new EInvoiceRouteResult { Status = EInvoiceStatus.WaitingToSend, TryAgain = true, HistoryText = CouldNotReachNav, Error = ex.Message };
        }
    }

    public async Task<EInvoiceRouteResult> PollAsync(EInvoiceSubmission submission, CancellationToken cancellationToken)
    {
        var record = submission.Record;
        if (record.Ids.NavTransactionId is not { } transactionId || record.Ids.NavSubmittedAt != null)
            return await SendAsync(submission, cancellationToken);
        if (!Credentials.IsComplete)
            return new EInvoiceRouteResult { Status = EInvoiceStatus.Sending, TryAgain = true, HistoryText = MissingDetails, Error = MissingDetails };

        try
        {
            var status = await Client().QueryTransactionStatusAsync(transactionId, false, cancellationToken);
            var result = status.Results.FirstOrDefault(r => r.Index == 1) ?? status.Results.FirstOrDefault();
            if (result == null || result.Status is "RECEIVED" or "PROCESSING" or "SAVED")
                return new EInvoiceRouteResult { Status = EInvoiceStatus.Sending, CheckAgainAfter = PollEvery };

            var receipt = new EInvoiceReceipt
            {
                At = Now, Kind = "queryTransactionStatus", FileName = $"NAV_{transactionId}.xml", Content = status.Response, Summary = result.Status
            };
            if (result.Status == "DONE")
            {
                var warnings = result.Technical.Concat(result.Business).Where(v => v.IsWarning)
                    .Select(v => NavMessages.Problem(v.Code ?? "WARN", v.Message, warning: true, v.Line)).ToList();
                return new EInvoiceRouteResult
                {
                    Status = EInvoiceStatus.Accepted, Receipts = [receipt], Problems = warnings, HistoryText = warnings.Count > 0 ? AcceptedWithWarnings : null
                };
            }

            var problems = result.Technical.Concat(result.Business)
                .Select(v => NavMessages.Problem(v.Code ?? v.Result, v.Message, v.IsWarning, v.Line)).ToList();
            if (problems.Count == 0)
                problems.Add(NavMessages.Problem("ABORTED", null));
            return new EInvoiceRouteResult { Status = EInvoiceStatus.Rejected, Receipts = [receipt], Problems = problems };
        }
        catch (NavException ex)
        {
            return Failed(ex, record, rejectOnError: false);
        }
        catch (Exception ex) when (Unreachable(ex, cancellationToken))
        {
            return new EInvoiceRouteResult { Status = EInvoiceStatus.Sending, TryAgain = true, HistoryText = CouldNotReachNav, Error = ex.Message };
        }
    }

    /// <summary>Supplier invoices that carry the business's tax number, by when NAV took them in, read with queryInvoiceData.</summary>
    public async Task<IReadOnlyList<IncomingEInvoice>> FetchIncomingAsync(DateTime since, CancellationToken cancellationToken)
    {
        if (!Credentials.IsComplete)
            return [];

        var client = Client();
        var now = Now;
        var from = since.ToUniversalTime().AddMinutes(-10);
        if (from < now.AddDays(-366))
            from = now.AddDays(-366);

        var reader = new NavInvoiceDataReader();
        var fetched = new List<IncomingEInvoice>();
        while (from < now)
        {
            var to = from.AddDays(35) < now ? from.AddDays(35) : now;
            for (var page = 1; page <= 100; page++)
            {
                var digest = await client.QueryInvoiceDigestAsync("INBOUND", from, to, page, cancellationToken);
                foreach (var item in digest.Items)
                {
                    var bytes = await client.QueryInvoiceDataAsync(item.Number, "INBOUND", item.SupplierTaxNumber, item.BatchIndex, cancellationToken);
                    if (bytes != null)
                        fetched.Add(Incoming(reader, item, bytes, now));
                }
                if (page >= digest.AvailablePage)
                    break;
            }
            from = to;
        }
        return fetched;
    }

    private static IncomingEInvoice Incoming(NavInvoiceDataReader reader, NavDigest item, byte[] bytes, DateTime now)
    {
        EInvoiceDocument? document = null;
        try
        {
            document = reader.Read(bytes);
        }
        catch (Exception ex) when (ex is FormatException or System.Xml.XmlException)
        {
            // A report Argo cannot read still arrives, marked for the business to look at.
        }

        return new IncomingEInvoice
        {
            Country = EInvoiceCountry.Hungary,
            Source = IncomingEInvoiceSource.TaxSystem,
            ReceivedAt = now,
            SupplierName = item.SupplierName,
            SupplierTaxId = item.SupplierTaxNumber,
            Number = item.Number,
            IssueDate = item.IssueDate?.ToDateTime(TimeOnly.MinValue),
            DueDate = (document?.DueDate ?? item.PaymentDate)?.ToDateTime(TimeOnly.MinValue),
            Total = document?.Totals.TaxInclusive ?? (item.Net ?? 0m) + (item.Vat ?? 0m),
            Currency = item.Currency ?? document?.Currency ?? "HUF",
            SystemId = $"{item.SupplierTaxNumber}/{item.Number}",
            Format = EInvoiceSourceFormat.NavInvoiceData,
            FileName = HungaryModule.FileName(item.Number),
            File = bytes,
            Status = document == null ? IncomingEInvoiceStatus.NeedsALook : IncomingEInvoiceStatus.New
        };
    }

    /// <summary>What NAV knows about a Hungarian tax number, to fill in a customer's name, tax number and address.</summary>
    public async Task<NavTaxpayer?> LookUpTaxpayerAsync(string taxNumber, CancellationToken cancellationToken)
    {
        if (NavTaxNumber.Parse(taxNumber) is not { } number || !Credentials.IsComplete)
            return null;
        return await Client().QueryTaxpayerAsync(number.TaxpayerId, cancellationToken);
    }

    /// <summary>Asks NAV to withdraw an accepted report that was technically wrong. A primary user approves it in the web app.</summary>
    public async Task<NavAnnulmentResult> RequestAnnulmentAsync(EInvoiceRecord record, string invoiceNumber, string code, string reason, CancellationToken cancellationToken)
    {
        if (record is not { Country: EInvoiceCountry.Hungary, Status: EInvoiceStatus.Accepted })
            return new NavAnnulmentResult(false, null, AnnulmentNotPossible, []);
        if (!Credentials.IsComplete)
            return new NavAnnulmentResult(false, null, MissingDetails, []);

        var annulment = new XDocument(new XDeclaration("1.0", "UTF-8", null),
            new XElement(NavXml.AnnulNs + "InvoiceAnnulment",
                new XElement(NavXml.AnnulNs + "annulmentReference", invoiceNumber),
                new XElement(NavXml.AnnulNs + "annulmentTimestamp", NavClient.Stamp(Now)),
                new XElement(NavXml.AnnulNs + "annulmentCode", code),
                new XElement(NavXml.AnnulNs + "annulmentReason", NavXml.Cut(reason, 1024) ?? code)));
        var client = Client();
        try
        {
            var token = await client.TokenExchangeAsync(cancellationToken);
            var transactionId = await client.ManageAnnulmentAsync(token.Token, [EInvoiceXml.Save(annulment)], cancellationToken);
            record.Ids.NavAnnulmentTransactionId = transactionId;
            record.Ids.NavAnnulmentStatus = null;
            record.Log(Now, AnnulmentAsked, EInvoiceHistoryState.Waiting);
            return new NavAnnulmentResult(true, null, AnnulmentAsked, []);
        }
        catch (NavException ex)
        {
            return new NavAnnulmentResult(false, null, NavMessages.For(ex.Code).Meaning, [NavMessages.Problem(ex.Code, ex.NavMessage)]);
        }
        catch (Exception ex) when (Unreachable(ex, cancellationToken))
        {
            return new NavAnnulmentResult(false, null, CouldNotReachNav, []);
        }
    }

    /// <summary>Checks an annulment asked for earlier; once approved, the document goes back to needing a fix and a fresh report.</summary>
    public async Task<NavAnnulmentResult> CheckAnnulmentAsync(EInvoiceRecord record, DateTime issuedOn, CancellationToken cancellationToken)
    {
        if (record.Ids.NavAnnulmentTransactionId is not { } transactionId)
            return new NavAnnulmentResult(false, null, AnnulmentNotPossible, []);
        try
        {
            var status = await Client().QueryTransactionStatusAsync(transactionId, false, cancellationToken);
            var result = status.Results.FirstOrDefault();
            var now = Now;
            if (result?.Status == "ABORTED")
            {
                var problems = result.Technical.Concat(result.Business).Select(v => NavMessages.Problem(v.Code ?? v.Result, v.Message, v.IsWarning)).ToList();
                record.Ids.NavAnnulmentTransactionId = null;
                record.Log(now, AnnulmentRefused, EInvoiceHistoryState.Failed);
                return new NavAnnulmentResult(false, "ABORTED", AnnulmentRefused, problems);
            }

            var verification = status.AnnulmentStatus;
            if (verification == record.Ids.NavAnnulmentStatus || verification is null or "VERIFICATION_PENDING" or "NOT_VERIFIABLE")
            {
                record.Ids.NavAnnulmentStatus = verification ?? record.Ids.NavAnnulmentStatus;
                return new NavAnnulmentResult(true, verification, AnnulmentPending, []);
            }

            record.Ids.NavAnnulmentStatus = verification;
            if (verification == "VERIFICATION_REJECTED")
            {
                record.Log(now, AnnulmentRefused, EInvoiceHistoryState.Failed);
                return new NavAnnulmentResult(false, verification, AnnulmentRefused, []);
            }

            record.Status = EInvoiceStatus.Rejected;
            record.DecidedAt = now;
            record.Deadline = EInvoiceDeadlines.ToResend(EInvoiceCountry.Hungary, now, issuedOn);
            record.Problems =
            [
                new EInvoiceProblem
                {
                    Source = EInvoiceProblemSource.TaxSystem, Code = "NAV VERIFICATION_DONE", Meaning = AnnulledMeaning, WhatToDo = [AnnulledStep]
                }
            ];
            record.Log(now, AnnulmentDone, EInvoiceHistoryState.Failed);
            return new NavAnnulmentResult(true, verification, AnnulmentDone, record.Problems);
        }
        catch (NavException ex)
        {
            return new NavAnnulmentResult(false, null, NavMessages.For(ex.Code).Meaning, [NavMessages.Problem(ex.Code, ex.NavMessage)]);
        }
        catch (Exception ex) when (Unreachable(ex, cancellationToken))
        {
            return new NavAnnulmentResult(false, null, CouldNotReachNav, []);
        }
    }

    /// <summary>The lost-transaction procedure: list the transactions since the submission and find the one whose original request holds this invoice.</summary>
    private async Task<string?> FindLostAsync(NavClient client, EInvoiceRecord record, string number, DateTime submitted, CancellationToken cancellationToken)
    {
        var from = submitted.AddMinutes(-2);
        for (var page = 1; page <= 10; page++)
        {
            var list = await client.QueryTransactionListAsync(from, Now, page, cancellationToken);
            foreach (var transaction in list.Items.Where(t => t.Id != record.Ids.NavTransactionId && !t.TechnicalAnnulment))
            {
                var status = await client.QueryTransactionStatusAsync(transaction.Id, true, cancellationToken);
                if (status.Results.Any(r => r.OriginalRequest is { } original && NumberIn(original) == number))
                    return transaction.Id;
            }
            if (page >= list.AvailablePage)
                break;
        }
        return null;
    }

    private static string? NumberIn(byte[] invoiceData)
    {
        try
        {
            return EInvoiceXml.Load(invoiceData).Root?.Element(NavXml.DataNs + "invoiceNumber")?.Value.Trim();
        }
        catch (System.Xml.XmlException)
        {
            return null;
        }
    }

    private static EInvoiceRouteResult Sent(string transactionId, string? requestId) => new()
    {
        Status = EInvoiceStatus.Sending,
        CheckAgainAfter = PollEvery,
        Ids = new EInvoiceIdentifiers { NavTransactionId = transactionId, NavRequestId = requestId }
    };

    /// <summary>An error NAV answered with: outages wait, login faults wait for the business to fix Settings, anything else stops the document.</summary>
    private static EInvoiceRouteResult Failed(NavException ex, EInvoiceRecord record, bool rejectOnError)
    {
        var waiting = record.Status == EInvoiceStatus.Sending && record.Ids.NavTransactionId != null && !rejectOnError
            ? EInvoiceStatus.Sending
            : EInvoiceStatus.WaitingToSend;
        if (ex.IsTemporary)
        {
            var text = ex.Code is "MAINTENANCE_MODE" or "SERVICE_UNAVAILABLE" ? NavDown : CouldNotReachNav;
            return new EInvoiceRouteResult { Status = waiting, TryAgain = true, HistoryText = text, Error = ex.Message };
        }

        if (ex.IsLogin || !rejectOnError)
        {
            record.Problems = [NavMessages.Problem(ex.Code, ex.NavMessage)];
            return new EInvoiceRouteResult { Status = waiting, TryAgain = true, HistoryText = ex.IsLogin ? LoginRefused : CouldNotReachNav, Error = ex.Message };
        }

        var problems = ex.Validation.Select(v => NavMessages.Problem(v.Code ?? ex.Code, v.Message)).ToList();
        if (problems.Count == 0)
            problems.Add(NavMessages.Problem(ex.Code, ex.NavMessage));
        return new EInvoiceRouteResult { Status = EInvoiceStatus.Rejected, Problems = problems };
    }

    private EInvoiceRecord? OriginalRecord(EInvoiceDocument document)
    {
        var number = document.PrecedingInvoices.FirstOrDefault()?.Number;
        return number == null ? null : context.Company.Invoices.FirstOrDefault(i => Building.EInvoiceBuilder.CleanNumber(i.InvoiceNumber) == number)?.EInvoice;
    }

    private static bool Unreachable(Exception ex, CancellationToken cancellationToken) =>
        ex is HttpRequestException || (ex is TaskCanceledException or TimeoutException && !cancellationToken.IsCancellationRequested);
}
