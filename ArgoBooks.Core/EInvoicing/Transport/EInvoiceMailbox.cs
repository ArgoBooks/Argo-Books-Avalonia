using System.Collections.Concurrent;
using MailKit;
using MailKit.Net.Imap;
using MailKit.Net.Smtp;
using MailKit.Search;
using MailKit.Security;
using MimeKit;

namespace ArgoBooks.Core.EInvoicing.Transport;

/// <summary>Opens the raw connection to a mail server; tests hand back a stream to an in-process fake server.</summary>
public delegate Task<Stream> EInvoiceMailboxConnector(string host, int port, CancellationToken cancellationToken);

/// <summary>A business's own mailbox: its address, login and the servers that send and read its mail.</summary>
public sealed class EInvoiceMailboxAccount
{
    public string Address { get; init; } = string.Empty;

    /// <summary>The login when it differs from the address.</summary>
    public string? UserName { get; init; }

    public string Password { get; init; } = string.Empty;
    public string? SmtpHost { get; init; }
    public int SmtpPort { get; init; } = 465;
    public string? ImapHost { get; init; }
    public int ImapPort { get; init; } = 993;

    public string Login => string.IsNullOrWhiteSpace(UserName) ? Address.Trim() : UserName.Trim();

    /// <summary>Tells accounts apart in the read cache without keeping the password in the key.</summary>
    internal string Key => $"{Login.ToLowerInvariant()}|{ImapHost?.Trim().ToLowerInvariant()}|{ImapPort}";
}

/// <summary>A file attached to a mail, found at any depth, including inside a forwarded or certified message.</summary>
public sealed class EInvoiceMailAttachment
{
    public string FileName { get; init; } = string.Empty;
    public byte[] Content { get; init; } = [];
    public string MediaType { get; init; } = "application/octet-stream";
}

/// <summary>One mail read from the mailbox, with the message it carries when it wraps another, as a PEC envelope does.</summary>
public sealed class EInvoiceMailMessage
{
    public uint Uid { get; init; }
    public string? MessageId { get; init; }
    public string? From { get; init; }
    public string? FromName { get; init; }
    public string? ReplyTo { get; init; }
    public string Subject { get; init; } = string.Empty;
    public DateTime Date { get; init; }
    public Dictionary<string, string> Headers { get; init; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Files attached to this mail itself, not to the messages it carries.</summary>
    public List<EInvoiceMailAttachment> Attachments { get; init; } = [];

    /// <summary>Messages attached as message/rfc822, such as a PEC envelope's postacert.eml.</summary>
    public List<EInvoiceMailMessage> Inner { get; init; } = [];

    public string? Header(string name) => Headers.GetValueOrDefault(name);

    /// <summary>Every attachment of this mail and of the messages it carries.</summary>
    public IEnumerable<EInvoiceMailAttachment> AllAttachments() => Attachments.Concat(Inner.SelectMany(m => m.AllAttachments()));
}

/// <summary>Why a mailbox call failed, in a form the caller can turn into a plain message.</summary>
public enum EInvoiceMailboxFailure
{
    NotSetUp,
    LoginRefused,
    Unreachable
}

public sealed class EInvoiceMailboxException(EInvoiceMailboxFailure failure, string server, Exception? inner = null)
    : Exception($"{failure} ({server})", inner)
{
    public EInvoiceMailboxFailure Failure { get; } = failure;

    /// <summary>"SMTP" or "IMAP".</summary>
    public string Server { get; } = server;
}

/// <summary>Sends mail over SMTP and reads it over IMAP with the business's own login, for e-invoice routes that go by mail.</summary>
public sealed class EInvoiceMailbox(EInvoiceMailboxAccount account, EInvoiceMailboxConnector? connector = null)
{
    private const int TimeoutMs = 60_000;
    private const int MostPerRead = 500;

    // Mail already downloaded in this session, per account and UIDVALIDITY, so each check fetches only what is new.
    private static readonly ConcurrentDictionary<string, ConcurrentDictionary<uint, EInvoiceMailMessage>> Seen = new();

