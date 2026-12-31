using System.Buffers.Text;
using System.Globalization;
using System.Text.Json.Nodes;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Services.Accountants;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;

namespace ArgoBooks.Core.Services.Accountant;

/// <summary>What checking a plan pass found.</summary>
public enum PlanPassStatus
{
    Valid,

    /// <summary>This build has no key to check passes with.</summary>
    NotConfigured,

    /// <summary>There is no pass, or it is not in the pass format.</summary>
    Malformed,

    /// <summary>The signature is not Argo's, so the pass was made or changed by someone else.</summary>
    BadSignature,

    /// <summary>The pass names another company's books.</summary>
    OtherCompany,

    /// <summary>The pass ran out.</summary>
    Expired
}

/// <summary>A checked plan pass: whether it holds, and the plan and date it names when it could be read.</summary>
public sealed record PlanPassResult(PlanPassStatus Status, string? Plan = null, DateTime? ValidUntil = null)
{
    public bool IsValid => Status == PlanPassStatus.Valid;
}

/// <summary>Reads the plan pass an accountant's copy carries in its manifest, or a company file in its settings, for the accountant licence's plan for each company.</summary>
public sealed class SignedPlanPassReader(string? publicKeyBase64 = null) : IPlanPassReader
{
    public string? ValidPlan(CompanyData data, DateTime nowUtc)
    {
        var copy = data.Settings.AccountantBooks?.Copy;
        var result = copy != null
            ? PlanPass.Check(copy.PlanPass, copy.CompanyId, nowUtc.Date, publicKeyBase64)
            : PlanPass.Check(data.Settings.PlanPass, data.Settings.CompanyId, nowUtc.Date, publicKeyBase64);
        return result.IsValid ? result.Plan : null;
    }
}

/// <summary>The plan pass the licence check returns for a Premium company: its ID, plan and valid-until date signed by Argo with Ed25519, written as base64url(payload JSON) "." base64url(signature of those bytes).</summary>
public static class PlanPass
{
    public const int CurrentVersion = 1;

#if DEBUG
    // Debug builds talk to dev.argorobots.com, so they check passes against its key.
    private const string PublicKeyBase64 = "n5PgwaVPMS3Kq4VsVclEy8TEYVUPXF+zqLumql240fo=";
#else
    // Release builds talk to argorobots.com, so they check passes against its key.
    private const string PublicKeyBase64 = "sqMtOUVN4/TBNqIjrGRE9NnB5K+LHod1uMJ9deKnyDI=";
#endif

    /// <summary>Whether this build has a key to check plan passes with.</summary>
    public static bool IsConfigured => PublicKeyBase64.Length > 0;

    /// <summary>Checks a pass for the company with <paramref name="companyId"/> on <paramref name="today"/>; a test passes its own <paramref name="publicKeyBase64"/>.</summary>
    public static PlanPassResult Check(string? pass, string? companyId, DateTime today, string? publicKeyBase64 = null)
    {
        var key = publicKeyBase64 ?? PublicKeyBase64;
        if (key.Length == 0)
            return new PlanPassResult(PlanPassStatus.NotConfigured);
        if (Parse(pass) is not { } parsed)
            return new PlanPassResult(PlanPassStatus.Malformed);

        byte[] publicKey;
        try
        {
            publicKey = Convert.FromBase64String(key.Trim());
        }
        catch (FormatException)
        {
            return new PlanPassResult(PlanPassStatus.NotConfigured);
        }
        if (publicKey.Length != 32 || parsed.Signature.Length != 64)
            return new PlanPassResult(PlanPassStatus.BadSignature);

        var verifier = new Ed25519Signer();
        verifier.Init(false, new Ed25519PublicKeyParameters(publicKey, 0));
        verifier.BlockUpdate(parsed.Payload, 0, parsed.Payload.Length);
        if (!verifier.VerifySignature(parsed.Signature))
            return new PlanPassResult(PlanPassStatus.BadSignature);

        var plan = BookCollection.Text(parsed.Json["plan"]);
        var validUntil = ValidUntil(parsed.Json);
        if (string.IsNullOrEmpty(companyId) || !string.Equals(BookCollection.Text(parsed.Json["companyId"]), companyId, StringComparison.OrdinalIgnoreCase))
            return new PlanPassResult(PlanPassStatus.OtherCompany, plan, validUntil);
        if (validUntil is not { } until || today.Date > until)
            return new PlanPassResult(PlanPassStatus.Expired, plan, validUntil);
        return new PlanPassResult(PlanPassStatus.Valid, plan, validUntil);
    }

    /// <summary>The plan a pass names, read without checking it, for showing before a copy is opened.</summary>
    public static string? PlanOf(string? pass) => Parse(pass) is { } parsed ? BookCollection.Text(parsed.Json["plan"]) : null;

    /// <summary>Writes a pass signed with <paramref name="privateKey"/>, the way the server does, for tests.</summary>
    internal static string Sign(JsonObject payload, Ed25519PrivateKeyParameters privateKey)
    {
        var bytes = System.Text.Encoding.UTF8.GetBytes(payload.ToJsonString());
        var signer = new Ed25519Signer();
        signer.Init(true, privateKey);
        signer.BlockUpdate(bytes, 0, bytes.Length);
        return Base64Url.EncodeToString(bytes) + "." + Base64Url.EncodeToString(signer.GenerateSignature());
    }

    private static (byte[] Payload, byte[] Signature, JsonObject Json)? Parse(string? pass)
    {
        if (string.IsNullOrWhiteSpace(pass))
            return null;
        var parts = pass.Trim().Split('.');
        if (parts.Length != 2)
            return null;
        try
        {
            var payload = Base64Url.DecodeFromChars(parts[0]);
            var signature = Base64Url.DecodeFromChars(parts[1]);
            return JsonNode.Parse(payload) is JsonObject json ? (payload, signature, json) : null;
        }
        catch (Exception ex) when (ex is FormatException or JsonException)
        {
            return null;
        }
    }

    private static DateTime? ValidUntil(JsonObject json) =>
        BookCollection.Text(json["validUntil"]) is { } text
        && DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var until)
            ? until.Date
            : null;
}
