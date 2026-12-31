using ArgoBooks.Core.EInvoicing.Incoming;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Routes;
using ArgoBooks.Core.EInvoicing.Settings;
using ArgoBooks.Core.EInvoicing.Transport;

namespace ArgoBooks.Core.EInvoicing.German;

/// <summary>
/// Reads supplier e-invoices from the business's own mailbox over IMAP; an email inbox is enough to receive e-invoices
/// in Germany (BMF 15 October 2024, Rn. 40). German invoices are files the business sends itself, so nothing goes out here.
/// </summary>
public sealed class GermanMailboxRoute(EInvoiceRouteContext context, EInvoiceMailboxConnector? connector = null) : IEInvoiceRoute
{
    // Texts are constants because the screens translate them when they show them.
    public const string ConnectedText = "Logged in to the mailbox. Argo reads supplier e-invoices from it every hour.";
    public const string NotSetUpText = "Enter the mailbox address, password and incoming server (IMAP) first.";
    public const string LoginRefusedText = "The incoming server (IMAP) refused the address or password.";
    public const string UnreachableText = "Couldn't reach the incoming server (IMAP). Check its name and port with your email provider.";

    private GermanyEInvoiceSettings Settings => (GermanyEInvoiceSettings)context.Settings;

    private DateTime Now => context.Clock.GetUtcNow().UtcDateTime;

    private EInvoiceMailbox Mailbox() => new(new EInvoiceMailboxAccount
    {
        Address = Settings.MailboxAddress ?? string.Empty,
        UserName = Settings.MailboxUser,
        Password = context.Credentials.MailboxPassword ?? string.Empty,
        ImapHost = Settings.ImapHost,
        ImapPort = Settings.ImapPort
    }, connector);

    public async Task<EInvoiceConnectionResult> TestConnectionAsync(CancellationToken cancellationToken)
    {
        try
        {
            await Mailbox().TestImapAsync(cancellationToken);
        }
        catch (EInvoiceMailboxException e)
        {
            return new EInvoiceConnectionResult { Ok = false, Summary = TextFor(e) };
        }
        return new EInvoiceConnectionResult { Ok = true, Summary = ConnectedText, Environment = EInvoiceEnvironment.Production };
    }

    public Task<EInvoiceRouteResult> SendAsync(EInvoiceSubmission submission, CancellationToken cancellationToken) =>
        Task.FromResult(new EInvoiceRouteResult { Status = submission.Record.Status });

    public Task<EInvoiceRouteResult> PollAsync(EInvoiceSubmission submission, CancellationToken cancellationToken) =>
        Task.FromResult(new EInvoiceRouteResult { Status = submission.Record.Status });

    public async Task<IReadOnlyList<IncomingEInvoice>> FetchIncomingAsync(DateTime since, CancellationToken cancellationToken)
    {
        var messages = await Mailbox().ReadAsync(since, cancellationToken);
        var known = (context.Company.IncomingEInvoices ?? []).ToList();
        var found = new List<IncomingEInvoice>();
        foreach (var message in messages)
        {
            foreach (var attachment in message.AllAttachments().Where(MayBeInvoice))
            {
                var item = GermanIncoming.FromFile(attachment.Content, attachment.FileName, IncomingEInvoiceSource.Email,
                    message.Date == DateTime.MinValue ? Now : message.Date);
                if (item == null || GermanIncoming.IsOwn(context.Company, item) || GermanIncoming.IsKnown(known.Concat(found), item))
                    continue;
                found.Add(item);
            }
        }
        return found;
    }

    /// <summary>The plain line for a mailbox failure, which the settings tab translates.</summary>
    public static string TextFor(EInvoiceMailboxException e) => e.Failure switch
    {
        EInvoiceMailboxFailure.NotSetUp => NotSetUpText,
        EInvoiceMailboxFailure.LoginRefused => LoginRefusedText,
        _ => UnreachableText
    };

    // Only XML and PDF files can be e-invoices, so pictures and signatures are never opened.
    private static bool MayBeInvoice(EInvoiceMailAttachment attachment)
    {
        var extension = Path.GetExtension(attachment.FileName);
        return extension.Equals(".xml", StringComparison.OrdinalIgnoreCase) || extension.Equals(".pdf", StringComparison.OrdinalIgnoreCase)
               || attachment.MediaType.Contains("xml", StringComparison.OrdinalIgnoreCase)
               || attachment.MediaType.Equals("application/pdf", StringComparison.OrdinalIgnoreCase);
    }
}
