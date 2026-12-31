using System.Globalization;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Xml.Linq;
using ArgoBooks.Core.EInvoicing.Incoming;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Routes;
using ArgoBooks.Core.EInvoicing.Settings;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Services.SalesTax;

namespace ArgoBooks.Core.EInvoicing.Croatian;

/// <summary>
/// Sends Croatian documents: a consumer invoice to CIS for its JIR; an eRačun through FINA and then to CIS as issued (I);
/// received eRačuns from FINA, recorded with CIS as received (U); refusals and the monthly payment report to eIzvještavanje.
/// </summary>
public sealed class CroatiaRoute(EInvoiceRouteContext context) : IEInvoiceRoute, IEInvoiceRejectsIncoming
{
    public const string JirReceived = "Sent to the Tax Administration and JIR received";
    public const string SentThroughFina = "Sent through FINA and fiscalised, waiting for the customer";
    public const string Delivered = "Delivered to the customer through FINA";
    public const string FiscalReceipt = "CIS";
    private const int IncomingPerFetch = 50;

    private CroatiaEInvoiceSettings? Settings => context.Settings as CroatiaEInvoiceSettings;
    private DateTimeOffset Now => context.Clock.GetUtcNow();
    private DateTime LocalNow => TimeZoneInfo.ConvertTime(Now, TimeZoneInfo.Local).DateTime;
    private CisClient Cis => new(context.Http, context.Settings.Environment);
    private string? CompanyOib => CroatianOib.Clean(context.Company.Settings.Company.EInvoicing?.NationalTaxId)
                                  ?? CroatianOib.Clean(context.Company.Settings.Company.EInvoicing?.LegalRegistrationId)
                                  ?? OibFromTaxSettings();

    private X509Certificate2? FiscalCertificate() => CroatianSigning.Load(context.Credentials.FiscalCertificate, context.Credentials.FiscalCertificatePassword);
    private X509Certificate2? FinaCertificate() => CroatianSigning.Load(context.Credentials.FinaCertificate, context.Credentials.FinaCertificatePassword);

    public async Task<EInvoiceConnectionResult> TestConnectionAsync(CancellationToken cancellationToken)
    {
        using var fiscal = FiscalCertificate();
        if (fiscal == null)
            return new EInvoiceConnectionResult { Summary = CroatiaModule.FiscalCertificateMissing };
        if (CompanyOib is { } oib && !CroatianSigning.BelongsTo(fiscal, oib))
            return new EInvoiceConnectionResult { Summary = NotYourCertificate };
        try
        {
            if (!await Cis.EchoAsync(cancellationToken))
                return new EInvoiceConnectionResult { Summary = CisDidNotAnswer };
            using var finaCertificate = FinaCertificate();
            if (FinaClient.For(context, finaCertificate) is { } fina && CompanyOib is { } company)
            {
                var ack = FinaMessages.Ack(await fina.EchoAsync(company, cancellationToken));
                if (!ack.Accepted)
                    return new EInvoiceConnectionResult { Summary = FinaRefused, ValidUntil = fiscal.NotAfter };
            }
        }
        catch (CroatianTransportException)
        {
            return new EInvoiceConnectionResult { Summary = CisDidNotAnswer };
        }
        var production = context.Settings.Environment == EInvoiceEnvironment.Production;
        return new EInvoiceConnectionResult
        {
            Ok = true, Environment = context.Settings.Environment, ValidUntil = fiscal.NotAfter,
            Summary = production ? ConnectedProduction : ConnectedTest
        };
    }

    public async Task<EInvoiceRouteResult> SendAsync(EInvoiceSubmission submission, CancellationToken cancellationToken)
    {
        try
        {
            return submission.File.Format == EInvoiceFormat.CisRacun
                ? await FiscaliseConsumerAsync(submission, cancellationToken)
                : await SendERacunAsync(submission, cancellationToken);
        }
        catch (CroatianTransportException ex)
        {
            return EInvoiceRouteResult.Retry(ex.Message);
        }
    }

