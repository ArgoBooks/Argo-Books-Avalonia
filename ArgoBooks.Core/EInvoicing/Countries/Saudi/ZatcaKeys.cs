using System.Text;
using ArgoBooks.Core.EInvoicing.Records;
using Org.BouncyCastle.Asn1;
using Org.BouncyCastle.Asn1.Pkcs;
using Org.BouncyCastle.Asn1.Sec;
using Org.BouncyCastle.Asn1.X509;
using Org.BouncyCastle.Crypto;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Operators;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Pkcs;
using Org.BouncyCastle.Security;
using Org.BouncyCastle.X509;

namespace ArgoBooks.Core.EInvoicing.Saudi;

/// <summary>What the unit's certificate request tells ZATCA (Technical Guidelines 3.2, the SDK's csr-config fields).</summary>
public sealed record ZatcaRequestDetails(
    string CommonName,
    string SerialNumber,
    string VatNumber,
    string OrganizationUnit,
    string OrganizationName,
    string InvoiceType,
    string Location,
    string Industry,
    EInvoiceEnvironment Environment);

/// <summary>A certificate ZATCA issued, read for what the stamp and QR code need.</summary>
public sealed record ZatcaCertificate(
    string Base64,
    string IssuerName,
    string SerialNumber,
    byte[] PublicKey,
    byte[] Signature,
    DateTime NotBefore,
    DateTime NotAfter);

/// <summary>The unit's secp256k1 key pair, its certificate request and the certificates ZATCA sends back.</summary>
public static class ZatcaKeys
{
    private static readonly DerObjectIdentifier Curve = SecObjectIdentifiers.SecP256k1;
    private static readonly DerObjectIdentifier TemplateName = new("1.3.6.1.4.1.311.20.2");
    private static readonly DerObjectIdentifier RegisteredAddress = new("2.5.4.26");
    private static readonly DerObjectIdentifier OrganizationIdentifier = new("2.5.4.97");

    /// <summary>Makes a new key pair on this computer and returns the private key as base64 PKCS#8, which never leaves the company file.</summary>
    public static string NewPrivateKey()
    {
        var generator = new ECKeyPairGenerator();
        generator.Init(new ECKeyGenerationParameters(Curve, new SecureRandom()));
        var pair = generator.GenerateKeyPair();
        return Convert.ToBase64String(PrivateKeyInfoFactory.CreatePrivateKeyInfo(pair.Private).GetEncoded());
    }

    public static ECPrivateKeyParameters PrivateKey(string pkcs8) =>
        (ECPrivateKeyParameters)PrivateKeyFactory.CreateKey(Convert.FromBase64String(pkcs8));

    private static ECPublicKeyParameters PublicKeyOf(ECPrivateKeyParameters key) =>
        new("EC", key.Parameters.G.Multiply(key.D).Normalize(), Curve);

    /// <summary>The PKCS#10 request, PEM text, signed with the unit's key and carrying ZATCA's template name and the unit's details.</summary>
    public static string CertificateRequest(string privateKey, ZatcaRequestDetails details)
    {
        var key = PrivateKey(privateKey);
        var subject = Name(
            (X509Name.C, "SA"),
            (X509Name.OU, details.OrganizationUnit),
            (X509Name.O, details.OrganizationName),
            (X509Name.CN, details.CommonName),
            (OrganizationIdentifier, details.VatNumber));
        var unit = Name(
            (X509Name.Surname, details.SerialNumber),
            (X509Name.UID, details.VatNumber),
            (X509Name.T, details.InvoiceType),
            (RegisteredAddress, details.Location),
            (X509Name.BusinessCategory, details.Industry));

        var extensions = new X509ExtensionsGenerator();
        extensions.AddExtension(TemplateName, false, new DerPrintableString(TemplateFor(details.Environment)));
        extensions.AddExtension(X509Extensions.SubjectAlternativeName, false,
            new GeneralNames(new GeneralName(GeneralName.DirectoryName, unit)));
        var attributes = new DerSet(new AttributePkcs(PkcsObjectIdentifiers.Pkcs9AtExtensionRequest, new DerSet(extensions.Generate())));

        var request = new Pkcs10CertificationRequest(new Asn1SignatureFactory("SHA256WITHECDSA", key), subject, PublicKeyOf(key), attributes);
        return Pem("CERTIFICATE REQUEST", request.GetEncoded());
    }

