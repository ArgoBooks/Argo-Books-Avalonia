using ArgoBooks.Core.EInvoicing.Checks;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Routes;
using Xunit;

namespace ArgoBooks.Tests.EInvoicing;

/// <summary>The business rules run on the official sample files, which pass, and on documents broken one rule at a time, which fail with that rule.</summary>
public class EInvoiceChecksTests
{
    private static EInvoiceDocument Read(string path) =>
        EInvoiceModules.TryRead(File.ReadAllBytes(path), Path.GetFileName(path)) ?? throw new InvalidOperationException(path + " was not read.");

    private static string Codes(IEnumerable<EInvoiceProblem> problems) => string.Join(", ", problems.Select(p => p.Code));

    public static TheoryData<string> CenSamples() => [.. EInvoiceTestData.Fixtures("Cen").Select(f => Path.GetFileName(f))];
    public static TheoryData<string> PeppolSamples() => [.. EInvoiceTestData.Fixtures("Peppol").Select(f => Path.GetFileName(f))];
    public static TheoryData<string> XRechnungSamples() => [.. EInvoiceTestData.Fixtures("XRechnung").Select(f => Path.GetFileName(f))];
    public static TheoryData<string> CroatianSamples() => [.. EInvoiceTestData.Fixtures("Croatia").Select(f => Path.GetFileName(f))];

    [Theory]
    [MemberData(nameof(CenSamples))]
    public void TheCenSamples_PassEn16931(string name)
    {
        var problems = EInvoiceChecks.Run(Read(EInvoiceTestData.Fixture("Cen", name)), EInvoiceProfile.En16931);
        Assert.True(problems.Count == 0, Codes(problems));
    }

    [Theory]
    [MemberData(nameof(PeppolSamples))]
    public void ThePeppolSamples_PassPeppolBis(string name)
    {
        var problems = EInvoiceChecks.Run(Read(EInvoiceTestData.Fixture("Peppol", name)), EInvoiceProfile.PeppolBis);
        Assert.True(problems.Count == 0, Codes(problems));
    }

    [Theory]
    [MemberData(nameof(XRechnungSamples))]
    public void TheXRechnungSamples_PassXRechnung(string name)
    {
        var problems = EInvoiceChecks.Run(Read(EInvoiceTestData.Fixture("XRechnung", name)), EInvoiceProfile.XRechnung);
        Assert.True(problems.Count == 0, Codes(problems));
    }

    /// <summary>The Tax Administration's samples are dated 2025 and use a made-up OIB, which today's Schematron refuses as well.</summary>
    [Theory]
    [MemberData(nameof(CroatianSamples))]
    public void TheCroatianSamples_PassHrCius_ApartFromTheirDatesAndMadeUpOib(string name)
    {
        var problems = EInvoiceChecks.Run(Read(EInvoiceTestData.Fixture("Croatia", name)), EInvoiceProfile.HrCius)
            .Where(p => p.Code is not ("HR-BR-40" or "HR-BR-9" or "HR-BR-53"))
            // The leasing sample has no KPD code, which the 2026 Schematron requires on a type 394 invoice.
            .Where(p => !(name.StartsWith("Racun-za-leasing", StringComparison.Ordinal) && p.Code == "HR-BR-25")).ToList();
        Assert.True(problems.Count == 0, Codes(problems));
    }

    [Fact]
    public void AMissingSellerName_IsBr06_PointingAtTheCompany()
    {
        var d = EInvoiceTestData.GermanDocument();
        d.Seller.Name = "";

        var problem = Assert.Single(EInvoiceChecks.Run(d, EInvoiceProfile.En16931));

        Assert.Equal("BR-06", problem.Code);
        Assert.Equal("An Invoice shall contain the Seller name (BT-27).", problem.SystemText);
        Assert.False(string.IsNullOrWhiteSpace(problem.Meaning));
        Assert.NotEmpty(problem.WhatToDo);
        Assert.Equal(EInvoiceFieldTarget.Company, problem.Field!.Target);
    }

    [Fact]
    public void AStandardRatedLineAtZero_IsBrS05_OnThatLine()
    {
        var d = EInvoiceTestData.GermanDocument();
        d.Lines[1].VatRate = 0;

        var problem = Assert.Single(EInvoiceChecks.Run(d, EInvoiceProfile.En16931), p => p.Code == "BR-S-05");

        Assert.Equal(1, problem.Field!.LineIndex);
    }

    [Fact]
    public void TotalsThatDontAddUp_AreReported()
    {
        var d = EInvoiceTestData.GermanDocument();
        d.Totals.TaxInclusive += 1m;

        var codes = EInvoiceChecks.Run(d, EInvoiceProfile.En16931).Select(p => p.Code).ToList();

        Assert.Contains("BR-CO-15", codes);
        Assert.Contains("BR-CO-16", codes);
    }

