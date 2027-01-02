using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Security.Cryptography.Xml;
using System.Xml;
using System.Xml.Linq;

namespace ArgoBooks.Core.EInvoicing.Brazilian;

/// <summary>
/// Signs a DPS or an event request with the business's ICP-Brasil certificate: an enveloped XMLDSig over the Id'd element,
/// canonicalized with C14N 1.0 and signed with RSA-SHA1, as the NFS-e integration manual specifies.
/// </summary>
public static class NfseSigning
{
    public const string SignatureMethod = SignedXml.XmlDsigRSASHA1Url;
    public const string DigestMethod = SignedXml.XmlDsigSHA1Url;

    /// <summary>The certificate with its private key, or null when there is no file, the password is wrong or it can't sign.</summary>
    public static X509Certificate2? Load(byte[]? file, string? password)
    {
        if (file is not { Length: > 0 })
            return null;
        try
        {
            // macOS cannot load a key that is never written to its keychain.
            var flags = OperatingSystem.IsMacOS() ? X509KeyStorageFlags.DefaultKeySet : X509KeyStorageFlags.EphemeralKeySet;
            var certificate = X509CertificateLoader.LoadPkcs12(file, password, flags);
            using var key = certificate.GetRSAPrivateKey();
            if (key != null)
                return certificate;
            certificate.Dispose();
            return null;
        }
        catch (CryptographicException)
        {
            return null;
        }
    }

    /// <summary>The document with its signature added after the signed element, as UTF-8 text with the XML declaration.</summary>
    public static string Sign(XDocument document, X509Certificate2 certificate)
    {
        var xml = new XmlDocument { PreserveWhitespace = true };
        xml.LoadXml(document.Root!.ToString(SaveOptions.DisableFormatting));
        var root = xml.DocumentElement!;
        var target = root.ChildNodes.OfType<XmlElement>().First();

        using var key = certificate.GetRSAPrivateKey() ?? throw new CryptographicException("The e-CNPJ certificate has no private key.");
        var signed = new SignedXml(xml) { SigningKey = key };
        signed.SignedInfo!.CanonicalizationMethod = SignedXml.XmlDsigC14NTransformUrl;
        signed.SignedInfo.SignatureMethod = SignatureMethod;
        var reference = new Reference("#" + target.GetAttribute("Id")) { DigestMethod = DigestMethod };
        reference.AddTransform(new XmlDsigEnvelopedSignatureTransform());
        reference.AddTransform(new XmlDsigC14NTransform());
        signed.AddReference(reference);
        var keyInfo = new KeyInfo();
        keyInfo.AddClause(new KeyInfoX509Data(certificate));
        signed.KeyInfo = keyInfo;
        signed.ComputeSignature();
        root.AppendChild(xml.ImportNode(signed.GetXml(), true));
        return "<?xml version=\"1.0\" encoding=\"UTF-8\"?>" + root.OuterXml;
    }

    /// <summary>Whether a signed document's signature checks out against the certificate it carries.</summary>
    public static bool Verify(string signedXml)
    {
        var xml = new XmlDocument { PreserveWhitespace = true };
        xml.LoadXml(signedXml);
        if (xml.GetElementsByTagName("Signature", SignedXml.XmlDsigNamespaceUrl).OfType<XmlElement>().FirstOrDefault() is not { } signature)
            return false;
        var signed = new SignedXml(xml);
        signed.LoadXml(signature);
        return signed.CheckSignature();
    }
}
