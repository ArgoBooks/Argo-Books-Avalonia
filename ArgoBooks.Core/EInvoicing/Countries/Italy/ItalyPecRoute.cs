using System.Text.RegularExpressions;
using ArgoBooks.Core.EInvoicing.Incoming;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Outbox;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Routes;
using ArgoBooks.Core.EInvoicing.Settings;
using ArgoBooks.Core.EInvoicing.Transport;

namespace ArgoBooks.Core.EInvoicing.Italian;

/// <summary>
/// Sends FatturaPA files to SdI from the business's own PEC mailbox and reads SdI's receipts and supplier invoices from it.
/// SdI takes the first file at sdi01@pec.fatturapa.it and answers from the address to use after that (Allegato A, 1.4).
/// </summary>
public sealed partial class ItalyPecRoute(EInvoiceRouteContext context, EInvoiceMailboxConnector? connector = null) : IEInvoiceRoute
{
    public const string FirstSdiAddress = "sdi01@pec.fatturapa.it";
    public static readonly TimeSpan CheckEvery = TimeSpan.FromMinutes(10);

    // Texts are constants because the screens translate them when they show them.
    public const string ConnectedText = "Logged in to your PEC mailbox for sending and reading.";
    public const string NotSetUpText = "Enter the PEC address, password and both servers first.";
    public const string LoginRefusedSmtpText = "The outgoing server (SMTP) refused the PEC address or password.";
    public const string LoginRefusedImapText = "The incoming server (IMAP) refused the PEC address or password.";
    public const string UnreachableSmtpText = "Couldn't reach the outgoing server (SMTP). Check its name and port with your PEC provider.";
    public const string UnreachableImapText = "Couldn't reach the incoming server (IMAP). Check its name and port with your PEC provider.";
    public const string WaitingText = "Waiting for SdI's receipt. Argo checks the mailbox every 10 minutes.";
    public const string ProviderAcceptedText = "Your PEC provider accepted the message";
    public const string DeliveredToSdiText = "Delivered to SdI's mailbox";
    public const string ProviderFailedText = "Your PEC provider couldn't deliver the message to SdI, so Argo sent it again";
    public const string SentFromText = "Sent from {0}";
    private const int MostResends = 3;

    private ItalyEInvoiceSettings Settings => (ItalyEInvoiceSettings)context.Settings;

    private DateTime Now => context.Clock.GetUtcNow().UtcDateTime;

    private EInvoiceMailbox Mailbox() => new(new EInvoiceMailboxAccount
    {
        Address = Settings.PecAddress ?? string.Empty,
        Password = context.Credentials.PecPassword ?? string.Empty,
        SmtpHost = Settings.SmtpHost,
        SmtpPort = Settings.SmtpPort,
        ImapHost = Settings.ImapHost,
        ImapPort = Settings.ImapPort
    }, connector);

    public async Task<EInvoiceConnectionResult> TestConnectionAsync(CancellationToken cancellationToken)
    {
        var mailbox = Mailbox();
        try
        {
            await mailbox.TestSmtpAsync(cancellationToken);
            await mailbox.TestImapAsync(cancellationToken);
        }
        catch (EInvoiceMailboxException e)
        {
            return new EInvoiceConnectionResult { Ok = false, Summary = TextFor(e) };
        }

        return new EInvoiceConnectionResult { Ok = true, Summary = ConnectedText, Environment = EInvoiceEnvironment.Production };
    }

    public async Task<EInvoiceRouteResult> SendAsync(EInvoiceSubmission submission, CancellationToken cancellationToken)
    {
        var to = string.IsNullOrWhiteSpace(Settings.SdiAddress) ? FirstSdiAddress : Settings.SdiAddress.Trim();
        try
        {
            await Send(submission, to, cancellationToken);
        }
        catch (EInvoiceMailboxException e)
        {
            return EInvoiceRouteResult.Retry(TextFor(e));
        }

        return new EInvoiceRouteResult
        {
            Status = EInvoiceStatus.Sending,
            CheckAgainAfter = CheckEvery,
            HistoryText = string.Format(SentFromText, Settings.PecAddress?.Trim()),
            Ids = new EInvoiceIdentifiers { SdiPecAddress = to }
        };
    }

