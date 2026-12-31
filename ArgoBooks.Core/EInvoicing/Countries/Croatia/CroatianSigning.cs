using System.Globalization;
using System.Numerics;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Security.Cryptography.Xml;
using System.Xml;

namespace ArgoBooks.Core.EInvoicing.Croatian;

/// <summary>Croatian tax numbers: the OIB's MOD 11,10 check digit and the forms it is written in.</summary>
public static class CroatianOib
{
    /// <summary>The 11 digits of an OIB written with or without the HR prefix or a 9934 scheme, or null.</summary>
    public static string? Clean(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;
        var text = value.Trim();
        if (text.StartsWith("9934:", StringComparison.Ordinal))
            text = text[5..];
        if (text.StartsWith("HR", StringComparison.OrdinalIgnoreCase))
            text = text[2..];
        text = text.Replace(" ", "", StringComparison.Ordinal);
        return text.Length == 11 && text.All(char.IsAsciiDigit) ? text : null;
    }

    public static bool IsValid(string? value)
    {
        if (Clean(value) is not { } oib)
            return false;
        var check = 10;
        for (var i = 0; i < 10; i++)
        {
            check = (check + (oib[i] - '0')) % 10;
            if (check == 0)
                check = 10;
            check = check * 2 % 11;
        }
        return (11 - check) % 10 == oib[10] - '0';
    }
}

