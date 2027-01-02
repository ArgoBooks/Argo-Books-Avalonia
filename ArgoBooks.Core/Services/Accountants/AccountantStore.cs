using System.Text;
using ArgoBooks.Core.Models.Telemetry;

namespace ArgoBooks.Core.Services.Accountants;

/// <summary>Keeps accountant mode's state in the accountant's settings folder, never in a client's file, encrypted with this computer's key.</summary>
public sealed class AccountantStore(IEncryptionService encryption, Func<string> machineKey, string filePath, IErrorLogger? errorLogger = null)
{
    public const string FileName = "accountant.dat";

    private readonly SemaphoreSlim _writeLock = new(1, 1);

    public string FilePath { get; } = filePath;

    private sealed class Envelope
    {
        [JsonPropertyName("salt")]
        public string Salt { get; init; } = string.Empty;

        [JsonPropertyName("iv")]
        public string Iv { get; init; } = string.Empty;

        [JsonPropertyName("data")]
        public string Data { get; init; } = string.Empty;
    }

    /// <summary>The saved state, or an empty one when there is none or it was written on another computer.</summary>
    public AccountantState Load()
    {
        try
        {
            if (!File.Exists(FilePath))
                return new AccountantState();

            var envelope = JsonSerializer.Deserialize<Envelope>(File.ReadAllText(FilePath));
            if (envelope == null || envelope.Data.Length == 0)
                return new AccountantState();

            var plain = encryption.Decrypt(Convert.FromBase64String(envelope.Data), machineKey(), envelope.Salt, envelope.Iv);
            return JsonSerializer.Deserialize<AccountantState>(Encoding.UTF8.GetString(plain)) ?? new AccountantState();
        }
        catch (Exception ex)
        {
            errorLogger?.LogError(ex, ErrorCategory.License, "Failed to read the accountant client list");
            return new AccountantState();
        }
    }

    public async Task SaveAsync(AccountantState state)
    {
        var json = JsonSerializer.Serialize(state);
        var salt = encryption.GenerateSalt();
        var iv = encryption.GenerateIv();
        var data = encryption.Encrypt(Encoding.UTF8.GetBytes(json), machineKey(), salt, iv);
        var envelope = JsonSerializer.Serialize(new Envelope { Salt = salt, Iv = iv, Data = Convert.ToBase64String(data) });

        await _writeLock.WaitAsync();
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            // Written beside the real file and then moved over it, so a crash mid-write never leaves half a list.
            var temp = FilePath + ".tmp";
            await File.WriteAllTextAsync(temp, envelope);
            File.Move(temp, FilePath, overwrite: true);
        }
        finally
        {
            _writeLock.Release();
        }
    }
}