    public async Task<EInvoiceRouteResult> PollAsync(EInvoiceSubmission submission, CancellationToken cancellationToken)
    {
        var record = submission.Record;
        IReadOnlyList<EInvoiceMailMessage> messages;
        try
        {
            messages = await Mailbox().ReadAsync((record.SentAt ?? Now).AddHours(-1), cancellationToken);
        }
        catch (EInvoiceMailboxException e)
        {
            return EInvoiceRouteResult.Retry(TextFor(e));
        }

        var fileName = submission.File.FileName;
        var resend = false;
        foreach (var message in messages)
        {
            NoteSdiAddress(message);
            if (TransportReceipt(message, fileName) is { } transport && !Seen(record, transport.Kind, message.MessageId))
            {
                record.Receipts.Add(new EInvoiceReceipt
                {
                    At = Now,
                    Kind = transport.Kind,
                    FileName = "daticert.xml",
                    Content = message.AllAttachments().FirstOrDefault(a => a.FileName.Equals("daticert.xml", StringComparison.OrdinalIgnoreCase))?.Content ?? [],
                    Summary = message.MessageId
                });
                record.Log(message.Date == DateTime.MinValue ? Now : message.Date, transport.Text);
                resend |= transport.Failed;
            }

            foreach (var attachment in message.AllAttachments().Where(a => SdiReceipts.IsReceiptName(a.FileName)))
            {
                if (!SdiReceipts.TryRead(attachment.Content, out var receipt) || !SdiReceipts.IsFor(receipt, fileName)
                    || SdiReceipts.Result(receipt, attachment.Content, attachment.FileName, Now) is not { } result)
                    continue;

                Settings.LastReceiptAt = Now;
                return result;
            }
        }

        if (resend)
        {
            if (record.Receipts.Count(r => r.Kind.StartsWith("PEC failed", StringComparison.Ordinal)) > MostResends)
                return EInvoiceRouteResult.Retry(ProviderFailedText);
            try
            {
                await Send(submission, Settings.SdiAddress ?? FirstSdiAddress, cancellationToken);
            }
            catch (EInvoiceMailboxException e)
            {
                return EInvoiceRouteResult.Retry(TextFor(e));
            }
        }

        return new EInvoiceRouteResult { Status = EInvoiceStatus.Sending, CheckAgainAfter = CheckEvery, HistoryText = WaitingText };
    }

    public async Task<IReadOnlyList<IncomingEInvoice>> FetchIncomingAsync(DateTime since, CancellationToken cancellationToken)
    {
        var messages = await Mailbox().ReadAsync(since, cancellationToken);
        var own = OwnId();
        var reader = new FatturaPaReader();
        var found = new List<IncomingEInvoice>();
        foreach (var message in messages)
        {
            NoteSdiAddress(message);
            // A PEC delivery receipt can carry a copy of this business's own sent file, which is not a supplier invoice.
            if (message.Header("X-Ricevuta") != null)
                continue;

            var attachments = message.AllAttachments().ToList();
            var metadata = attachments.Where(a => SdiReceipts.IsReceiptName(a.FileName))
                .Select(a => SdiReceipts.TryRead(a.Content, out var r) ? r : null)
                .FirstOrDefault(r => r?.Kind == SdiReceiptKind.Metadata);

            foreach (var file in attachments.Where(a => SdiReceipts.IsInvoiceName(a.FileName) && !SdiReceipts.IsReceiptName(a.FileName)))
            {
                if (!reader.CanRead(file.Content, file.FileName))
                    continue;

                IReadOnlyList<EInvoiceDocument> documents;
                try
                {
                    documents = reader.ReadAll(file.Content);
                }
                catch (Exception e) when (e is System.Xml.XmlException or InvalidDataException)
                {
                    continue;
                }

                foreach (var (document, part) in documents.Select((d, i) => (d, i)))
                {
                    var supplierId = FatturaPaWriter.SplitVat(document.Seller.VatId, document.Seller.Address.CountryCode).Code;
                    if (own != null && supplierId == own)
                        continue;

                    found.Add(new IncomingEInvoice
                    {
                        Country = EInvoiceCountry.Italy,
                        Source = metadata != null || IsSdi(message.From) || message.Inner.Any(m => IsSdi(m.From)) ? IncomingEInvoiceSource.TaxSystem : IncomingEInvoiceSource.Email,
                        ReceivedAt = message.Date == DateTime.MinValue ? Now : message.Date,
                        SupplierName = document.Seller.Name,
                        SupplierTaxId = document.Seller.VatId ?? document.Seller.TaxRegistrationId,
                        Number = document.Number,
                        IssueDate = document.IssueDate == default ? null : document.IssueDate.ToDateTime(TimeOnly.MinValue),
                        DueDate = document.DueDate?.ToDateTime(TimeOnly.MinValue),
                        Total = document.Totals.TaxInclusive,
                        Currency = document.Currency,
                        SystemId = metadata != null && SdiReceipts.IsFor(metadata, file.FileName) ? metadata.SdiId : null,
                        Format = EInvoiceSourceFormat.FatturaPa,
                        FileName = file.FileName,
                        File = file.Content,
                        Part = documents.Count > 1 ? part : null
                    });
                }
            }
        }

        return found;
    }