/// <summary>Loads the business's FINA and fiscal certificates and signs the XML that FINA and the Tax Administration take.</summary>
public static class CroatianSigning
{
    public const string RsaSha256 = "http://www.w3.org/2001/04/xmldsig-more#rsa-sha256";
    public const string Sha256 = "http://www.w3.org/2001/04/xmlenc#sha256";
    private const string XadesNs = "http://uri.etsi.org/01903/v1.3.2#";
    private const string WsseNs = "http://docs.oasis-open.org/wss/2004/01/oasis-200401-wss-wssecurity-secext-1.0.xsd";
    private const string WsuNs = "http://docs.oasis-open.org/wss/2004/01/oasis-200401-wss-wssecurity-utility-1.0.xsd";
    private const string SoapNs = "http://schemas.xmlsoap.org/soap/envelope/";
    private const string UblExtNs = "urn:oasis:names:specification:ubl:schema:xsd:CommonExtensionComponents-2";
    private const string UblSigNs = "urn:oasis:names:specification:ubl:schema:xsd:CommonSignatureComponents-2";
    private const string UblSacNs = "urn:oasis:names:specification:ubl:schema:xsd:SignatureAggregateComponents-2";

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
            if (certificate.GetRSAPrivateKey() is { } key)
            {
                key.Dispose();
                return certificate;
            }
            certificate.Dispose();
            return null;
        }
        catch (CryptographicException)
        {
            return null;
        }
    }

    /// <summary>Whether a certificate was issued to the business with this OIB, which FINA and CIS both check.</summary>
    public static bool BelongsTo(X509Certificate2 certificate, string? oib) =>
        CroatianOib.Clean(oib) is { } clean && certificate.Subject.Contains(clean, StringComparison.Ordinal);

    public static XmlDocument Parse(string xml)
    {
        var document = new XmlDocument { PreserveWhitespace = true, XmlResolver = null };
        using var reader = XmlReader.Create(new StringReader(xml), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
        document.Load(reader);
        return document;
    }

    /// <summary>Signs a CIS request whose root carries Id, the enveloped XMLDSig the B2C specification's chapter 10 shows.</summary>
    public static string SignCisRequest(string xml, X509Certificate2 certificate)
    {
        var document = Parse(xml);
        var root = document.DocumentElement!;
        using var key = certificate.GetRSAPrivateKey() ?? throw new CryptographicException("The fiscal certificate has no private key.");
        var signed = new SignedXml(document) { SigningKey = key };
        signed.SignedInfo!.SignatureMethod = RsaSha256;
        signed.SignedInfo.CanonicalizationMethod = SignedXml.XmlDsigExcC14NTransformUrl;
        var reference = new Reference("#" + root.GetAttribute("Id")) { DigestMethod = Sha256 };
        reference.AddTransform(new XmlDsigEnvelopedSignatureTransform());
        reference.AddTransform(new XmlDsigExcC14NTransform());
        signed.AddReference(reference);
        signed.KeyInfo = new KeyInfo();
        var data = new KeyInfoX509Data(certificate);
        data.AddIssuerSerial(certificate.Issuer, Serial(certificate));
        signed.KeyInfo.AddClause(data);
        signed.ComputeSignature();
        root.AppendChild(document.ImportNode(signed.GetXml(), true));
        return document.OuterXml;
    }

    /// <summary>Signs a Fiskalizacija 2.0 SOAP message with the XAdES-B enveloped signature its specification asks for.</summary>
    public static string SignXades(string xml, X509Certificate2 certificate, DateTimeOffset now)
    {
        var document = Parse(xml);
        using var key = certificate.GetRSAPrivateKey() ?? throw new CryptographicException("The fiscal certificate has no private key.");
        var signed = new SignedXmlWithObjects(document) { SigningKey = key };
        signed.SignedInfo!.SignatureMethod = RsaSha256;
        signed.SignedInfo.CanonicalizationMethod = SignedXml.XmlDsigExcC14NTransformUrl;
        signed.Signature.Id = "Signature";
        var whole = new Reference(string.Empty) { Id = "Reference0", DigestMethod = Sha256 };
        whole.AddTransform(new XmlDsigEnvelopedSignatureTransform());
        whole.AddTransform(new XmlDsigExcC14NTransform());
        signed.AddReference(whole);
        var properties = new Reference("#SignedProperties") { Type = "http://uri.etsi.org/01903#SignedProperties", DigestMethod = Sha256 };
        properties.AddTransform(new XmlDsigExcC14NTransform());
        signed.AddReference(properties);
        signed.KeyInfo = new KeyInfo();
        signed.KeyInfo.AddClause(new KeyInfoX509Data(certificate));
        signed.AddDataObject(new DataObject { Data = QualifyingProperties(certificate, now) });
        signed.ComputeSignature();
        var root = document.DocumentElement!;
        // The official samples sign the whole SOAP message and put the signature inside the request element.
        var target = root.LocalName == "Envelope" ? root.GetElementsByTagName("Body", SoapNs)[0]!.ChildNodes.OfType<XmlElement>().First() : root;
        target.AppendChild(document.ImportNode(signed.GetXml(), true));
        return document.OuterXml;
    }

    /// <summary>Signs a UBL invoice inside its UBLExtensions, where HR-CIUS puts the electronic signature FINA checks against the seller's OIB.</summary>
    public static byte[] SignUbl(byte[] ubl, X509Certificate2 certificate)
    {
        var document = new XmlDocument { PreserveWhitespace = true, XmlResolver = null };
        using (var stream = new MemoryStream(ubl))
        using (var reader = XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null }))
            document.Load(reader);
        var root = document.DocumentElement!;
        var extensions = root.ChildNodes.OfType<XmlElement>().FirstOrDefault(e => e.LocalName == "UBLExtensions" && e.NamespaceURI == UblExtNs);
        if (extensions == null)
        {
            extensions = document.CreateElement("ext", "UBLExtensions", UblExtNs);
            root.PrependChild(extensions);
        }
        var extension = document.CreateElement("ext", "UBLExtension", UblExtNs);
        var content = document.CreateElement("ext", "ExtensionContent", UblExtNs);
        var signatures = document.CreateElement("sig", "UBLDocumentSignatures", UblSigNs);
        var information = document.CreateElement("sac", "SignatureInformation", UblSacNs);
        signatures.AppendChild(information);
        content.AppendChild(signatures);
        extension.AppendChild(content);
        extensions.AppendChild(extension);

        using var key = certificate.GetRSAPrivateKey() ?? throw new CryptographicException("The FINA certificate has no private key.");
        var signed = new SignedXml(document) { SigningKey = key };
        signed.SignedInfo!.SignatureMethod = RsaSha256;
        signed.SignedInfo.CanonicalizationMethod = SignedXml.XmlDsigExcC14NTransformUrl;
        var reference = new Reference(string.Empty) { DigestMethod = Sha256 };
        reference.AddTransform(new XmlDsigEnvelopedSignatureTransform());
        reference.AddTransform(new XmlDsigExcC14NTransform());
        signed.AddReference(reference);
        signed.KeyInfo = new KeyInfo();
        signed.KeyInfo.AddClause(new KeyInfoX509Data(certificate));
        signed.ComputeSignature();
        information.AppendChild(document.ImportNode(signed.GetXml(), true));
        using var output = new MemoryStream();
        using (var writer = XmlWriter.Create(output, new XmlWriterSettings { Encoding = new System.Text.UTF8Encoding(false) }))
            document.Save(writer);
        return output.ToArray();
    }

    /// <summary>A SOAP envelope around the body, signed with WS-Security and the business's FINA certificate as FINA's web services require.</summary>
    public static string SoapWithSecurity(string body, X509Certificate2 certificate, DateTimeOffset now)
    {
        var token = Convert.ToBase64String(certificate.RawData);
        var created = now.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
        var expires = now.UtcDateTime.AddMinutes(5).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
        var xml =
            $"""<soapenv:Envelope xmlns:soapenv="{SoapNs}" xmlns:wsu="{WsuNs}"><soapenv:Header><wsse:Security xmlns:wsse="{WsseNs}" soapenv:mustUnderstand="1"><wsse:BinarySecurityToken EncodingType="http://docs.oasis-open.org/wss/2004/01/oasis-200401-wss-soap-message-security-1.0#Base64Binary" ValueType="http://docs.oasis-open.org/wss/2004/01/oasis-200401-wss-x509-token-profile-1.0#X509v3" wsu:Id="X509Token">{token}</wsse:BinarySecurityToken><wsu:Timestamp wsu:Id="Timestamp"><wsu:Created>{created}</wsu:Created><wsu:Expires>{expires}</wsu:Expires></wsu:Timestamp></wsse:Security></soapenv:Header><soapenv:Body wsu:Id="Body">{body}</soapenv:Body></soapenv:Envelope>""";
        var document = Parse(xml);
        using var key = certificate.GetRSAPrivateKey() ?? throw new CryptographicException("The FINA certificate has no private key.");
        var signed = new SignedXmlWithWsuIds(document) { SigningKey = key };
        signed.SignedInfo!.SignatureMethod = RsaSha256;
        signed.SignedInfo.CanonicalizationMethod = SignedXml.XmlDsigExcC14NTransformUrl;
        foreach (var id in new[] { "#Timestamp", "#Body" })
        {
            var reference = new Reference(id) { DigestMethod = Sha256 };
            reference.AddTransform(new XmlDsigExcC14NTransform());
            signed.AddReference(reference);
        }
        var str = document.CreateElement("wsse", "SecurityTokenReference", WsseNs);
        var pointer = document.CreateElement("wsse", "Reference", WsseNs);
        pointer.SetAttribute("URI", "#X509Token");
        pointer.SetAttribute("ValueType", "http://docs.oasis-open.org/wss/2004/01/oasis-200401-wss-x509-token-profile-1.0#X509v3");
        str.AppendChild(pointer);
        signed.KeyInfo = new KeyInfo();
        signed.KeyInfo.AddClause(new KeyInfoNode(str));
        signed.ComputeSignature();
        var security = document.GetElementsByTagName("Security", WsseNs)[0]!;
        security.AppendChild(document.ImportNode(signed.GetXml(), true));
        return document.OuterXml;
    }

    /// <summary>A plain SOAP 1.1 envelope, which CIS takes with the signature inside the request.</summary>
    public static string Soap(string body) => $"""<soapenv:Envelope xmlns:soapenv="{SoapNs}"><soapenv:Body>{body}</soapenv:Body></soapenv:Envelope>""";

    /// <summary>Checks the signature of a signed element against the certificate it carries, as a test or a received answer needs.</summary>
    public static bool Verify(XmlElement signedRoot)
    {
        var signature = signedRoot.GetElementsByTagName("Signature", SignedXml.XmlDsigNamespaceUrl).OfType<XmlElement>().FirstOrDefault();
        if (signature == null)
            return false;
        var check = new SignedXmlWithObjects(signedRoot.OwnerDocument);
        check.LoadXml(signature);
        var certificate = check.KeyInfo.OfType<KeyInfoX509Data>().SelectMany(d => d.Certificates?.Cast<X509Certificate2>() ?? []).FirstOrDefault();
        return certificate != null && check.CheckSignature(certificate, verifySignatureOnly: true);
    }

    private static string Serial(X509Certificate2 certificate) =>
        new BigInteger(certificate.GetSerialNumber(), isUnsigned: true).ToString(CultureInfo.InvariantCulture);

    private static XmlNodeList QualifyingProperties(X509Certificate2 certificate, DateTimeOffset signingTime)
    {
        var digest = Convert.ToBase64String(SHA512.HashData(certificate.RawData));
        var document = new XmlDocument { XmlResolver = null };
        document.LoadXml(
            $"""
            <xades:QualifyingProperties Target="#Signature" xmlns:xades="{XadesNs}" xmlns:ds="{SignedXml.XmlDsigNamespaceUrl}"><xades:SignedProperties Id="SignedProperties"><xades:SignedSignatureProperties><xades:SigningTime>{signingTime.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture)}</xades:SigningTime><xades:SigningCertificateV2><xades:Cert><xades:CertDigest><ds:DigestMethod Algorithm="http://www.w3.org/2001/04/xmlenc#sha512"/><ds:DigestValue>{digest}</ds:DigestValue></xades:CertDigest><xades:IssuerSerialV2>{IssuerSerialV2(certificate)}</xades:IssuerSerialV2></xades:Cert></xades:SigningCertificateV2></xades:SignedSignatureProperties><xades:SignedDataObjectProperties><xades:DataObjectFormat ObjectReference="#Reference0"><xades:MimeType>text/xml</xades:MimeType></xades:DataObjectFormat></xades:SignedDataObjectProperties></xades:SignedProperties></xades:QualifyingProperties>
            """);
        return document.ChildNodes;
    }

    // XAdES's IssuerSerialV2 is the DER of the issuer's name and the serial number, written in base64.
    private static string IssuerSerialV2(X509Certificate2 certificate)
    {
        var writer = new System.Formats.Asn1.AsnWriter(System.Formats.Asn1.AsnEncodingRules.DER);
        using (writer.PushSequence())
        {
            using (writer.PushSequence())
            {
                using (writer.PushSequence(new System.Formats.Asn1.Asn1Tag(System.Formats.Asn1.TagClass.ContextSpecific, 4, isConstructed: true)))
                    writer.WriteEncodedValue(certificate.IssuerName.RawData);
            }
            writer.WriteInteger(certificate.SerialNumberBytes.Span);
        }
        return Convert.ToBase64String(writer.Encode());
    }

    // SignedXml only finds Id attributes in the document itself, so the SignedProperties reference is looked up in the added objects too.
    private sealed class SignedXmlWithObjects(XmlDocument document) : SignedXml(document)
    {
        private readonly List<DataObject> _objects = [];

        public override XmlElement? GetIdElement(XmlDocument? document, string idValue) =>
            base.GetIdElement(document, idValue) ?? _objects
                .SelectMany(o => o.Data.Cast<XmlNode>())
                .Select(n => n.SelectSingleNode($"//*[@Id='{idValue}']") as XmlElement)
                .FirstOrDefault(e => e != null)
            ?? document?.SelectSingleNode($"//*[@*[local-name()='Id' or local-name()='id']='{idValue}']") as XmlElement;

        public void AddDataObject(DataObject dataObject)
        {
            _objects.Add(dataObject);
            AddObject(dataObject);
        }
    }

    // WS-Security names its parts with wsu:Id, which SignedXml doesn't look for on its own.
    private sealed class SignedXmlWithWsuIds(XmlDocument document) : SignedXml(document)
    {
        public override XmlElement? GetIdElement(XmlDocument? document, string idValue)
        {
            var manager = new XmlNamespaceManager(document!.NameTable);
            manager.AddNamespace("wsu", WsuNs);
            return document.SelectSingleNode($"//*[@wsu:Id='{idValue}']", manager) as XmlElement ?? base.GetIdElement(document, idValue);
        }
    }
}
