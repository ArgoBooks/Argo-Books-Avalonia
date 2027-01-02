using System.Globalization;
using System.Security.Cryptography;
using System.Security.Cryptography.Xml;
using System.Text;
using System.Xml;

namespace ArgoBooks.Core.EInvoicing.Saudi;

/// <summary>A signed document: its XML, its hash for the chain and the API, and the QR code it carries.</summary>
public sealed record ZatcaSigned(string Xml, string Hash, string SignatureValue, string Qr);

/// <summary>
/// The hash and the cryptographic stamp of the Technical Guidelines section 5.2: SHA-256 over the canonical XML without
/// the stamp, the QR code and cac:Signature, an ECDSA signature over that hash, and the XAdES properties that name the certificate.
/// </summary>
public static class ZatcaStamp
{
    private const string Ds = "http://www.w3.org/2000/09/xmldsig#";
    private const string Xades = "http://uri.etsi.org/01903/v1.3.2#";
    private const string Sha256 = "http://www.w3.org/2001/04/xmlenc#sha256";

    /// <summary>The invoice hash (section 8.1 of the research): base64 of the raw SHA-256 bytes.</summary>
    public static string Hash(string xml)
    {
        var document = new XmlDocument { PreserveWhitespace = true };
        document.LoadXml(xml);
        var names = new XmlNamespaceManager(document.NameTable);
        names.AddNamespace("ext", ZatcaXml.Ext.NamespaceName);
        names.AddNamespace("cac", ZatcaXml.Cac.NamespaceName);
        names.AddNamespace("cbc", ZatcaXml.Cbc.NamespaceName);
        foreach (var path in new[] { "/*/ext:UBLExtensions", "/*/cac:Signature", "/*/cac:AdditionalDocumentReference[normalize-space(cbc:ID)='QR']" })
            foreach (XmlNode node in document.SelectNodes(path, names)!)
                node.ParentNode!.RemoveChild(node);

        var transform = new XmlDsigC14NTransform(false);
        transform.LoadInput(document);
        using var canonical = (Stream)transform.GetOutput(typeof(Stream));
        return Convert.ToBase64String(SHA256.HashData(canonical));
    }

    /// <summary>Signs an unsigned document from <see cref="ZatcaXml"/>: the stamp goes first in the root and the QR code into its place.</summary>
    public static ZatcaSigned Sign(string xml, string privateKey, ZatcaCertificate certificate, ZatcaQrFacts qr, DateTime signedAt, bool simplified)
    {
        var hash = Hash(xml);
        var signature = Convert.ToBase64String(ZatcaKeys.Sign(privateKey, Convert.FromBase64String(hash)));
        var properties = SignedProperties(signedAt, CertificateHash(certificate.Base64), certificate.IssuerName, certificate.SerialNumber);
        var block = Extensions(hash, HexBase64(properties), signature, certificate.Base64, properties);

        var payload = ZatcaQr.Payload(qr.SellerName, qr.VatNumber, qr.IssuedAtUtc, qr.Total, qr.Vat, hash,
            Encoding.ASCII.GetBytes(signature), certificate.PublicKey, simplified ? certificate.Signature : null);

        var start = xml.IndexOf("<Invoice", StringComparison.Ordinal);
        var end = xml.IndexOf('>', start) + 1;
        var signed = xml[..end] + block + xml[end..];
        signed = signed.Replace(">" + ZatcaXml.QrMarker + "<", ">" + payload + "<", StringComparison.Ordinal);
        return new ZatcaSigned(signed, hash, signature, payload);
    }

    /// <summary>The certificate's digest as the guideline's example gives it: base64 of the hex SHA-256 of the certificate's base64 text.</summary>
    public static string CertificateHash(string certificateBase64) => HexBase64(certificateBase64);

    /// <summary>xades:SignedProperties linearised, the text the properties digest is taken over and the document carries.</summary>
    public static string SignedProperties(DateTime signedAt, string certificateHash, string issuerName, string serialNumber) =>
        $"<xades:SignedProperties xmlns:xades=\"{Xades}\" Id=\"xadesSignedProperties\">"
        + "<xades:SignedSignatureProperties>"
        + $"<xades:SigningTime>{signedAt.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture)}</xades:SigningTime>"
        + "<xades:SigningCertificate><xades:Cert><xades:CertDigest>"
        + $"<ds:DigestMethod xmlns:ds=\"{Ds}\" Algorithm=\"{Sha256}\"/>"
        + $"<ds:DigestValue xmlns:ds=\"{Ds}\">{certificateHash}</ds:DigestValue>"
        + "</xades:CertDigest><xades:IssuerSerial>"
        + $"<ds:X509IssuerName xmlns:ds=\"{Ds}\">{Escape(issuerName)}</ds:X509IssuerName>"
        + $"<ds:X509SerialNumber xmlns:ds=\"{Ds}\">{serialNumber}</ds:X509SerialNumber>"
        + "</xades:IssuerSerial></xades:Cert></xades:SigningCertificate>"
        + "</xades:SignedSignatureProperties></xades:SignedProperties>";