    private async Task<EInvoiceRouteResult> FiscaliseConsumerAsync(EInvoiceSubmission submission, CancellationToken cancellationToken)
    {
        using var certificate = FiscalCertificate();
        if (certificate == null)
            return Refused("ARGO-HR-FISCAL-CERTIFICATE", CroatiaModule.FiscalCertificateMissing);
        var racun = XElement.Parse(Encoding.UTF8.GetString(submission.File.Content));
        var request = CisConsumerInvoice.Request(racun, Guid.NewGuid(), LocalNow, late: submission.Record.Offline);
        var answer = await Cis.FiscaliseAsync(CroatianSigning.SignCisRequest(request, certificate), cancellationToken);
        if (answer.Errors.Any(e => e.Transient))
            return EInvoiceRouteResult.Retry(string.Join("; ", answer.Errors.Select(e => $"{e.Code} {e.Message}")));
        if (answer.Jir is not { } jir)
            return Refused(answer.Errors);

        var ns = CisConsumerInvoice.Ns;
        var issuedAt = DateTime.ParseExact((string)racun.Element(ns + "DatVrijeme")!, "dd.MM.yyyy'T'HH:mm:ss", CultureInfo.InvariantCulture);
        var total = decimal.Parse((string)racun.Element(ns + "IznosUkupno")!, CultureInfo.InvariantCulture);
        var zki = (string)racun.Element(ns + "ZastKod")!;
        return new EInvoiceRouteResult
        {
            Status = EInvoiceStatus.Accepted,
            HistoryText = JirReceived,
            Ids = new EInvoiceIdentifiers { Jir = jir, Zki = zki, QrUrl = CisZki.QrUrl(jir, zki, issuedAt, total) },
            Receipts = [Receipt(answer.Raw, "jir.xml")]
        };
    }

    private async Task<EInvoiceRouteResult> SendERacunAsync(EInvoiceSubmission submission, CancellationToken cancellationToken)
    {
        var record = submission.Record;
        var document = submission.Document;
        if ((CompanyOib ?? CroatiaModule.SellerOib(document)) is not { } oib)
            return Refused("ARGO-HR-OIB", CroatiaModule.SellerOibMissing);

        // FINA's number is kept on the record as soon as it arrives, so a retry after a CIS outage doesn't send the invoice twice.
        if (record.Ids.FinaElectronicId == null)
        {
            using var finaCertificate = FinaCertificate();
            if (FinaClient.For(context, finaCertificate) is not { } fina)
                return Refused("ARGO-HR-FINA-CERTIFICATE", CroatiaModule.FinaCertificateMissing);
            var buyer = CroatiaModule.BuyerOib(document) is { } buyerOib ? "9934:" + buyerOib : document.Buyer.ElectronicAddress?.ToString() ?? string.Empty;
            var answer = await fina.SendAsync(oib, document.Number, buyer, submission.File.Content, document.TypeCode == EInvoiceTypeCodes.CreditNote, cancellationToken);
            var ack = FinaMessages.Ack(answer);
            if (ack.Status == "SYSTEM_ERROR")
                return EInvoiceRouteResult.Retry($"FINA {ack.Code} {ack.Text}");
            if (!ack.Accepted)
                return Refused("FINA-" + ack.Code.ToString(CultureInfo.InvariantCulture), ack.Text ?? ack.Status);
            var (invoiceId, errorCode, errorMessage) = FinaMessages.SendResult(answer);
            if (invoiceId == null)
                return Refused("FINA-" + (errorCode ?? "ERROR"), errorMessage ?? string.Empty);
            record.Ids.FinaElectronicId = invoiceId;
            record.Receipts.Add(Receipt(answer.ToString(SaveOptions.DisableFormatting), "fina.xml"));
        }

        if (!record.Receipts.Any(r => r.Kind == FiscalReceipt))
        {
            var fiscalised = await RecordWithCisAsync(document, outgoing: true, cancellationToken);
            if (fiscalised != null)
                return fiscalised;
        }
        return new EInvoiceRouteResult
        {
            Status = EInvoiceStatus.Sending, CheckAgainAfter = TimeSpan.FromHours(1), HistoryText = SentThroughFina,
            Ids = new EInvoiceIdentifiers { FinaElectronicId = record.Ids.FinaElectronicId }
        };

        async Task<EInvoiceRouteResult?> RecordWithCisAsync(EInvoiceDocument d, bool outgoing, CancellationToken ct)
        {
            var (answer, problem) = await FiscaliseERacunAsync(d, outgoing, ct);
            if (problem != null)
                return problem;
            record.Receipts.Add(Receipt(answer!.Raw, "cis.xml", FiscalReceipt));
            return null;
        }
    }