    /// <summary>"Check mailbox now": polls every Italian document waiting for SdI at once, rather than at its next check, and fetches supplier invoices.</summary>
    public static Task<EInvoiceOutboxPass> CheckMailboxNowAsync(CompanyData data, EInvoiceOutboxService outbox, CancellationToken cancellationToken = default)
    {
        foreach (var item in (data.EInvoiceOutbox ?? []).Where(i => i.Country == EInvoiceCountry.Italy && i.Action == EInvoiceOutboxAction.Poll))
            item.NextAttemptAt = DateTime.MinValue;
        return outbox.RunAsync(data, fetchNow: true, cancellationToken);
    }

    private async Task Send(EInvoiceSubmission submission, string to, CancellationToken cancellationToken)
    {
        var file = submission.File;
        await Mailbox().SendAsync(to, file.FileName, $"Invio file {file.FileName}",
            [new EInvoiceMailAttachment { FileName = file.FileName, Content = file.Content, MediaType = "application/xml" }], cancellationToken);
    }

    // SdI answers from the address it assigns this sender, so the latest answer names the address to send to.
    private void NoteSdiAddress(EInvoiceMailMessage message)
    {
        var sender = new[] { message.From, message.ReplyTo }.Concat(message.Inner.Select(m => m.From)).FirstOrDefault(IsSdi);
        if (sender == null && message.FromName != null && SdiAddressPattern().Match(message.FromName) is { Success: true } match)
            sender = match.Value;
        if (sender == null)
            return;

        sender = sender.Trim().ToLowerInvariant();
        if (sender != FirstSdiAddress && Settings.SdiAddress != sender)
            Settings.SdiAddress = sender;
    }

    private static bool IsSdi(string? address) =>
        address != null && SdiAddressPattern().Match(address.Trim()) is { Success: true, Index: 0 } match && match.Length == address.Trim().Length;

    private sealed record Transport(string Kind, string Text, bool Failed);

    /// <summary>A PEC provider's receipt for the message carrying this file, matched on the subject, which is the file name.</summary>
    private static Transport? TransportReceipt(EInvoiceMailMessage message, string fileName)
    {
        var kind = message.Header("X-Ricevuta")?.Trim().ToLowerInvariant();
        if (kind == null || message.Subject.IndexOf(fileName, StringComparison.OrdinalIgnoreCase) < 0)
            return null;

        return kind switch
        {
            "accettazione" => new Transport("PEC accepted", ProviderAcceptedText, false),
            "avvenuta-consegna" => new Transport("PEC delivered", DeliveredToSdiText, false),
            "non-accettazione" or "errore-consegna" or "preavviso-errore-consegna" => new Transport("PEC failed " + kind, ProviderFailedText, true),
            _ => null
        };
    }

    private static bool Seen(EInvoiceRecord record, string kind, string? messageId) =>
        record.Receipts.Any(r => r.Kind == kind && r.Summary == messageId);

    private string? OwnId()
    {
        var home = Services.SalesTax.SalesTaxRegistrations.Of(context.Company).FirstOrDefault(r => r.IsHome && !r.IsOss && !string.IsNullOrWhiteSpace(r.Number));
        return home == null ? null : FatturaPaWriter.SplitVat(home.Number, "IT").Code;
    }

    private static string TextFor(EInvoiceMailboxException e) => (e.Failure, e.Server) switch
    {
        (EInvoiceMailboxFailure.NotSetUp, _) => NotSetUpText,
        (EInvoiceMailboxFailure.LoginRefused, "SMTP") => LoginRefusedSmtpText,
        (EInvoiceMailboxFailure.LoginRefused, _) => LoginRefusedImapText,
        (_, "SMTP") => UnreachableSmtpText,
        _ => UnreachableImapText
    };

    [GeneratedRegex(@"sdi\d+@pec\.fatturapa\.it", RegexOptions.IgnoreCase)]
    private static partial Regex SdiAddressPattern();
}
