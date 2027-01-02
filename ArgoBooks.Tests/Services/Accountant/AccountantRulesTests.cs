using System.Buffers.Text;
using System.Net;
using System.Text.Json.Nodes;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Accountant;
using ArgoBooks.Core.Services.Accountants;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Security;
using Xunit;
using static ArgoBooks.Tests.Services.Accountant.AccountantBooksKit;

namespace ArgoBooks.Tests.Services.Accountant;

/// <summary>The plan pass an accountant's app reads from a copy, signed by Argo with Ed25519.</summary>
public class PlanPassTests
{
    private static readonly DateTime Today = new(2026, 12, 30);

    private static (Ed25519PrivateKeyParameters Private, string Public) NewKeys()
    {
        var generator = new Ed25519KeyPairGenerator();
        generator.Init(new Ed25519KeyGenerationParameters(new SecureRandom()));
        var pair = generator.GenerateKeyPair();
        return ((Ed25519PrivateKeyParameters)pair.Private, Convert.ToBase64String(((Ed25519PublicKeyParameters)pair.Public).GetEncoded()));
    }

    private static JsonObject Payload(string companyId = CompanyId, string validUntil = "2027-01-31") => new()
    {
        ["v"] = PlanPass.CurrentVersion,
        ["companyId"] = companyId,
        ["plan"] = "premium",
        ["validUntil"] = validUntil,
        ["issuedAt"] = "2026-12-30T10:00:00Z"
    };

    [Fact]
    public void APassSignedWithArgosKey_ForThisCompany_Holds()
    {
        var (key, publicKey) = NewKeys();

        var result = PlanPass.Check(PlanPass.Sign(Payload(), key), CompanyId, Today, publicKey);

        Assert.True(result.IsValid);
        Assert.Equal("premium", result.Plan);
        Assert.Equal(new DateTime(2027, 1, 31), result.ValidUntil);
    }

    [Fact]
    public void APassSignedWithAnotherKey_HasABadSignature()
    {
        var (_, publicKey) = NewKeys();
        var (otherKey, _) = NewKeys();

        Assert.Equal(PlanPassStatus.BadSignature, PlanPass.Check(PlanPass.Sign(Payload(), otherKey), CompanyId, Today, publicKey).Status);
    }

    [Fact]
    public void APassWhosePlanWasChanged_HasABadSignature()
    {
        var (key, publicKey) = NewKeys();
        var signature = PlanPass.Sign(Payload(), key).Split('.')[1];
        var changed = Payload();
        changed["validUntil"] = "2099-12-31";

        var forged = Base64Url.EncodeToString(System.Text.Encoding.UTF8.GetBytes(changed.ToJsonString())) + "." + signature;

        Assert.Equal(PlanPassStatus.BadSignature, PlanPass.Check(forged, CompanyId, Today, publicKey).Status);
    }

    [Fact]
    public void APassForAnotherCompany_OrRunOut_DoesNotHold()
    {
        var (key, publicKey) = NewKeys();

        Assert.Equal(PlanPassStatus.OtherCompany, PlanPass.Check(PlanPass.Sign(Payload(Guid.NewGuid().ToString("D")), key), CompanyId, Today, publicKey).Status);
        Assert.Equal(PlanPassStatus.Expired, PlanPass.Check(PlanPass.Sign(Payload(validUntil: "2026-12-29"), key), CompanyId, Today, publicKey).Status);
        Assert.True(PlanPass.Check(PlanPass.Sign(Payload(validUntil: "2026-12-30"), key), CompanyId, Today, publicKey).IsValid);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not a pass")]
    [InlineData("a.b.c")]
    [InlineData("!!!.???")]
    public void SomethingThatIsNotAPass_IsMalformed(string? pass)
    {
        var (_, publicKey) = NewKeys();

        Assert.Equal(PlanPassStatus.Malformed, PlanPass.Check(pass, CompanyId, Today, publicKey).Status);
    }

    [Fact]
    public void ABuildWithNoKey_ChecksNothing()
    {
        var (key, _) = NewKeys();
        var pass = PlanPass.Sign(Payload(), key);

        Assert.Equal(PlanPassStatus.NotConfigured, PlanPass.Check(pass, CompanyId, Today, "").Status);
        Assert.Equal("premium", PlanPass.PlanOf(pass));
        Assert.Null(PlanPass.PlanOf("not a pass"));
    }

    [Fact]
    public void TheReader_HonoursTheClientsPlan_FromACopysManifest_OrACompanysOwnSettings()
    {
        var (key, publicKey) = NewKeys();
        var reader = new SignedPlanPassReader(publicKey);
        var pass = PlanPass.Sign(Payload(), key);

        var copy = new CompanyData();
        copy.Settings.AccountantBooks = new AccountantBooksSettings { Copy = new CopyManifest { CompanyId = CompanyId, PlanPass = pass } };
        var kept = new CompanyData();
        kept.Settings.CompanyId = CompanyId;
        kept.Settings.PlanPass = pass;

        Assert.Equal("premium", reader.ValidPlan(copy, Today));
        Assert.Equal("premium", reader.ValidPlan(kept, Today));
        Assert.Null(reader.ValidPlan(kept, new DateTime(2027, 2, 1)));
    }

    [Fact]
    public void TheReader_IgnoresAPassForAnotherCompany_OrInABuildWithNoKey()
    {
        var (key, publicKey) = NewKeys();
        var other = new CompanyData();
        other.Settings.CompanyId = Guid.NewGuid().ToString("D");
        other.Settings.PlanPass = PlanPass.Sign(Payload(), key);
        var kept = new CompanyData();
        kept.Settings.CompanyId = CompanyId;
        kept.Settings.PlanPass = PlanPass.Sign(Payload(), key);

        Assert.Null(new SignedPlanPassReader(publicKey).ValidPlan(other, Today));
        Assert.Null(new SignedPlanPassReader("").ValidPlan(kept, Today));
    }
}

/// <summary>Which records a copy out locks on the client's side, and the dates the send window offers.</summary>
public class AccountantLockTests
{
    [Fact]
    public void LockableKeys_AreTheRecordsTheAccountantMayChange()
    {
        var client = Client();

        var keys = AccountantLock.LockableKeys(client, Dividing);

        Assert.Contains("expenses/PUR-2026-00001", keys);
        Assert.Contains("invoices/INV-2026-00001", keys);
        Assert.DoesNotContain("expenses/PUR-2026-00002", keys);
        Assert.DoesNotContain(keys, k => k.StartsWith("suppliers/", StringComparison.Ordinal) || k.StartsWith("customers/", StringComparison.Ordinal));
    }

