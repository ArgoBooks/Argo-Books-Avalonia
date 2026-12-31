using System.Text;
using System.Threading.Channels;
using MimeKit;

namespace ArgoBooks.Tests.EInvoicing.Italian;

/// <summary>One end of an in-memory connection: what one side writes, the other reads.</summary>
internal sealed class MemoryDuplexStream(ChannelReader<byte[]> input, ChannelWriter<byte[]> output) : Stream
{
    private byte[] _buffer = [];
    private int _offset;

    public static (MemoryDuplexStream Client, MemoryDuplexStream Server) Pair()
    {
        var toServer = Channel.CreateUnbounded<byte[]>();
        var toClient = Channel.CreateUnbounded<byte[]>();
        return (new MemoryDuplexStream(toClient.Reader, toServer.Writer), new MemoryDuplexStream(toServer.Reader, toClient.Writer));
    }

    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => true;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

    public override int Read(byte[] buffer, int offset, int count) => ReadAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();

    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

    public override async ValueTask<int> ReadAsync(Memory<byte> destination, CancellationToken cancellationToken = default)
    {
        while (_offset >= _buffer.Length)
        {
            if (!await input.WaitToReadAsync(cancellationToken))
                return 0;
            if (input.TryRead(out var next))
            {
                _buffer = next;
                _offset = 0;
            }
        }

        var count = Math.Min(destination.Length, _buffer.Length - _offset);
        _buffer.AsMemory(_offset, count).CopyTo(destination);
        _offset += count;
        return count;
    }

    public override void Write(byte[] buffer, int offset, int count) => output.TryWrite(buffer.AsSpan(offset, count).ToArray());

    public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
    {
        Write(buffer, offset, count);
        return Task.CompletedTask;
    }

    public override ValueTask WriteAsync(ReadOnlyMemory<byte> source, CancellationToken cancellationToken = default)
    {
        output.TryWrite(source.ToArray());
        return ValueTask.CompletedTask;
    }

    public override void Flush() { }
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        output.TryComplete();
        base.Dispose(disposing);
    }
}

/// <summary>An in-process SMTP and IMAP server speaking just enough of each protocol for MailKit: login, send, list, search and fetch.</summary>
internal sealed class FakeMailServer
{
    public string User { get; set; } = "fatture@pec.rossidesign.it";
    public string Password { get; set; } = "Pec-Pass.2027";

    /// <summary>The inbox, UIDs 1, 2, 3 in order.</summary>
    public List<MimeMessage> Inbox { get; } = [];

    public List<(List<string> To, MimeMessage Message)> Sent { get; } = [];
    public List<string> Commands { get; } = [];
    public List<(string Host, int Port)> Connections { get; } = [];

    public Task<Stream> Connect(string host, int port, CancellationToken cancellationToken)
    {
        lock (Connections)
            Connections.Add((host, port));
        var (client, server) = MemoryDuplexStream.Pair();
        _ = Task.Run(() => port == 993 ? ImapAsync(server) : SmtpAsync(server), CancellationToken.None);
        return Task.FromResult<Stream>(client);
    }

    private async Task SmtpAsync(Stream stream)
    {
        await using var _ = stream;
        var reader = new LineReader(stream);
        await Write(stream, "220 fake.pec ESMTP ready\r\n");
        var to = new List<string>();
        while (await reader.ReadLineAsync() is { } line)
        {
            Log("SMTP " + (line.StartsWith("AUTH", StringComparison.OrdinalIgnoreCase) ? "AUTH" : line));
            var command = line.Split(' ', 2)[0].ToUpperInvariant();
            switch (command)
            {
                case "EHLO" or "HELO":
                    await Write(stream, "250-fake.pec\r\n250-AUTH PLAIN\r\n250 8BITMIME\r\n");
                    break;
                case "AUTH":
                    var parts = line.Split(' ');
                    var token = parts.Length > 2 ? parts[2] : null;
                    if (token == null)
                    {
                        await Write(stream, "334 \r\n");
                        token = await reader.ReadLineAsync();
                    }
                    var plain = Encoding.UTF8.GetString(Convert.FromBase64String(token ?? string.Empty)).Split('\0');
                    await Write(stream, plain.Length == 3 && plain[1] == User && plain[2] == Password
                        ? "235 2.7.0 Authentication successful\r\n"
                        : "535 5.7.8 Authentication credentials invalid\r\n");
                    break;
                case "MAIL":
                    to = [];
                    await Write(stream, "250 2.1.0 Ok\r\n");
                    break;
                case "RCPT":
                    to.Add(line[(line.IndexOf('<') + 1)..line.IndexOf('>')]);
                    await Write(stream, "250 2.1.5 Ok\r\n");
                    break;
                case "DATA":
                    await Write(stream, "354 End data with <CR><LF>.<CR><LF>\r\n");
                    var data = new StringBuilder();
                    while (await reader.ReadLineAsync() is { } dataLine && dataLine != ".")
                        data.Append(dataLine.StartsWith("..", StringComparison.Ordinal) ? dataLine[1..] : dataLine).Append("\r\n");
                    var message = await MimeMessage.LoadAsync(new MemoryStream(Encoding.Latin1.GetBytes(data.ToString())));
                    lock (Sent)
                        Sent.Add((to, message));
                    await Write(stream, "250 2.0.0 Ok: queued\r\n");
                    break;
                case "QUIT":
                    await Write(stream, "221 2.0.0 Bye\r\n");
                    return;
                default:
                    await Write(stream, "250 2.0.0 Ok\r\n");
                    break;
            }
        }
    }

