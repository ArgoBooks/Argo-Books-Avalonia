using System.Text.Json;
using ArgoBooks.Mobile.UI.Platform;
using Foundation;

namespace ArgoBooks.Mobile.iOS.Services;

/// <summary>The folder the app shares with its widgets and share screen; it holds only the widget summary and files on their way in.</summary>
public static class AppGroup
{
    public const string Id = "group.com.argorobots.argobooks";

    // Batches the share screen began but never finished are cleared after this long.
    private static readonly TimeSpan AbandonedAfter = TimeSpan.FromHours(1);

    private static readonly Lazy<string?> FolderPath = new(() =>
        NSFileManager.DefaultManager.GetContainerUrl(Id)?.Path);

    private static readonly object Gate = new();

    /// <summary>The shared folder, or null in a build signed without the App Group, where widgets and sharing are off.</summary>
    public static string? Folder => FolderPath.Value;

    /// <summary>Moves every finished batch from the share screen into the app's own storage, checking each file on the way.</summary>
    public static IReadOnlyList<IncomingFile> TakeSharedFiles(string dataPath)
    {
        if (Folder is not { } folder)
            return [];
        var incoming = Path.Combine(folder, "incoming");
        if (!Directory.Exists(incoming))
            return [];

        var taken = new List<IncomingFile>();
        lock (Gate)
        {
            foreach (var batch in Directory.EnumerateDirectories(incoming).Order())
            {
                try
                {
                    var manifest = Path.Combine(batch, "manifest.json");
                    if (!File.Exists(manifest))
                    {
                        if (DateTime.UtcNow - Directory.GetCreationTimeUtc(batch) > AbandonedAfter)
                            Directory.Delete(batch, recursive: true);
                        continue;
                    }

                    var entries = JsonSerializer.Deserialize<List<ShareEntry>>(File.ReadAllText(manifest)) ?? [];
                    var sources = entries
                        .Select(e => (Path: Path.Combine(batch, Path.GetFileName(e.File)), Name: (string?)e.Name))
                        .Where(e => File.Exists(e.Path))
                        .ToList();
                    if (sources.Count > 0)
                        taken.AddRange(IosIncomingFiles.CopyAll(sources, IncomingFileRules.NewBatchFolder(dataPath, "shared")));
                    Directory.Delete(batch, recursive: true);
                }
                catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
                {
                    Log.Warn($"Shared files could not be taken in: {ex.Message}");
                }
            }
        }
        return taken;
    }

    // What the share screen writes for each file: the file's name in the batch folder and the name it had in the other app.
    private sealed record ShareEntry(string File, string? Name);
}
