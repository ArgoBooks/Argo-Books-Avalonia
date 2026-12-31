// Adapted from CIRFMF/ksef-client-csharp SignatureService.cs, Copyright (c) 2025 Ministerstwo Finansów, MIT licence: see LICENCE-ksef-client-csharp.txt.
using System.Globalization;
using System.Numerics;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Security.Cryptography.Xml;
using System.Xml;

namespace ArgoBooks.Core.EInvoicing.Poland.Ksef;

/// <summary>Signs KSeF's AuthTokenRequest with an enveloped XAdES-BES signature, the way the Ministry of Finance's reference client does.</summary>
internal static class KsefXadesSigner
{
    private const string EcdsaSha256AlgorithmUrl = "http://www.w3.org/2001/04/xmldsig-more#ecdsa-sha256";
    private const string XadesNsUrl = "http://uri.etsi.org/01903/v1.3.2#";
    private const string SignedPropertiesType = "http://uri.etsi.org/01903#SignedProperties";
    private const string AuthNamespace = "http://ksef.mf.gov.pl/auth/token/2.0";

    /// <summary>The AuthTokenRequest for signing in to a company's NIP with the subject of the certificate.</summary>
    public static string AuthTokenRequest(string challenge, string nip) =>
        $"""
        <?xml version="1.0" encoding="utf-8"?>
        <AuthTokenRequest xmlns="{AuthNamespace}">
          <Challenge>{challenge}</Challenge>
          <ContextIdentifier>
            <Nip>{nip}</Nip>
          </ContextIdentifier>
          <SubjectIdentifierType>certificateSubject</SubjectIdentifierType>
        </AuthTokenRequest>
        """;

    public static string Sign(string xml, X509Certificate2 certificate, DateTimeOffset now)
    {
        var document = new XmlDocument { PreserveWhitespace = true, XmlResolver = null };
        using (var reader = XmlReader.Create(new StringReader(xml), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null }))
            document.Load(reader);

        var rsa = certificate.GetRSAPrivateKey();
        var ecdsa = rsa == null ? certificate.GetECDsaPrivateKey() : null;
        if (rsa == null && ecdsa == null)
            throw new CryptographicException("The certificate has no private key to sign with.");

        var signed = new SignedXmlWithObjects(document);
        if (rsa != null)
        {
            signed.SigningKey = rsa;
        }
        else
        {
            signed.SigningKey = ecdsa;
            signed.SignedInfo!.SignatureMethod = EcdsaSha256AlgorithmUrl;
        }
        signed.Signature.Id = "Signature";
        signed.KeyInfo = new KeyInfo();
        signed.KeyInfo.AddClause(new KeyInfoX509Data(certificate));

        var root = new Reference(string.Empty);
        root.AddTransform(new XmlDsigEnvelopedSignatureTransform());
        root.AddTransform(new XmlDsigExcC14NTransform());
        root.DigestMethod = SignedXml.XmlDsigSHA256Url;
        signed.AddReference(root);

        var properties = new Reference("#SignedProperties") { Type = SignedPropertiesType };
        properties.AddTransform(new XmlDsigExcC14NTransform());
        properties.DigestMethod = SignedXml.XmlDsigSHA256Url;
        signed.AddReference(properties);

        // The signing time is a minute early so a KSeF clock a little behind this one still accepts it.
        signed.AddDataObject(new DataObject { Data = QualifyingProperties(certificate, now.AddMinutes(-1)) });
        signed.ComputeSignature();
        document.DocumentElement!.AppendChild(document.ImportNode(signed.GetXml(), true));
        return document.OuterXml;
    }

    private static XmlNodeList QualifyingProperties(X509Certificate2 certificate, DateTimeOffset signingTime)
    {
        var digest = Convert.ToBase64String(certificate.GetCertHash(HashAlgorithmName.SHA256));
        var serial = new BigInteger(certificate.GetSerialNumber(), isUnsigned: true).ToString(CultureInfo.InvariantCulture);
        var issuer = System.Security.SecurityElement.Escape(certificate.Issuer);
        var document = new XmlDocument { XmlResolver = null };
        document.LoadXml(
            $"""
            <xades:QualifyingProperties Target="#Signature" xmlns:xades="{XadesNsUrl}" xmlns="{SignedXml.XmlDsigNamespaceUrl}">
              <xades:SignedProperties Id="SignedProperties">
                <xades:SignedSignatureProperties>
                  <xades:SigningTime>{signingTime.UtcDateTime.ToString("O", CultureInfo.InvariantCulture)}</xades:SigningTime>
                  <xades:SigningCertificate>
                    <xades:Cert>
                      <xades:CertDigest>
                        <DigestMethod Algorithm="{SignedXml.XmlDsigSHA256Url}" />
                        <DigestValue>{digest}</DigestValue>
                      </xades:CertDigest>
                      <xades:IssuerSerial>
                        <X509IssuerName>{issuer}</X509IssuerName>
                        <X509SerialNumber>{serial}</X509SerialNumber>
                      </xades:IssuerSerial>
                    </xades:Cert>
                  </xades:SigningCertificate>
                </xades:SignedSignatureProperties>
              </xades:SignedProperties>
            </xades:QualifyingProperties>
            """);
        return document.ChildNodes;
    }

    // SignedXml only finds Id attributes in the document itself, so the SignedProperties reference is looked up in the added objects too.
    private sealed class SignedXmlWithObjects(XmlDocument document) : SignedXml(document)
    {
        private readonly List<DataObject> _objects = [];

        public override XmlElement? GetIdElement(XmlDocument? document, string idValue) =>
            base.GetIdElement(document, idValue) ?? _objects
                .SelectMany(o => o.Data.Cast<XmlNode>())
                .Select(n => n.SelectSingleNode($"//*[@Id='{idValue}']") as XmlElement)
                .FirstOrDefault(e => e != null);

        public void AddDataObject(DataObject dataObject)
        {
            _objects.Add(dataObject);
            AddObject(dataObject);
        }
    }
}
