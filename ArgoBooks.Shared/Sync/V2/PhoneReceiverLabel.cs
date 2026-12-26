using System.Text.Json.Serialization;

namespace ArgoBooks.Shared.Sync.V2;

/// <summary>Which company file books what the phones send, sealed with the sync key so only the company's own devices can read it.</summary>
public sealed class PhoneReceiverLabel
{
    public const string EnvelopeId = "receiver";

    [JsonPropertyName("fileName")] public string FileName { get; set; } = string.Empty;

    [JsonPropertyName("computerName")] public string ComputerName { get; set; } = string.Empty;

    /// <summary>The file's full path, so the same computer can tell the file was moved or renamed.</summary>
    [JsonPropertyName("path")] public string Path { get; set; } = string.Empty;

    /// <summary>A one-way hash of the desktop install, never the install id itself.</summary>
    [JsonPropertyName("install")] public string InstallHash { get; set; } = string.Empty;

    [JsonPropertyName("lineageId")] public string? LineageId { get; set; }

    public string Seal(string syncKeyBase64, string companyUid) =>
        SyncEnvelope.Seal(SyncJson.Serialize(this), syncKeyBase64, new EnvelopeHeader(EnvelopeKinds.Receiver, EnvelopeId, companyUid, Gzip: false));

    /// <summary>The label, or null when it is missing or doesn't open with this key.</summary>
    public static PhoneReceiverLabel? Open(string? sealedLabel, string syncKeyBase64, string companyUid)
    {
        if (string.IsNullOrEmpty(sealedLabel))
            return null;
        try
        {
            var json = SyncEnvelope.Open(sealedLabel, syncKeyBase64, new EnvelopeExpectation(EnvelopeKinds.Receiver, companyUid, EnvelopeId));
            return SyncJson.Deserialize<PhoneReceiverLabel>(json);
        }
        catch (Exception ex) when (ex is EnvelopeException or System.Text.Json.JsonException or FormatException or ArgumentException)
        {
            return null;
        }
    }
}
