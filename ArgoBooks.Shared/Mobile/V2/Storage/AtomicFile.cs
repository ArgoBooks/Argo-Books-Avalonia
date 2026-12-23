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
            File.Move(temp, path, overwrite: true);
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
            File.Move(temp, destination, overwrite: true);
        }
        catch
        {
            TryDelete(temp);
            throw;
        }
    }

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
        foreach (var file in Directory.EnumerateFiles(directory, "*" + TempMarker + "*"))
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

    private static string TempPathFor(string path) => path + TempMarker + Guid.NewGuid().ToString("N")[..8];
}
