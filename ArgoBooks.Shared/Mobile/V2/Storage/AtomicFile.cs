namespace ArgoBooks.Shared.Mobile.V2.Storage;

// Writes that never leave a half-written file: the bytes go to a temp file, reach the disk, then replace the real one in one rename.
internal static class AtomicFile
{
    public const string TempMarker = ".tmp-";

    // Lets a test stop a write after the temp file is on disk and before it replaces the real one, as a crash would.
    internal static readonly AsyncLocal<Action<string>?> BeforeReplace = new();

    public static void Write(string path, ReadOnlySpan<byte> bytes)
    {
        var temp = TempPathFor(path);
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920))
            {
                stream.Write(bytes);
                stream.Flush(flushToDisk: true);
            }

            BeforeReplace.Value?.Invoke(path);
            MoveFile(temp, path);
        }
        catch
        {
            TryDelete(temp);
            throw;
        }
    }

    public static void Copy(string source, string destination)
    {
        var temp = TempPathFor(destination);
        try
        {
            using (var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read, 81920))
            using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920))
            {
                input.CopyTo(output);
                output.Flush(flushToDisk: true);
            }

            BeforeReplace.Value?.Invoke(destination);
            MoveFile(temp, destination);
        }
        catch
        {
            TryDelete(temp);
            throw;
        }
    }

    // Replaces the destination if it is there.
    public static void MoveFile(string source, string destination) => Retry(() => File.Move(source, destination, overwrite: true));

    public static void MoveDirectory(string source, string destination) => Retry(() => Directory.Move(source, destination));

    public static byte[]? ReadOrNull(string path)
    {
        try
        {
            return File.ReadAllBytes(path);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
    }

    // Removes temp files a crash left behind; the real files beside them are whole.
    public static void DeleteTemps(string directory)
    {
        if (!Directory.Exists(directory))
            return;
        foreach (var file in Directory.GetFiles(directory, "*" + TempMarker + "*"))
            TryDelete(file);
    }

    public static bool IsTemp(string fileName) => fileName.Contains(TempMarker, StringComparison.Ordinal);

    public static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    // Virus scanners and the search indexer on Windows open a file just written for a moment, which blocks renaming it or its folder.
    private static void Retry(Action move)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                move();
                return;
            }
            catch (Exception ex) when (attempt < RetryDelaysMs.Length && IsBrieflyBlocked(ex))
            {
                Thread.Sleep(RetryDelaysMs[attempt]);
            }
        }
    }

    private static readonly int[] RetryDelaysMs = [10, 25, 50, 100, 200, 400, 500, 500];

    // Access denied, sharing violation and lock violation; a destination that already exists is not retried.
    private static bool IsBrieflyBlocked(Exception ex) =>
        ex is UnauthorizedAccessException || (ex is IOException && (ex.HResult & 0xFFFF) is 5 or 32 or 33);

    private static string TempPathFor(string path) => path + TempMarker + Guid.NewGuid().ToString("N")[..8];
}
