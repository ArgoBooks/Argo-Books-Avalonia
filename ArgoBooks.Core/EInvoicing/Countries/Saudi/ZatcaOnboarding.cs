using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Settings;
using ArgoBooks.Core.Services;

namespace ArgoBooks.Core.EInvoicing.Saudi;

/// <summary>What the connect window hears as onboarding goes: each step, and each compliance check as it starts and ends.</summary>
public sealed class ZatcaOnboardingProgress
{
    public Action<string>? Step { get; init; }
    public Action<ZatcaCheckDocument>? CheckStarted { get; init; }
    public Action<ZatcaComplianceCheck>? CheckFinished { get; init; }
}

public sealed record ZatcaOnboardingResult(bool Ok, string? Error = null, string? Detail = null);

/// <summary>
/// Connects this computer as a unit with ZATCA (Technical Guidelines 3.2 to 3.3): a new key and certificate request, the
/// compliance certificate from the one-time code, the six sample documents, and the production certificate.
/// </summary>
public static class ZatcaOnboarding
{
    /// <summary>The certificate request's details, from the company and the unit's settings.</summary>
    public static ZatcaRequestDetails Details(CompanyData data, SaudiEInvoiceSettings unit, EInvoiceEnvironment environment)
    {
        var company = data.Settings.Company;
        var vat = ZatcaXml.Digits(EInvoiceSettingsDraft.HomeRegistration(data)?.Number) ?? string.Empty;
        // A VAT group's member gives its own 10-digit TIN as the unit's organisation unit (the 11th digit of the VAT number is 1).
        var branch = vat.Length == 15 && vat[10] == '1' ? ZatcaXml.Digits(company.EInvoicing?.NationalTaxId) ?? unit.BranchName ?? company.Name : unit.BranchName ?? company.Name;
        var location = string.Join(" ", new[] { company.EInvoicing?.BuildingNumber, company.Address, company.EInvoicing?.District, company.City }
            .Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s!.Trim()));
        return new ZatcaRequestDetails(
            CommonName: unit.UnitName ?? "Argo Books",
            SerialNumber: unit.UnitSerial ?? ZatcaFacts.UnitSerial(AppInfo.VersionNumber, Guid.NewGuid()),
            VatNumber: vat,
            OrganizationUnit: branch,
            OrganizationName: company.EInvoicing?.NameArabic is { Length: > 0 } arabic ? arabic : company.Name,
            InvoiceType: ZatcaFacts.TypeCode(unit.InvoiceTypes),
            Location: location.Length == 0 ? company.City ?? "SA" : location,
            Industry: unit.Industry ?? "Retail",
            Environment: environment);
    }

    /// <summary>Onboards the unit with a new code; on success the key, secret and certificate are in the company, and it is marked changed.</summary>
    /// <param name="renew">True to renew the production certificate, which keeps the chain and needs no compliance checks.</param>
    public static async Task<ZatcaOnboardingResult> RunAsync(CompanyData data, string otp, EInvoiceEnvironment environment, bool renew,
        HttpClient http, ZatcaOnboardingProgress progress, TimeProvider clock, CancellationToken cancellationToken)
    {
        var eInvoicing = data.Settings.EInvoicing ??= new EInvoicingSettings();
        var unit = (SaudiEInvoiceSettings)eInvoicing.Ensure(EInvoiceCountry.SaudiArabia);
        var code = new string(otp.Where(char.IsAsciiDigit).ToArray());
        var api = new ZatcaApi(http, environment);
        var key = ZatcaKeys.NewPrivateKey();
        var csr = ZatcaKeys.CertificateRequest(key, Details(data, unit, environment));

        try
        {
            if (renew && unit.Certificate != null && eInvoicing.Credentials.ZatcaSecret is { } oldSecret)
            {
                progress.Step?.Invoke(Renewing);
                var renewed = await api.RenewCsidAsync(ZatcaApi.TokenOf(unit.Certificate), oldSecret, code, csr, cancellationToken);
                if (!renewed.Issued)
                    return new ZatcaOnboardingResult(false, CodeRefused, renewed.Disposition);
                Keep(data, unit, key, renewed, environment, unit.Checks, clock, newUnit: false);
                return new ZatcaOnboardingResult(true);
            }

            progress.Step?.Invoke(AskingCompliance);
            var compliance = await api.ComplianceCsidAsync(code, csr, cancellationToken);
            if (!compliance.Issued)
                return new ZatcaOnboardingResult(false, CodeRefused, compliance.Disposition);
            var complianceCertificate = ZatcaKeys.FromToken(compliance.Token!);

            progress.Step?.Invoke(Checking);
            var checks = new List<ZatcaComplianceCheck>();
            var previous = ZatcaFacts.FirstPreviousHash;
            var counter = 0L;
            foreach (var document in ZatcaFacts.ChecksFor(unit.InvoiceTypes))
            {
                progress.CheckStarted?.Invoke(document);
                var sample = ZatcaSamples.Build(data, document, clock);
                var simplified = ZatcaSamples.IsSimplified(document);
                var facts = new ZatcaChainFacts
                {
                    Uuid = Guid.NewGuid().ToString(), Counter = ++counter, PreviousHash = previous, Simplified = simplified,
                    IssuedAt = Saudi(clock),
                    Reason = sample.CorrectionReason
                };
                var xml = ZatcaXml.Write(sample, facts);
                var signed = ZatcaStamp.Sign(xml, key, complianceCertificate,
                    new ZatcaQrFacts(ZatcaXml.SellerName(sample), ZatcaXml.Digits(sample.Seller.VatId) ?? string.Empty, SaudiModule.ToUtc(facts.IssuedAt),
                        sample.Totals.TaxInclusive, sample.Totals.TaxTotal),
                    clock.GetUtcNow().UtcDateTime, simplified);
                previous = signed.Hash;

                var answer = await api.ComplianceCheckAsync(compliance.Token!, compliance.Secret!, signed.Hash, facts.Uuid, signed.Xml, cancellationToken);
                var check = new ZatcaComplianceCheck
                {
                    Document = document, Passed = answer.Accepted && answer.Errors.Count == 0, Warnings = answer.Warnings.Count,
                    At = clock.GetUtcNow().UtcDateTime
                };
                checks.Add(check);
                progress.CheckFinished?.Invoke(check);
                if (!check.Passed)
                    return new ZatcaOnboardingResult(false, CheckFailed,
                        string.Join(" ", answer.Errors.Select(e => $"{e.Code}: {e.Message}")) is { Length: > 0 } detail ? detail : $"HTTP {(int)answer.Http}");
            }

            progress.Step?.Invoke(AskingProduction);
            var production = await api.ProductionCsidAsync(compliance.Token!, compliance.Secret!, compliance.RequestId ?? string.Empty, cancellationToken);
            if (!production.Issued)
                return new ZatcaOnboardingResult(false, ProductionRefused, production.Disposition);

            unit.ComplianceRequestId = compliance.RequestId;
            Keep(data, unit, key, production, environment, checks, clock, newUnit: true);
            return new ZatcaOnboardingResult(true);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !cancellationToken.IsCancellationRequested)
        {
            return new ZatcaOnboardingResult(false, Unreachable, ex.Message);
        }
    }

    private static void Keep(CompanyData data, SaudiEInvoiceSettings unit, string key, ZatcaCsidAnswer answer, EInvoiceEnvironment environment,
        List<ZatcaComplianceCheck> checks, TimeProvider clock, bool newUnit)
    {
        // A new unit starts its own chain, so a counter left from a restored backup or another computer is never carried on.
        if (newUnit)
        {
            unit.Counter = 0;
            unit.LastHash = ZatcaFacts.FirstPreviousHash;
        }
        var certificate = ZatcaKeys.FromToken(answer.Token!);
        var credentials = data.Settings.EInvoicing!.Credentials;
        credentials.ZatcaPrivateKey = key;
        credentials.ZatcaSecret = answer.Secret;
        unit.Certificate = certificate.Base64;
        unit.CertificateIssuedAt = certificate.NotBefore == default ? clock.GetUtcNow().UtcDateTime : certificate.NotBefore;
        unit.CertificateValidUntil = certificate.NotAfter;
        unit.Checks = checks;
        unit.Environment = environment;
        unit.Enabled = true;
        data.MarkAsModified();
    }

    private static DateTime Saudi(TimeProvider clock) => DateTime.SpecifyKind(clock.GetUtcNow().UtcDateTime.AddHours(3), DateTimeKind.Unspecified);

    // The texts are constants because the window translates them when it shows them, and the translation tool reads constants.
    public const string AskingCompliance = "Asking ZATCA for a compliance certificate...";
    public const string Checking = "ZATCA is checking six sample documents signed on this computer...";
    public const string AskingProduction = "Asking ZATCA for the production certificate...";
    public const string Renewing = "Asking ZATCA for a new certificate...";
    public const string CodeRefused = "ZATCA didn't accept the code. Codes last an hour and work once, so make a new one in the Fatoora portal and try again.";
    public const string CheckFailed = "A sample document didn't pass ZATCA's checks, so no certificate was issued. Check your company's details, make a new code and try again.";
    public const string ProductionRefused = "ZATCA passed the checks but didn't issue the production certificate. Make a new code and try again.";
    public const string Unreachable = "ZATCA couldn't be reached. Check the internet connection and try again with the same code within the hour.";
}
