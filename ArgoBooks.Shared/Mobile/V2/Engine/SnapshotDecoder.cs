using System.Text.Json;
using ArgoBooks.Shared.Sync;
using ArgoBooks.Shared.Sync.V2;

namespace ArgoBooks.Shared.Mobile.V2.Engine;

internal enum IncomingKind
{
    // Opened, parsed and meant for this company.
    Usable,

    // Written by a version of Argo Books on the computer that predates sync v2.
    FromOldComputer,

    // Sealed with a sync key this phone doesn't have.
    OtherKey,

    // Written in a schema newer than this app reads.
    NewerSchema,

    // Damaged, tampered with, or not this company's books.
    Unreadable
}

// A copy of the books from the server after opening, with the JSON kept so the cache stores exactly what arrived.
internal sealed record IncomingBooks(IncomingKind Kind, PhoneSnapshot? Snapshot = null, byte[]? Json = null,
    SnapCapabilities? Capabilities = null, string? Detail = null);

// Opens a snapshot ciphertext off the UI thread and sorts out what the phone can do with it.
internal static class SnapshotDecoder
{
    public static IncomingBooks Decode(string ciphertext, string syncKeyBase64, string companyUid)
    {
        if (!SyncEnvelope.IsV2(ciphertext))
            return new IncomingBooks(IncomingKind.FromOldComputer, Detail: "The books came from a version before sync v2.");

        byte[] json;
        try
        {
            json = SyncEnvelope.Open(ciphertext, syncKeyBase64, new EnvelopeExpectation(EnvelopeKinds.Snapshot, companyUid));
        }
        catch (EnvelopeException ex) when (ex.Code == EnvelopeException.KeyMismatch)
        {
            return new IncomingBooks(IncomingKind.OtherKey, Detail: ex.Message);
        }
        catch (EnvelopeException ex)
        {
            return new IncomingBooks(IncomingKind.Unreadable, Detail: ex.Code + ": " + ex.Message);
        }
        catch (ArgumentException ex)
        {
            return new IncomingBooks(IncomingKind.OtherKey, Detail: ex.Message);
        }

        int? schema;
        SnapCapabilities? capabilities;
        try
        {
            (schema, capabilities) = PeekSchema(json);
        }
        catch (JsonException ex)
        {
            return new IncomingBooks(IncomingKind.Unreadable, Detail: ex.Message);
        }

        // The schema is read before the whole parse because a newer schema may not parse at all, and that must read as "update the app".
        if (schema is null or < 2)
            return new IncomingBooks(IncomingKind.FromOldComputer, Detail: "The books have no v2 schema.");
        if (schema > PhoneSnapshot.CurrentSchema)
            return new IncomingBooks(IncomingKind.NewerSchema, Capabilities: capabilities, Detail: $"Schema {schema} is newer than this app reads.");

        PhoneSnapshot snapshot;
        try
        {
            snapshot = SyncJson.Deserialize<PhoneSnapshot>(json);
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException or InvalidOperationException)
        {
            return new IncomingBooks(IncomingKind.Unreadable, Detail: ex.Message);
        }

        if (string.IsNullOrWhiteSpace(snapshot.LineageId))
            return new IncomingBooks(IncomingKind.Unreadable, Detail: "The books have no lineage.");
        if (!string.IsNullOrEmpty(snapshot.Company.Uid) && !string.Equals(snapshot.Company.Uid, companyUid, StringComparison.Ordinal))
            return new IncomingBooks(IncomingKind.Unreadable, Detail: "The books belong to another company.");

        return new IncomingBooks(IncomingKind.Usable, snapshot, json, snapshot.Capabilities);
    }

    private static (int? Schema, SnapCapabilities? Capabilities) PeekSchema(byte[] json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
            throw new JsonException("The books aren't a JSON object.");

        int? schema = root.TryGetProperty("schema", out var s) && s.ValueKind == JsonValueKind.Number && s.TryGetInt32(out var n) ? n : null;
        SnapCapabilities? capabilities = null;
        if (root.TryGetProperty("capabilities", out var c) && c.ValueKind == JsonValueKind.Object)
        {
            try
            {
                capabilities = c.Deserialize<SnapCapabilities>(SyncJson.Options);
            }
            catch (JsonException)
            {
                capabilities = null;
            }
        }

        return (schema, capabilities);
    }
}
