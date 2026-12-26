namespace ArgoBooks.Core.Models;

/// <summary>Per-company mobile sync settings. Persisted in appSettings.json inside the .argo file.</summary>
public class MobileSyncSettings
{
    [JsonPropertyName("enabled")] public bool Enabled { get; set; }
    [JsonPropertyName("companyUid")] public string? CompanyUid { get; set; }
    [JsonPropertyName("syncKey")] public string? SyncKeyBase64 { get; set; }
    [JsonPropertyName("notifyOnCapture")] public bool NotifyOnCapture { get; set; } = true;
    [JsonPropertyName("lastSyncTime")] public DateTime? LastSyncTime { get; set; }

    /// <summary>The 32 random bytes that prove to the server this file owns the company's sync data; never given to a phone, so a revoked phone can't act as the owner.</summary>
    [JsonPropertyName("ownerSecret")] public string? OwnerSecretBase64 { get; set; }

    /// <summary>A GUID naming this file's line of saves; Save As starts a new one, so a copy's revisions are never compared with the original's.</summary>
    [JsonPropertyName("lineageId")] public string? LineageId { get; set; }

    /// <summary>Counts the saves of this file, so the phone and the server can tell an older copy from the current one.</summary>
    [JsonPropertyName("syncRevision")] public long SyncRevision { get; set; }

    /// <summary>The content hash of the last snapshot uploaded, so an unchanged snapshot isn't sent again.</summary>
    [JsonPropertyName("lastUploadedSnapshotHash")] public string? LastUploadedSnapshotHash { get; set; }

    /// <summary>Whether this copy of the file books what the phone sends; the user turns it off for a copy that shouldn't, such as an archive.</summary>
    [JsonPropertyName("receiveOnThisCopy")] public bool ReceiveOnThisCopy { get; set; } = true;

    [JsonIgnore] public bool IsConfigured => Enabled && !string.IsNullOrEmpty(CompanyUid) && !string.IsNullOrEmpty(SyncKeyBase64);
}