    /// <summary>Records an eRačun with eFiskalizacija; returns the answer, or the result to stop with when it was refused or can't go yet.</summary>
    private async Task<(CisAnswer? Answer, EInvoiceRouteResult? Problem)> FiscaliseERacunAsync(EInvoiceDocument document, bool outgoing, CancellationToken cancellationToken)
    {
        using var certificate = FiscalCertificate();
        if (certificate == null)
            return (null, Refused("ARGO-HR-FISCAL-CERTIFICATE", CroatiaModule.FiscalCertificateMissing));
        var operatorOib = document.Country.Croatia?.OperatorOib ?? Settings?.CurrentOperatorOib ?? string.Empty;
        var envelope = CroatianSigning.Soap(CisERacun.Record(document, outgoing, operatorOib, LocalNow));
        var answer = await Cis.RecordAsync(CroatianSigning.SignXades(envelope, certificate, Now), cancellationToken);
        // S008 means CIS already holds this eRačun, as after a lost answer.
        if (answer.Accepted || answer.Errors.Any(e => e.Code == "S008"))
            return (answer, null);
        if (answer.Errors.Count == 0 || answer.Errors.Any(e => e.Transient))
            return (null, EInvoiceRouteResult.Retry("CIS " + string.Join("; ", answer.Errors.Select(e => $"{e.Code} {e.Message}"))));
        return (null, Refused(answer.Errors));
    }

    public async Task<EInvoiceRouteResult> PollAsync(EInvoiceSubmission submission, CancellationToken cancellationToken)
    {
        if (submission.File.Format == EInvoiceFormat.CisRacun || submission.Record.Ids.FinaElectronicId == null)
            return await SendAsync(submission, cancellationToken);
        using var finaCertificate = FinaCertificate();
        if (FinaClient.For(context, finaCertificate) is not { } fina || (CompanyOib ?? CroatiaModule.SellerOib(submission.Document)) is not { } oib)
            return EInvoiceRouteResult.Retry("The FINA certificate or address is missing.");
        XDocument answer;
        try
        {
            answer = await fina.StatusAsync(oib, submission.Document.Number, submission.Document.IssueDate.Year, cancellationToken);
        }
        catch (CroatianTransportException ex)
        {
            return EInvoiceRouteResult.Retry(ex.Message);
        }
        var (status, note, _) = FinaMessages.StatusResult(answer);
        var issued = submission.Record.IssuedAt ?? Now.UtcDateTime;
        return status switch
        {
            "REJECTED" => new EInvoiceRouteResult
            {
                Status = EInvoiceStatus.RejectedByCustomer,
                Problems = [new EInvoiceProblem { Source = EInvoiceProblemSource.Customer, Code = "REJECTED", SystemText = note, Meaning = CustomerRejected, WhatToDo = [CustomerRejectedStep] }]
            },
            "RECEIVING_CONFIRMED" or "APPROVED" or "PAYMENT_RECEIVED" or "PAYMENT_FULFILLED" or "PAYMENT_PARTIALLY_FULFILLED"
                => new EInvoiceRouteResult { Status = EInvoiceStatus.Accepted, HistoryText = Delivered },
            // A buyer who never confirms leaves the invoice in RECEIVED, which still means it reached them.
            "RECEIVED" when Now.UtcDateTime - issued > TimeSpan.FromDays(15) => new EInvoiceRouteResult { Status = EInvoiceStatus.Accepted, HistoryText = Delivered },
            _ => new EInvoiceRouteResult { Status = EInvoiceStatus.Sending, CheckAgainAfter = TimeSpan.FromHours(6), HistoryText = SentThroughFina }
        };
    }

