using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Outbox;
using ArgoBooks.Core.EInvoicing.Poland;
using ArgoBooks.Core.EInvoicing.Poland.Ksef;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Routes;
using ArgoBooks.Core.EInvoicing.Settings;
using Xunit;

namespace ArgoBooks.Tests.EInvoicing.Poland;

/// <summary>Runs only when ARGO_KSEF_LIVE_TEST is 1, because it calls KSeF's TEST system over the internet.</summary>
public sealed class KsefLiveFactAttribute : FactAttribute
{
    public const string Variable = "ARGO_KSEF_LIVE_TEST";

    public KsefLiveFactAttribute()
    {
        if (Environment.GetEnvironmentVariable(Variable) != "1")
            Skip = $"Set {Variable}=1 to send a made-up invoice to KSeF's TEST system.";
    }
}

/// <summary>
/// A round trip through KSeF's TEST system, which takes made-up NIPs and self-signed certificates without an account:
/// sign in with a seal certificate, send an FA(3) invoice, wait for its KSeF number and download the UPO.
/// </summary>
public class KsefLiveTests
{
    private static string MadeUpNip()
    {
        int[] weights = [6, 5, 7, 2, 3, 4, 5, 6, 7];
        while (true)
        {
            var digits = new int[9];
            digits[0] = Random.Shared.Next(1, 10);
            for (var i = 1; i < 9; i++)
                digits[i] = Random.Shared.Next(1, 10);
            var check = digits.Select((d, i) => d * weights[i]).Sum() % 11;
            if (check != 10)
                return string.Concat(digits) + check;
        }
    }

    [KsefLiveFact]
    public async Task TestSystem_NumbersTheInvoiceAndGivesItsUpo()
    {
        using var cancel = new CancellationTokenSource(TimeSpan.FromMinutes(5));
        var nip = MadeUpNip();
        var (data, invoice) = PolandTestData.Company();
        data.Settings.Company.SalesTaxRegistrations[0].Number = "PL" + nip;
        data.Settings.Company.EInvoicing = null;
        data.Customers[0].TaxNumber = MadeUpNip();
        var today = TimeZoneInfo.ConvertTimeBySystemTimeZoneId(DateTime.UtcNow, "Europe/Warsaw").Date;
        invoice.InvoiceNumber = "ARGO/TEST/" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        invoice.IssueDate = today;
        invoice.DueDate = today.AddDays(14);

        var settings = PolandTestData.Settings(data);
        settings.Environment = EInvoiceEnvironment.Test;
        settings.UseDemo = false;
        settings.SignIn = KsefSignIn.Certificate;
        using var seal = PolandTestData.Seal(nip);
        data.Settings.EInvoicing!.Credentials.KsefCertificate = PolandTestData.Pkcs12(seal, "argo-live-test");
        data.Settings.EInvoicing.Credentials.KsefCertificatePassword = "argo-live-test";

        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
        var route = new KsefRoute(EInvoiceRouteContext.For(data, EInvoiceCountry.Poland, http));
        Assert.Equal(KsefSystem.Test, route.Target);
        Assert.Equal("api-test.ksef.mf.gov.pl", KsefEnvironments.ApiBase(route.Target).Host);

        var connection = await route.TestConnectionAsync(cancel.Token);
        Assert.True(connection.Ok, connection.Summary);

        var document = PolandTestData.Document(data, invoice);
        var record = new EInvoiceRecord
        {
            Country = EInvoiceCountry.Poland, Format = EInvoiceFormat.KsefFa3, Environment = EInvoiceEnvironment.Test,
            Status = EInvoiceStatus.Sending, IssuedAt = DateTime.UtcNow, SentAt = DateTime.UtcNow
        };
        var file = new PolandModule().Write(data, document, record);
        record.File = file.Content;
        var submission = new EInvoiceSubmission { Kind = EInvoiceDocumentKind.Invoice, DocumentId = invoice.Id, Record = record, Document = document, File = file };

        var result = await route.SendAsync(submission, cancel.Token);
        while (result.Status == EInvoiceStatus.Sending)
        {
            await Task.Delay(TimeSpan.FromSeconds(3), cancel.Token);
            result = await route.PollAsync(submission, cancel.Token);
        }
        Assert.True(result.Status == EInvoiceStatus.Accepted, string.Join(" ", result.Problems.Select(p => p.Code + " " + p.SystemText)) + " " + result.Error);
        Assert.StartsWith(nip + "-", result.Ids!.KsefNumber);
        record.Ids.KsefNumber = result.Ids.KsefNumber;

        var upo = await route.FollowUpAsync(submission, KsefRoute.UpoFollowUp, cancel.Token);
        while (upo.TryAgain)
        {
            await Task.Delay(TimeSpan.FromSeconds(3), cancel.Token);
            upo = await route.FollowUpAsync(submission, KsefRoute.UpoFollowUp, cancel.Token);
        }
        Assert.Contains(record.Receipts, r => r.Kind == "UPO" && r.Content.Length > 0);

        await route.FetchIncomingAsync(DateTime.UtcNow.AddDays(-1), cancel.Token);
    }
}