    [Fact]
    public void Fingerprints_ChangeWithTheRecord_ButNotWithABankLineClearingIt()
    {
        var client = Client();
        MakeCopy(client);
        var before = AccountantLock.Fingerprints(client);
        var expense = client.Expenses.Single(e => e.Id == "PUR-2026-00001");

        expense.BankMatched = true;
        expense.BankMatchedDate = new DateTime(2026, 7, 2);
        Assert.Equal(before, AccountantLock.Fingerprints(client));

        expense.Total = 101m;
        Assert.NotEqual(before["expenses/PUR-2026-00001"], AccountantLock.Fingerprints(client)["expenses/PUR-2026-00001"]);
    }

    [Fact]
    public void WithNoCopyOut_NothingIsLocked()
    {
        var client = Client();

        Assert.False(AccountantLock.IsLocked(client, "expenses", "PUR-2026-00001"));
        Assert.Empty(AccountantLock.Fingerprints(client));
        Assert.Empty(AccountantLock.AddedWhileOut(client));
        Assert.False(AccountantLock.IsCopy(client));
    }

    [Fact]
    public void CompanyIdentity_IsMadeOnce_AndKept()
    {
        var settings = new CompanySettings();

        var id = CompanyIdentity.Ensure(settings);

        Assert.True(Guid.TryParse(id, out _));
        Assert.True(settings.ChangesMade);
        Assert.Equal(id, CompanyIdentity.Ensure(settings));
    }

    [Fact]
    public void DividingDates_InTheSixMonthsAfterAYearEnds_OfferThatYearEndFirst()
    {
        var offered = DividingDates.Offered(Client(), new DateTime(2027, 2, 15));

        Assert.Equal(new DividingDateChoice(DividingDateKind.EndOfLastFinancialYear, new DateTime(2026, 12, 31)), offered[0]);
        Assert.Equal(new DateTime(2026, 12, 31), offered.Single(o => o.Kind == DividingDateKind.EndOfLastQuarter).Date);
        Assert.Equal(new DateTime(2027, 1, 31), offered.Single(o => o.Kind == DividingDateKind.EndOfLastMonth).Date);
    }

    [Fact]
    public void DividingDates_LaterInTheYear_OfferTheLastQuarterFirst()
    {
        var offered = DividingDates.Offered(Client(), new DateTime(2026, 12, 30));

        Assert.Equal(new DividingDateChoice(DividingDateKind.EndOfLastQuarter, new DateTime(2026, 9, 30)), offered[0]);
        Assert.Equal(new DateTime(2025, 12, 31), offered.Single(o => o.Kind == DividingDateKind.EndOfLastFinancialYear).Date);
    }

    [Theory]
    [InlineData(4, 1, "2026-09-30")]
    [InlineData(4, 6, "2026-10-05")]
    [InlineData(7, 1, "2026-09-30")]
    public void DividingDates_QuartersRunFromTheStartOfTheFinancialYear(int month, int day, string quarterEnd)
    {
        var client = Client();
        client.Settings.Company.FinancialYearStartMonth = month;
        client.Settings.Company.FinancialYearStartDay = day;

        var offered = DividingDates.Offered(client, new DateTime(2026, 12, 30));

        Assert.Equal(DateTime.Parse(quarterEnd, System.Globalization.CultureInfo.InvariantCulture),
            offered.Single(o => o.Kind == DividingDateKind.EndOfLastQuarter).Date);
    }
}

[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class AccountantCopyModeCollection
{
    public const string Name = "AccountantCopyMode";
}

/// <summary>Emails never leave an accountant's copy, since the copy holds the client's customers.</summary>
[Collection(AccountantCopyModeCollection.Name)]
public class AccountantCopyEmailTests
{
    private sealed record Request(string To);

    private sealed class CountingHandler : HttpMessageHandler
    {
        public int Calls { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""{"success":true}""") });
        }
    }

    [Fact]
    public async Task InACopy_NoEmailIsSent()
    {
        var handler = new CountingHandler();
        using var client = new ArgoEmailClient(new HttpClient(handler), () => ("KEY-1", "device-1"));
        try
        {
            AccountantCopyMode.IsActive = true;
            var response = await client.SendAsync<Request, AccountantPackEmailResponse>("https://example.test/send", new Request("a@b.test"), EmailAuth.LicenseKey);

            Assert.False(response.Success);
            Assert.Equal(AccountantCopyMode.EmailOffCode, response.ErrorCode);
            Assert.Equal(0, handler.Calls);
        }
        finally
        {
            AccountantCopyMode.IsActive = false;
        }

        Assert.True((await client.SendAsync<Request, AccountantPackEmailResponse>("https://example.test/send", new Request("a@b.test"), EmailAuth.LicenseKey)).Success);
        Assert.Equal(1, handler.Calls);
    }
}