    [Fact]
    public void OutOfScopeMixedWithStandard_BreaksBrO()
    {
        var d = EInvoiceTestData.GermanDocument();
        d.Lines[1].VatCategory = "O";
        d.Lines[1].VatRate = null;
        Core.EInvoicing.Building.EInvoiceCalculator.Complete(d);

        var codes = EInvoiceChecks.Run(d, EInvoiceProfile.En16931).Select(p => p.Code).ToList();

        Assert.Contains("BR-O-02", codes);
        Assert.Contains("BR-O-11", codes);
        Assert.Contains("BR-O-12", codes);
    }

    [Fact]
    public void XRechnung_NeedsTheBuyerReference()
    {
        var d = EInvoiceTestData.GermanDocument();
        d.BuyerReference = null;

        Assert.Contains(EInvoiceChecks.Run(d, EInvoiceProfile.XRechnung), p => p.Code == "BR-DE-15");
        Assert.Contains(EInvoiceChecks.Run(d, EInvoiceProfile.PeppolBis), p => p.Code == "DE-R-015");
        Assert.DoesNotContain(EInvoiceChecks.Run(d, EInvoiceProfile.En16931), p => p.Code.Contains("DE-"));
    }

    [Fact]
    public void Peppol_AllowsOneNote_ExceptBetweenGermans()
    {
        var d = EInvoiceTestData.GermanDocument();
        d.Notes = [new EInvoiceNote { Text = "One" }, new EInvoiceNote { Text = "Two" }];

        Assert.DoesNotContain(EInvoiceChecks.Run(d, EInvoiceProfile.PeppolBis), p => p.Code == "PEPPOL-EN16931-R002");
        d.Buyer.Address.CountryCode = "AT";
        d.Buyer.VatId = "ATU12345678";
        Assert.Contains(EInvoiceChecks.Run(d, EInvoiceProfile.PeppolBis), p => p.Code == "PEPPOL-EN16931-R002");
    }

    [Fact]
    public void CiusRo_NeedsTheCounty_AndBucharestSectors()
    {
        var d = EInvoiceTestData.GermanDocument();
        d.Seller.Address.CountryCode = "RO";
        d.Seller.VatId = "RO1234567";
        d.Buyer.Address.CountryCode = "RO";
        d.Buyer.Address.Subdivision = "RO-B";
        d.Buyer.Address.City = "Bucuresti";
        d.Currency = "RON";

        var codes = EInvoiceChecks.Run(d, EInvoiceProfile.CiusRo).Select(p => p.Code).ToList();

        Assert.Contains("BR-RO-110", codes);
        Assert.Contains("BR-RO-100", codes);
        d.Seller.Address.Subdivision = "RO-CJ";
        d.Buyer.Address.City = "Sector 3";
        Assert.Empty(EInvoiceChecks.Run(d, EInvoiceProfile.CiusRo));
    }

    [Fact]
    public void HrCius_ChecksTheNumberTheOperatorAndTheKpdCode()
    {
        var d = EInvoiceTestData.GermanDocument();
        d.Number = "1 P1 1";
        d.Seller.Address.CountryCode = "HR";
        d.Seller.VatId = "HR12345678903";

        var codes = EInvoiceChecks.Run(d, EInvoiceProfile.HrCius).Select(p => p.Code).ToList();

        Assert.Contains("HR-BR-1", codes);
        Assert.Contains("HR-BR-2", codes);
        Assert.Contains("HR-BR-9", codes);
        Assert.Contains("HR-BR-25", codes);
        Assert.DoesNotContain("HR-BR-53", codes);
    }

    [Theory]
    [InlineData("12345678903", true)]
    [InlineData("HR98765432106", true)]
    [InlineData("11111111119", true)]
    [InlineData("12345678901", false)]
    [InlineData("1234567890", false)]
    public void Oib_PassesIso7064(string oib, bool valid) => Assert.Equal(valid, HrCiusRules.IsOib(oib));

    [Fact]
    public void EveryRuleArgoChecks_HasItsOfficialWording()
    {
        var d = EInvoiceTestData.GermanDocument();
        d.Seller = new EInvoiceParty();
        d.Buyer = new EInvoiceParty();
        d.Lines.ForEach(l => { l.Name = ""; l.UnitCode = "??"; });
        foreach (var profile in Enum.GetValues<EInvoiceProfile>())
        {
            var missing = EInvoiceChecks.Run(d, profile).Where(p => !p.Code.StartsWith("ARGO-", StringComparison.Ordinal) && p.SystemText == null).Select(p => p.Code);
            Assert.Empty(missing);
        }
    }

    [Fact]
    public void FromSpecification_RecognisesEachProfile()
    {
        foreach (var profile in new[] { EInvoiceProfile.PeppolBis, EInvoiceProfile.XRechnung, EInvoiceProfile.CiusRo, EInvoiceProfile.HrCius, EInvoiceProfile.En16931 })
            Assert.Equal(profile, EInvoiceProfiles.FromSpecification(EInvoiceProfiles.SpecificationId(profile)));
        Assert.Equal(EInvoiceProfile.XRechnung, EInvoiceProfiles.FromSpecification("urn:cen.eu:en16931:2017#compliant#urn:xeinkauf.de:kosit:xrechnung_3.0"));
        Assert.Null(EInvoiceProfiles.FromSpecification("urn:example"));
    }
}