    private async Task ImapAsync(Stream stream)
    {
        await using var _ = stream;
        var reader = new LineReader(stream);
        await Write(stream, "* OK [CAPABILITY IMAP4rev1] Fake IMAP ready\r\n");
        while (await reader.ReadLineAsync() is { } line)
        {
            var parts = line.Split(' ', 3);
            var tag = parts[0];
            var command = parts.Length > 1 ? parts[1].ToUpperInvariant() : string.Empty;
            var rest = parts.Length > 2 ? parts[2] : string.Empty;
            if (command == "UID")
            {
                var inner = rest.Split(' ', 2);
                command = "UID " + inner[0].ToUpperInvariant();
                rest = inner.Length > 1 ? inner[1] : string.Empty;
            }
            Log("IMAP " + (command == "LOGIN" ? "LOGIN" : command));

            switch (command)
            {
                case "CAPABILITY":
                    await Write(stream, $"* CAPABILITY IMAP4rev1\r\n{tag} OK CAPABILITY completed\r\n");
                    break;
                case "LOGIN":
                    var args = Arguments(rest);
                    await Write(stream, args.Count == 2 && args[0] == User && args[1] == Password
                        ? $"{tag} OK [CAPABILITY IMAP4rev1] Logged in\r\n"
                        : $"{tag} NO [AUTHENTICATIONFAILED] Invalid credentials\r\n");
                    break;
                case "LIST":
                    await Write(stream, rest.Trim() == "\"\" \"\""
                        ? $"* LIST (\\Noselect) \"/\" \"\"\r\n{tag} OK LIST completed\r\n"
                        : $"* LIST (\\HasNoChildren) \"/\" INBOX\r\n{tag} OK LIST completed\r\n");
                    break;
                case "SELECT" or "EXAMINE":
                    await Write(stream, $"* FLAGS (\\Seen)\r\n* {Inbox.Count} EXISTS\r\n* 0 RECENT\r\n* OK [UIDVALIDITY 7] UIDs valid\r\n"
                                        + $"* OK [UIDNEXT {Inbox.Count + 1}] Predicted next UID\r\n{tag} OK [READ-ONLY] {command} completed\r\n");
                    break;
                case "UID SEARCH":
                    var uids = string.Join(' ', Enumerable.Range(1, Inbox.Count));
                    await Write(stream, $"* SEARCH {uids}\r\n{tag} OK SEARCH completed\r\n");
                    break;
                case "UID FETCH":
                    var uid = int.Parse(rest.Split(' ')[0]);
                    using (var buffer = new MemoryStream())
                    {
                        await Inbox[uid - 1].WriteToAsync(buffer);
                        var bytes = buffer.ToArray();
                        await Write(stream, $"* {uid} FETCH (UID {uid} BODY[] {{{bytes.Length}}}\r\n");
                        await stream.WriteAsync(bytes);
                        await Write(stream, $")\r\n{tag} OK FETCH completed\r\n");
                    }
                    break;
                case "LOGOUT":
                    await Write(stream, $"* BYE Logging out\r\n{tag} OK LOGOUT completed\r\n");
                    return;
                default:
                    await Write(stream, $"{tag} OK {command} completed\r\n");
                    break;
            }
        }
    }

    private void Log(string text)
    {
        lock (Commands)
            Commands.Add(text);
    }

    private static Task Write(Stream stream, string text) => stream.WriteAsync(Encoding.Latin1.GetBytes(text)).AsTask();

    private static List<string> Arguments(string text)
    {
        var result = new List<string>();
        var i = 0;
        while (i < text.Length)
        {
            if (text[i] == ' ')
            {
                i++;
                continue;
            }

            var value = new StringBuilder();
            if (text[i] == '"')
            {
                for (i++; i < text.Length && text[i] != '"'; i++)
                    value.Append(text[i] == '\\' ? text[++i] : text[i]);
                i++;
            }
            else
            {
                for (; i < text.Length && text[i] != ' '; i++)
                    value.Append(text[i]);
            }
            result.Add(value.ToString());
        }
        return result;
    }

    private sealed class LineReader(Stream stream)
    {
        private readonly byte[] _one = new byte[1];

        public async Task<string?> ReadLineAsync()
        {
            var line = new List<byte>();
            while (true)
            {
                if (await stream.ReadAsync(_one) == 0)
                    return line.Count == 0 ? null : Encoding.Latin1.GetString(line.ToArray());
                if (_one[0] == '\n')
                    return Encoding.Latin1.GetString(line.ToArray()).TrimEnd('\r');
                line.Add(_one[0]);
            }
        }
    }
}