    public async Task<IReadOnlyList<IncomingEInvoice>> FetchIncomingAsync(DateTime since, CancellationToken cancellationToken)
    {
        var found = new List<IncomingEInvoice>();
        if (CompanyOib is not { } oib)
            return found;
        using var finaCertificate = FinaCertificate();
        if (FinaClient.For(context, finaCertificate) is { } fina)
        {
            var list = FinaMessages.ListResult(await fina.IncomingListAsync(oib, cancellationToken));
            foreach (var item in list.Take(IncomingPerFetch))
            {
                var answer = await fina.IncomingAsync(oib, item.InvoiceId, cancellationToken);
                if (FinaMessages.Document(answer) is not { } file)
                    continue;
                var document = EInvoiceModules.TryRead(file, null);
                // The buyer records each received eRačun with CIS; one that can't be recorded yet stays in RECEIVED and is taken next time.
                if (document != null && !await RecordReceivedAsync(document, cancellationToken))
                    continue;
                await fina.ChangeIncomingAsync(oib, item.InvoiceId, "RECEIVING_CONFIRMED", null, null, cancellationToken);
                found.Add(new IncomingEInvoice
                {
                    Country = EInvoiceCountry.Croatia,
                    Source = IncomingEInvoiceSource.TaxSystem,
                    ReceivedAt = Now.UtcDateTime,
                    SupplierName = document?.Seller.Name ?? item.SupplierName,
                    SupplierTaxId = CroatianOib.Clean(item.SupplierId) ?? item.SupplierId,
                    Number = document?.Number ?? item.SupplierInvoiceId,
                    IssueDate = (document?.IssueDate ?? item.IssueDate)?.ToDateTime(TimeOnly.MinValue),
                    DueDate = document?.DueDate?.ToDateTime(TimeOnly.MinValue),
                    Total = document?.Totals.Payable ?? item.Amount,
                    Currency = document?.Currency ?? item.Currency ?? "EUR",
                    SystemId = item.InvoiceId.ToString(CultureInfo.InvariantCulture),
                    Format = EInvoiceSourceFormat.Ubl,
                    Profile = document?.Specification,
                    FileName = $"eRacun-{item.InvoiceId.ToString(CultureInfo.InvariantCulture)}.xml",
                    File = file,
                    Status = document == null ? IncomingEInvoiceStatus.NeedsALook : IncomingEInvoiceStatus.New
                });
            }
        }

        try
        {
            await CroatiaReports.SendDueAsync(context, this, cancellationToken);
        }
        catch (CroatianTransportException)
        {
            // The report goes on the next pass; the 20th leaves weeks to catch up.
        }
        return found;
    }

    private async Task<bool> RecordReceivedAsync(EInvoiceDocument document, CancellationToken cancellationToken)
    {
        try
        {
            return (await FiscaliseERacunAsync(document, outgoing: false, cancellationToken)).Problem is not { TryAgain: true };
        }
        catch (CroatianTransportException)
        {
            return false;
        }
    }

    /// <summary>Tells the Tax Administration (eIzvještavanje) and then FINA that the business refuses a supplier's eRačun.</summary>
    public async Task<EInvoiceConnectionResult> RejectIncomingAsync(IncomingEInvoice item, string reason, CancellationToken cancellationToken)
    {
        if (CompanyOib is not { } oib)
            return new EInvoiceConnectionResult { Summary = CroatiaModule.SellerOibMissing };
        var today = DateOnly.FromDateTime(LocalNow);
        var rejection = new CisERacun.Rejection(item.Number, DateOnly.FromDateTime(item.IssueDate ?? item.ReceivedAt), CroatianOib.Clean(item.SupplierTaxId) ?? item.SupplierTaxId ?? string.Empty,
            oib, today, "O", string.IsNullOrWhiteSpace(reason) ? "Odbijeno" : reason.Trim());
        try
        {
            if (Settings is not { SendReports: false })
            {
                var answer = await ReportAsync(CisERacun.Rejections([rejection], LocalNow), cancellationToken);
                // S010 means the rejection is already recorded, as when a refusal is tried a second time.
                if (answer == null || (!answer.Accepted && !answer.Errors.Any(e => e.Code == "S010")))
                    return new EInvoiceConnectionResult { Summary = answer?.Errors.FirstOrDefault()?.Message ?? CroatiaModule.FiscalCertificateMissing };
            }
            using var finaCertificate = FinaCertificate();
            if (FinaClient.For(context, finaCertificate) is { } fina && long.TryParse(item.SystemId, NumberStyles.Integer, CultureInfo.InvariantCulture, out var invoiceId))
            {
                var answer = await fina.ChangeIncomingAsync(oib, invoiceId, "REJECTED", "OTHER_REASON", rejection.Reason, cancellationToken);
                if (!FinaMessages.Ack(answer).Accepted || FinaMessages.Error(answer) is { Length: > 0 })
                    return new EInvoiceConnectionResult { Summary = FinaMessages.Error(answer) ?? FinaRefused };
            }
        }
        catch (CroatianTransportException)
        {
            return new EInvoiceConnectionResult { Summary = CisDidNotAnswer };
        }
        return new EInvoiceConnectionResult { Ok = true, Summary = RejectionSent };
    }

    /// <summary>Signs and sends one eIzvještavanje message, or returns null when the fiscal certificate can't sign.</summary>
    internal async Task<CisAnswer?> ReportAsync(string request, CancellationToken cancellationToken)
    {
        using var certificate = FiscalCertificate();
        if (certificate == null)
            return null;
        return await Cis.RecordAsync(CroatianSigning.SignXades(CroatianSigning.Soap(request), certificate, Now), cancellationToken);
    }

    internal string? OwnOib => CompanyOib;