    /// <summary>Checks a signed document: its hash still matches and the signature verifies with the certificate's key.</summary>
    public static bool Verify(string signedXml, byte[] publicKey)
    {
        var document = new XmlDocument { PreserveWhitespace = true };
        document.LoadXml(signedXml);
        var names = new XmlNamespaceManager(document.NameTable);
        names.AddNamespace("ds", Ds);
        var digest = document.SelectSingleNode("//ds:Reference[@Id='invoiceSignedData']/ds:DigestValue", names)?.InnerText;
        var value = document.SelectSingleNode("//ds:SignatureValue", names)?.InnerText;
        return digest != null && value != null && digest == Hash(signedXml)
               && ZatcaKeys.Verify(publicKey, Convert.FromBase64String(digest), Convert.FromBase64String(value));
    }

    private static string Extensions(string hash, string propertiesHash, string signature, string certificate, string properties) =>
        "<ext:UBLExtensions><ext:UBLExtension>"
        + "<ext:ExtensionURI>urn:oasis:names:specification:ubl:dsig:enveloped:xades</ext:ExtensionURI>"
        + "<ext:ExtensionContent>"
        + "<sig:UBLDocumentSignatures xmlns:sig=\"urn:oasis:names:specification:ubl:schema:xsd:CommonSignatureComponents-2\""
        + " xmlns:sac=\"urn:oasis:names:specification:ubl:schema:xsd:SignatureAggregateComponents-2\""
        + " xmlns:sbc=\"urn:oasis:names:specification:ubl:schema:xsd:SignatureBasicComponents-2\">"
        + "<sac:SignatureInformation>"
        + "<cbc:ID>urn:oasis:names:specification:ubl:signature:1</cbc:ID>"
        + "<sbc:ReferencedSignatureID>urn:oasis:names:specification:ubl:signature:Invoice</sbc:ReferencedSignatureID>"
        + $"<ds:Signature xmlns:ds=\"{Ds}\" Id=\"signature\">"
        + "<ds:SignedInfo>"
        + "<ds:CanonicalizationMethod Algorithm=\"http://www.w3.org/2006/12/xml-c14n11\"/>"
        + "<ds:SignatureMethod Algorithm=\"http://www.w3.org/2001/04/xmldsig-more#ecdsa-sha256\"/>"
        + "<ds:Reference Id=\"invoiceSignedData\" URI=\"\">"
        + "<ds:Transforms>"
        + Transform("not(//ancestor-or-self::ext:UBLExtensions)")
        + Transform("not(//ancestor-or-self::cac:Signature)")
        + Transform("not(//ancestor-or-self::cac:AdditionalDocumentReference[cbc:ID='QR'])")
        + "<ds:Transform Algorithm=\"http://www.w3.org/2006/12/xml-c14n11\"/>"
        + "</ds:Transforms>"
        + $"<ds:DigestMethod Algorithm=\"{Sha256}\"/>"
        + $"<ds:DigestValue>{hash}</ds:DigestValue>"
        + "</ds:Reference>"
        + "<ds:Reference Type=\"http://www.w3.org/2000/09/xmldsig#SignatureProperties\" URI=\"#xadesSignedProperties\">"
        + $"<ds:DigestMethod Algorithm=\"{Sha256}\"/>"
        + $"<ds:DigestValue>{propertiesHash}</ds:DigestValue>"
        + "</ds:Reference>"
        + "</ds:SignedInfo>"
        + $"<ds:SignatureValue>{signature}</ds:SignatureValue>"
        + $"<ds:KeyInfo><ds:X509Data><ds:X509Certificate>{certificate}</ds:X509Certificate></ds:X509Data></ds:KeyInfo>"
        + "<ds:Object>"
        + $"<xades:QualifyingProperties xmlns:xades=\"{Xades}\" Target=\"signature\">"
        + properties
        + "</xades:QualifyingProperties>"
        + "</ds:Object>"
        + "</ds:Signature>"
        + "</sac:SignatureInformation>"
        + "</sig:UBLDocumentSignatures>"
        + "</ext:ExtensionContent>"
        + "</ext:UBLExtension></ext:UBLExtensions>";

    private static string Transform(string xpath) =>
        $"<ds:Transform Algorithm=\"http://www.w3.org/TR/1999/REC-xpath-19991116\"><ds:XPath>{xpath}</ds:XPath></ds:Transform>";

    private static string HexBase64(string text) =>
        Convert.ToBase64String(Encoding.ASCII.GetBytes(Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)))));

    private static string Escape(string text) => text.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");
}

/// <summary>The first five QR fields, read from the document being signed.</summary>
public sealed record ZatcaQrFacts(string SellerName, string VatNumber, DateTime IssuedAtUtc, decimal Total, decimal Vat);
