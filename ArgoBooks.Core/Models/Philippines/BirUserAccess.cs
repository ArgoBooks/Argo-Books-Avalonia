using System.Text.Json.Serialization;

namespace ArgoBooks.Core.Models.Philippines;

/// <summary>How a person signs in to a company that keeps its BIR books in Argo Books: their password, kept only as a salted hash, and what the sign-in rules have recorded about them.</summary>
public sealed class BirUserAccess
{
    /// <summary>True for someone who may add people, change their roles and set their passwords.</summary>
    [JsonPropertyName("isAdmin")]
    public bool IsAdmin { get; set; }

    /// <summary>The PBKDF2-SHA256 hash of the password, in Base64.</summary>
    [JsonPropertyName("passwordHash")]
    public string PasswordHash { get; set; } = string.Empty;

    [JsonPropertyName("salt")]
    public string Salt { get; set; } = string.Empty;

    [JsonPropertyName("iterations")]
    public int Iterations { get; set; }

    /// <summary>When the password was set, in UTC, which starts its 30 days.</summary>
    [JsonPropertyName("passwordSetOn")]
    public DateTime PasswordSetOn { get; set; }

    /// <summary>True when an admin set the password, so the person chooses their own at their next sign-in.</summary>
    [JsonPropertyName("mustChangePassword")]
    public bool MustChangePassword { get; set; }

    /// <summary>Wrong passwords in a row since the last right one.</summary>
    [JsonPropertyName("failedSignIns")]
    public int FailedSignIns { get; set; }

    /// <summary>When too many wrong passwords locked the user, in UTC.</summary>
    [JsonPropertyName("lockedOn")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? LockedOn { get; set; }

    [JsonPropertyName("lastSignedInOn")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? LastSignedInOn { get; set; }

    /// <summary>The session open now, saved in the company file so a second computer that opens it sees the user is already signed in.</summary>
    [JsonPropertyName("session")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public BirSession? Session { get; set; }
}

/// <summary>Where and since when a user is signed in.</summary>
public sealed class BirSession
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    /// <summary>The name of the computer the user signed in on.</summary>
    [JsonPropertyName("computer")]
    public string Computer { get; set; } = string.Empty;

    [JsonPropertyName("since")]
    public DateTime Since { get; set; }
}
