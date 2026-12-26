using System.IO.Pipes;
using System.Text;
using ArgoBooks.Core.Services;

namespace ArgoBooks.Services;

/// <summary>Hands an argobooks:// link from a second launch to the copy already running, over a named pipe.</summary>
public static class AppLinkForwarder
{
    private static string DefaultPipeName => $"ArgoBooks.Links.{Environment.UserName}";

    /// <summary>Sends the link to a running copy; false when none answers within half a second. Tests pass their own pipe name so they never reach a copy the owner has open.</summary>
    public static bool TryForward(string link, string? pipeName = null)
    {
        try
        {
            using var client = new NamedPipeClientStream(".", pipeName ?? DefaultPipeName, PipeDirection.Out);
            client.Connect(500);
            using var writer = new StreamWriter(client, new UTF8Encoding(false));
            writer.Write(link);
            writer.Flush();
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Starts listening for forwarded links on a background thread; stops when the token is cancelled.</summary>
    public static void Listen(Action<AppLink> onLink, CancellationToken ct, string? pipeName = null)
    {
        // A background thread so a listener blocked in a wait never keeps the process alive at exit.
        new Thread(() => ListenLoop(onLink, ct, pipeName ?? DefaultPipeName)) { IsBackground = true, Name = "AppLinkListener" }.Start();
    }

    private static void ListenLoop(Action<AppLink> onLink, CancellationToken ct, string pipeName)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                using var server = new NamedPipeServerStream(pipeName, PipeDirection.In, 1,
                    PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
                server.WaitForConnectionAsync(ct).GetAwaiter().GetResult();

                using var reader = new StreamReader(server, Encoding.UTF8);
                var text = reader.ReadToEndAsync(ct).GetAwaiter().GetResult();
                if (AppLink.Parse(text) is { } link)
                    onLink(link);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch
            {
                // A client that vanished mid-write, or a pipe another copy holds, only costs this one link; wait before retrying.
                try
                {
                    if (ct.WaitHandle.WaitOne(500))
                        return;
                }
                catch (ObjectDisposedException)
                {
                    // The owner disposed its token source, so nobody is listening for links any more.
                    return;
                }
            }
        }
    }
}