    /// <summary>The certificate template ZATCA's CA issues from: simulation certificates have their own.</summary>
    public static string TemplateFor(EInvoiceEnvironment environment) =>
        environment == EInvoiceEnvironment.Test ? "PREZATCA-Code-Signing" : "ZATCA-Code-Signing";

    /// <summary>Reads the binarySecurityToken ZATCA answers with: base64 of the certificate's own base64 text.</summary>
    public static ZatcaCertificate FromToken(string binarySecurityToken) =>
        Read(Encoding.ASCII.GetString(Convert.FromBase64String(binarySecurityToken.Trim())));

    /// <summary>Reads a certificate from its base64 DER text, the form ds:X509Certificate holds.</summary>
    public static ZatcaCertificate Read(string base64)
    {
        var text = new string(base64.Where(c => !char.IsWhiteSpace(c)).ToArray());
        var certificate = new X509CertificateParser().ReadCertificate(Convert.FromBase64String(text));
        return new ZatcaCertificate(
            text,
            IssuerName(certificate.IssuerDN),
            certificate.SerialNumber.ToString(),
            certificate.CertificateStructure.SubjectPublicKeyInfo.GetEncoded(),
            certificate.GetSignature(),
            certificate.NotBefore.ToUniversalTime(),
            certificate.NotAfter.ToUniversalTime());
    }

    /// <summary>The certificate's public key as the unit's own key would give it, to check a certificate belongs to the key kept.</summary>
    public static byte[] PublicKeyInfo(string privateKey) =>
        SubjectPublicKeyInfoFactory.CreateSubjectPublicKeyInfo(PublicKeyOf(PrivateKey(privateKey))).GetEncoded();

    /// <summary>ECDSA over SHA-256 of the given bytes, DER encoded, as the stamp's SignatureValue takes it.</summary>
    public static byte[] Sign(string privateKey, byte[] content)
    {
        ISigner signer = SignerUtilities.GetSigner("SHA256withECDSA");
        signer.Init(true, PrivateKey(privateKey));
        signer.BlockUpdate(content, 0, content.Length);
        return signer.GenerateSignature();
    }

    public static bool Verify(byte[] publicKeyInfo, byte[] content, byte[] signature)
    {
        var signer = SignerUtilities.GetSigner("SHA256withECDSA");
        signer.Init(false, PublicKeyFactory.CreateKey(publicKeyInfo));
        signer.BlockUpdate(content, 0, content.Length);
        return signer.VerifySignature(signature);
    }

    /// <summary>The issuer as ZATCA's samples write X509IssuerName: most specific part first, parts joined by a comma and a space.</summary>
    private static string IssuerName(X509Name issuer)
    {
        var oids = issuer.GetOidList();
        var values = issuer.GetValueList();
        var parts = new List<string>();
        for (var i = oids.Count - 1; i >= 0; i--)
        {
            var symbol = X509Name.DefaultSymbols.TryGetValue(oids[i], out var s) ? s : oids[i].Id;
            parts.Add($"{symbol}={values[i]}");
        }
        return string.Join(", ", parts);
    }

    private static X509Name Name(params (DerObjectIdentifier Oid, string Value)[] parts)
    {
        var kept = parts.Where(p => !string.IsNullOrWhiteSpace(p.Value)).ToList();
        return new X509Name(kept.Select(p => p.Oid).ToList(), kept.ToDictionary(p => p.Oid, p => p.Value.Trim()));
    }

    private static string Pem(string label, byte[] der)
    {
        var base64 = Convert.ToBase64String(der);
        var text = new StringBuilder($"-----BEGIN {label}-----\n");
        for (var i = 0; i < base64.Length; i += 64)
            text.Append(base64, i, Math.Min(64, base64.Length - i)).Append('\n');
        return text.Append($"-----END {label}-----\n").ToString();
    }
}