    private string? OibFromTaxSettings() =>
        SalesTaxRegistrations.Of(context.Company).Where(r => r.IsHome && !r.IsOss).Select(r => CroatianOib.Clean(r.Number)).FirstOrDefault(o => o != null);

    private EInvoiceReceipt Receipt(string xml, string fileName, string kind = "FINA") =>
        new() { At = Now.UtcDateTime, Kind = kind, FileName = fileName, Content = Encoding.UTF8.GetBytes(xml) };

    private static EInvoiceRouteResult Refused(string code, string text) => new()
    {
        Status = EInvoiceStatus.Rejected,
        Problems = [new EInvoiceProblem { Source = EInvoiceProblemSource.TaxSystem, Code = code, SystemText = text, Meaning = text, WhatToDo = [FixAndSend] }]
    };

    private static EInvoiceRouteResult Refused(IEnumerable<CisError> errors) => new()
    {
        Status = EInvoiceStatus.Rejected,
        Problems = errors.Select(e => new EInvoiceProblem { Source = EInvoiceProblemSource.TaxSystem, Code = e.Code, SystemText = e.Message, Meaning = e.Message, WhatToDo = [FixAndSend] }).ToList()
    };

    public const string ConnectedTest = "Connected to FINA's demo and the CIS test environment.";
    public const string ConnectedProduction = "Connected to FINA and the Tax Administration.";
    public const string NotYourCertificate = "The fiscal certificate wasn't issued to your company's OIB.";
    public const string CisDidNotAnswer = "The Tax Administration didn't answer. Check the internet connection and try again.";
    public const string FinaRefused = "FINA didn't accept the connection. Check the FINA certificate and the web service address.";
    public const string RejectionSent = "Rejected, and the Tax Administration and FINA were told.";
    public const string CustomerRejected = "The customer rejected this eRačun in FINA.";
    public const string CustomerRejectedStep = "Read the customer's reason, then issue a credit note or a corrected invoice.";
    public const string FixAndSend = "Fix what the Tax Administration or FINA says, then send it again.";
}

/// <summary>The monthly eIzvještavanje payment report: every payment of an eRačun in the month just ended, sent by the 20th of the next.</summary>
public static class CroatiaReports
{
    public static async Task SendDueAsync(EInvoiceRouteContext context, CroatiaRoute route, CancellationToken cancellationToken)
    {
        if (context.Settings is not CroatiaEInvoiceSettings { SendReports: true } settings || route.OwnOib is not { } oib)
            return;
        var local = TimeZoneInfo.ConvertTime(context.Clock.GetUtcNow(), TimeZoneInfo.Local).DateTime;
        var month = new DateTime(local.Year, local.Month, 1).AddMonths(-1);
        var key = month.ToString("yyyy-MM", CultureInfo.InvariantCulture);
        if (string.CompareOrdinal(settings.LastReportMonth ?? string.Empty, key) >= 0)
            return;

        var payments = Payments(context.Company, oib, month).ToList();
        foreach (var chunk in payments.Chunk(100))
        {
            var answer = await route.ReportAsync(CisERacun.Payments(chunk, local), cancellationToken);
            if (answer is not { Accepted: true })
                return;
        }
        settings.LastReportMonth = key;
        context.Company.MarkAsModified();
    }

    /// <summary>The payments in the month of invoices that went through FINA as eRačuns.</summary>
    public static IEnumerable<CisERacun.Payment> Payments(Data.CompanyData data, string oib, DateTime month)
    {
        var invoices = data.Invoices
            .Where(i => i.EInvoice is { Country: EInvoiceCountry.Croatia, Format: EInvoiceFormat.UblHrCius } record && record.Ids.FinaElectronicId != null)
            .ToDictionary(i => i.Id);
        foreach (var payment in data.Payments.Where(p => p.Date.Year == month.Year && p.Date.Month == month.Month && !p.IsRefund && !p.IsCreditNote))
        {
            if (!invoices.TryGetValue(payment.InvoiceId, out var invoice))
                continue;
            var customer = data.Customers.FirstOrDefault(c => c.Id == invoice.CustomerId);
            var buyer = CroatianOib.Clean(customer?.TaxNumber) ?? CroatianOib.Clean(customer?.EInvoicing?.NationalTaxId) ?? string.Empty;
            yield return new CisERacun.Payment(Building.EInvoiceBuilder.CleanNumber(invoice.InvoiceNumber), DateOnly.FromDateTime(invoice.IssueDate), oib, buyer,
                DateOnly.FromDateTime(payment.Date), payment.Amount, payment.PaymentMethod == PaymentMethod.BankTransfer ? "T" : "Z");
        }
    }
}