    public EInvoiceMailboxAccount Account { get; } = account;

    public async Task TestSmtpAsync(CancellationToken cancellationToken)
    {
        using var client = await OpenSmtpAsync(cancellationToken);
        await client.DisconnectAsync(true, cancellationToken);
    }

    public async Task TestImapAsync(CancellationToken cancellationToken)
    {
        using var client = await OpenImapAsync(cancellationToken);
        await client.Inbox.OpenAsync(FolderAccess.ReadOnly, cancellationToken);
        await client.DisconnectAsync(true, cancellationToken);
    }

    /// <summary>Sends one mail with its files and returns the Message-ID it went out with.</summary>
    public async Task<string> SendAsync(string to, string subject, string body, IEnumerable<EInvoiceMailAttachment> attachments,
        CancellationToken cancellationToken)
    {
        var message = new MimeMessage();
        message.From.Add(MailboxAddress.Parse(Account.Address.Trim()));
        message.To.Add(MailboxAddress.Parse(to.Trim()));
        message.Subject = subject;
        message.MessageId = MimeKit.Utils.MimeUtils.GenerateMessageId(DomainOf(Account.Address));

        var builder = new BodyBuilder { TextBody = body };
        foreach (var file in attachments)
            builder.Attachments.Add(file.FileName, file.Content, ContentType.Parse(file.MediaType));
        message.Body = builder.ToMessageBody();

        using var client = await OpenSmtpAsync(cancellationToken);
        try
        {
            await client.SendAsync(message, cancellationToken);
        }
        catch (Exception e) when (e is SmtpCommandException or SmtpProtocolException or IOException)
        {
            throw new EInvoiceMailboxException(EInvoiceMailboxFailure.Unreachable, "SMTP", e);
        }
        await client.DisconnectAsync(true, cancellationToken);
        return message.MessageId;
    }

    /// <summary>The inbox's mail delivered from the day before the given time onwards, oldest first, since IMAP searches by whole days.</summary>
    public async Task<IReadOnlyList<EInvoiceMailMessage>> ReadAsync(DateTime since, CancellationToken cancellationToken)
    {
        using var client = await OpenImapAsync(cancellationToken);
        try
        {
            var inbox = client.Inbox;
            await inbox.OpenAsync(FolderAccess.ReadOnly, cancellationToken);
            var cache = Seen.GetOrAdd($"{Account.Key}|{inbox.UidValidity}", _ => new ConcurrentDictionary<uint, EInvoiceMailMessage>());

            var uids = await inbox.SearchAsync(SearchQuery.DeliveredAfter(since.Date.AddDays(-1)), cancellationToken);
            var messages = new List<EInvoiceMailMessage>();
            foreach (var uid in uids.OrderBy(u => u.Id).TakeLast(MostPerRead))
            {
                if (!cache.TryGetValue(uid.Id, out var read))
                {
                    var mime = await inbox.GetMessageAsync(uid, cancellationToken);
                    read = Convert(mime, uid.Id);
                    cache[uid.Id] = read;
                }
                messages.Add(read);
            }

            await client.DisconnectAsync(true, cancellationToken);
            return messages;
        }
        catch (Exception e) when (e is ImapCommandException or ImapProtocolException or IOException or FolderNotFoundException)
        {
            throw new EInvoiceMailboxException(EInvoiceMailboxFailure.Unreachable, "IMAP", e);
        }
    }

    /// <summary>Turns a downloaded mail into the plain form routes read: headers, files and the messages it carries.</summary>
    public static EInvoiceMailMessage Convert(MimeMessage mime, uint uid = 0)
    {
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var header in mime.Headers)
            headers.TryAdd(header.Field, header.Value?.Trim() ?? string.Empty);

        var attachments = new List<EInvoiceMailAttachment>();
        var inner = new List<EInvoiceMailMessage>();
        Walk(mime.Body, attachments, inner);

