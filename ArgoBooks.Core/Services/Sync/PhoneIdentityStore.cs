using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using ArgoBooks.Shared.Sync;

namespace ArgoBooks.Core.Services.Sync;

/// <summary>The sync identity each company had on this computer, so a backup saved before sync v2 opens with the phones it had.</summary>
/// <param name="path">The file that holds it, in the app's own folder.</param>
public sealed class PhoneIdentityStore(string path)
{
    private readonly Lock _lock = new();
    private readonly Dictionary<string, (string Secret, string Lineage)> _written = new(StringComparer.Ordinal);

    /// <summary>The owner secret and lineage this computer last used for the company, or null when it has none it can open with this sync key.</summary>
    public (string Secret, string Lineage)? Recall(string companyUid, string syncKeyBase64)
    {
        lock (_lock)
        {
            if (!Read().TryGetValue(companyUid, out var entry) || string.IsNullOrEmpty(entry.Lineage))
                return null;
            return Open(entry, syncKeyBase64) is { Length: > 0 } secret ? (secret, entry.Lineage) : null;
        }
    }

    /// <summary>Keeps the company's identity for a later copy that has none, writing only when it changed.</summary>
    public void Remember(string companyUid, string syncKeyBase64, string secret, string lineage)
    {
        lock (_lock)
        {
            if (_written.TryGetValue(companyUid, out var last) && last == (secret, lineage))
                return;
            var all = Read();
            if (all.TryGetValue(companyUid, out var known) && known.Lineage == lineage && Open(known, syncKeyBase64) == secret)
            {
                _written[companyUid] = (secret, lineage);
                return;
            }

            all[companyUid] = new Entry { SealedSecret = SyncCrypto.Encrypt(Encoding.UTF8.GetBytes(secret), syncKeyBase64), Lineage = lineage };
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var temp = path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(all));
            File.Move(temp, path, overwrite: true);
            _written[companyUid] = (secret, lineage);
        }
    }

    // The secret is sealed with the company's sync key, so only a copy of the same company can open it.
    private static string? Open(Entry entry, string syncKeyBase64)
    {
        try
        {
            return Encoding.UTF8.GetString(SyncCrypto.Decrypt(entry.SealedSecret, syncKeyBase64));
        }
        catch (Exception)
        {
            return null;
        }
    }

    private Dictionary<string, Entry> Read()
    {
        try
        {
            return File.Exists(path)
                ? JsonSerializer.Deserialize<Dictionary<string, Entry>>(File.ReadAllText(path)) ?? new Dictionary<string, Entry>(StringComparer.Ordinal)
                : new Dictionary<string, Entry>(StringComparer.Ordinal);
        }
        catch (Exception)
        {
            return new Dictionary<string, Entry>(StringComparer.Ordinal);
        }
    }

    private sealed class Entry
    {
        [JsonPropertyName("secret")] public string SealedSecret { get; set; } = string.Empty;

        [JsonPropertyName("lineage")] public string Lineage { get; set; } = string.Empty;
    }
}