        var from = mime.From.Mailboxes.FirstOrDefault();
        return new EInvoiceMailMessage
        {
            Uid = uid,
            MessageId = mime.MessageId,
            From = from?.Address,
            FromName = from?.Name,
            ReplyTo = mime.ReplyTo.Mailboxes.FirstOrDefault()?.Address,
            Subject = mime.Subject ?? string.Empty,
            Date = mime.Date == DateTimeOffset.MinValue ? DateTime.MinValue : mime.Date.UtcDateTime,
            Headers = headers,
            Attachments = attachments,
            Inner = inner
        };
    }

    private static void Walk(MimeEntity? entity, List<EInvoiceMailAttachment> attachments, List<EInvoiceMailMessage> inner)
    {
        switch (entity)
        {
            case Multipart multipart:
                foreach (var part in multipart)
                    Walk(part, attachments, inner);
                break;
            case MessagePart { Message: { } message }:
                inner.Add(Convert(message));
                break;
            case MimePart { Content: not null } part when part.FileName != null || part.IsAttachment:
                using (var stream = new MemoryStream())
                {
                    part.Content.DecodeTo(stream);
                    attachments.Add(new EInvoiceMailAttachment
                    {
                        FileName = part.FileName ?? string.Empty,
                        Content = stream.ToArray(),
                        MediaType = part.ContentType.MimeType
                    });
                }
                break;
        }
    }

    private async Task<SmtpClient> OpenSmtpAsync(CancellationToken cancellationToken)
    {
        var host = Require(Account.SmtpHost, "SMTP");
        var client = new SmtpClient { Timeout = TimeoutMs, CheckCertificateRevocation = true };
        await ConnectAsync(client, host, Account.SmtpPort, "SMTP", cancellationToken);
        await LoginAsync(client, "SMTP", cancellationToken);
        return client;
    }

    private async Task<ImapClient> OpenImapAsync(CancellationToken cancellationToken)
    {
        var host = Require(Account.ImapHost, "IMAP");
        var client = new ImapClient { Timeout = TimeoutMs, CheckCertificateRevocation = true };
        await ConnectAsync(client, host, Account.ImapPort, "IMAP", cancellationToken);
        await LoginAsync(client, "IMAP", cancellationToken);
        return client;
    }

    private string Require(string? host, string server)
    {
        if (string.IsNullOrWhiteSpace(host) || string.IsNullOrWhiteSpace(Account.Address) || string.IsNullOrEmpty(Account.Password))
            throw new EInvoiceMailboxException(EInvoiceMailboxFailure.NotSetUp, server);
        return host.Trim();
    }

    private async Task ConnectAsync(MailService client, string host, int port, string server, CancellationToken cancellationToken)
    {
        try
        {
            if (connector != null)
                await client.ConnectAsync(await connector(host, port, cancellationToken), host, port, SecureSocketOptions.None, cancellationToken);
            else
                await client.ConnectAsync(host, port, port is 465 or 993 ? SecureSocketOptions.SslOnConnect : SecureSocketOptions.StartTls, cancellationToken);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            client.Dispose();
            throw new EInvoiceMailboxException(EInvoiceMailboxFailure.Unreachable, server, e);
        }
    }

    private async Task LoginAsync(MailService client, string server, CancellationToken cancellationToken)
    {
        try
        {
            await client.AuthenticateAsync(Account.Login, Account.Password, cancellationToken);
        }
        catch (Exception e) when (e is AuthenticationException or SmtpCommandException or ImapCommandException)
        {
            client.Dispose();
            throw new EInvoiceMailboxException(EInvoiceMailboxFailure.LoginRefused, server, e);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            client.Dispose();
            throw new EInvoiceMailboxException(EInvoiceMailboxFailure.Unreachable, server, e);
        }
    }

    private static string DomainOf(string address)
    {
        var at = address.LastIndexOf('@');
        return at < 0 ? "localhost" : address[(at + 1)..].Trim();
    }

    /// <summary>Forgets every downloaded mail, for tests that reuse a mailbox name.</summary>
    internal static void ForgetAll() => Seen.Clear();
}
