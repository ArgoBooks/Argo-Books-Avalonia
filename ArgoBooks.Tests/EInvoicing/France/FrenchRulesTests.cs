using ArgoBooks.Core.EInvoicing.French;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Settings;
using ArgoBooks.Core.Models.Transactions;
using Xunit;

namespace ArgoBooks.Tests.EInvoicing.France;

/// <summary>The French rules the platform work rests on: the Encaissée owed per payment, the reason codes of XP Z12-012 and the reform's start dates.</summary>
public sealed class FrenchRulesTests
{
    // 1,000 € of work at 20 % and 500 € of fittings at 10 %: 1,200 € and 550 € with VAT, 1,750 € in all.
    private static EInvoiceDocument TwoRates() => new()
    {
        VatBreakdown =
        [
            new EInvoiceVatBreakdown { Rate = 20m, TaxableAmount = 1000m, TaxAmount = 200m, Category = "S" },
            new EInvoiceVatBreakdown { Rate = 10m, TaxableAmount = 500m, TaxAmount = 50m, Category = "S" }
        ]
    };

    private static Payment Paid(decimal amount, DateTime on, bool refund = false) => new() { Amount = amount, Date = on, IsRefund = refund, CreatedAt = on };

    [Fact]
    public void APayment_IsSharedOverTheRates_WithTheRoundingOnTheLast()
    {
        var shares = FrenchCashing.Split(TwoRates(), 1000m);

        Assert.Equal([(20m, 685.71m), (10m, 314.29m)], shares.Select(s => (s.Rate, s.Amount)));
    }

    [Fact]
    public void OnlyWhatIsNotYetReported_IsOwed_PaymentByPayment()
    {
        var track = new FrenchInvoiceTrack { Events = [new FrenchStatusEvent { Code = FrenchStatuses.Cashed, Amount = 1000m }] };
        var payments = new[]
        {
            Paid(1000m, new DateTime(2027, 10, 5)), Paid(750m, new DateTime(2027, 10, 12)), Paid(-100m, new DateTime(2027, 10, 13), refund: true)
        };

        var due = Assert.Single(FrenchCashing.Due(payments, track, TwoRates()));

        Assert.Equal((new DateOnly(2027, 10, 12), 750m), (due.Day, due.Amount));
        Assert.Equal(750m, due.ByRate.Sum(r => r.Amount));
    }

    [Theory]
    [InlineData(false, FrenchVatRegime.MonthlyReal, FrenchOperationCategory.Services, true)]
    [InlineData(false, FrenchVatRegime.MonthlyReal, FrenchOperationCategory.Both, true)]
    [InlineData(false, FrenchVatRegime.MonthlyReal, FrenchOperationCategory.Goods, false)]
    [InlineData(true, FrenchVatRegime.MonthlyReal, FrenchOperationCategory.Services, false)]
    [InlineData(false, FrenchVatRegime.Franchise, FrenchOperationCategory.Services, false)]
    public void TheEncaissee_IsOwedOnServicesOnly_WhenVatFallsDueOnPayment(bool debits, FrenchVatRegime regime, FrenchOperationCategory category, bool owed) =>
        Assert.Equal(owed, FrenchCashing.Applies(new FranceEInvoiceSettings { VatOnDebits = debits, VatRegime = regime }, category));

    [Fact]
    public void ARefusal_OffersOnlyTheReasonsTheAnnexAllowsForIt()
    {
        var codes = FrenchReasons.Refusal.Select(r => r.Code).ToList();

        Assert.DoesNotContain("AUTRE", codes);
        Assert.Contains("DOUBLON", codes);
        Assert.Equal(codes.Count, codes.Distinct().Count());
        Assert.DoesNotContain("LIVR_INCOMP", codes);
        Assert.Contains(FrenchReasons.Dispute, r => r is { Code: "AUTRE", NeedsNote: true });
        Assert.Equal(["JUSTIF_ABS", "CMD_ERR", "REF_CT_ABSENT", "COORD_BANC_ERR", "REF_ERR"], FrenchReasons.Suspension.Select(r => r.Code));
    }

    [Theory]
    [InlineData("DOUBLON", "Facture en doublon (déjà émise / réçue)")]
    [InlineData("CMD_ERR", "N° de COMMANDE Incorrect ou manquant")]
    [InlineData("REJ_SEMAN", "Rejet pour erreur sémantique")]
    [InlineData("IRR_SYNTAX", "Flux irrecevable")]
    [InlineData("XYZ", null)]
    public void EachReasonCode_ReadsWithItsOfficialLabel(string code, string? label) => Assert.Equal(label, FrenchReasons.Label(code));

    [Theory]
    [InlineData(FrenchCompanySize.Large, 2026, 9, 1)]
    [InlineData(FrenchCompanySize.Eti, 2026, 9, 1)]
    [InlineData(FrenchCompanySize.Pme, 2027, 9, 1)]
    [InlineData(FrenchCompanySize.Micro, 2027, 9, 1)]
    public void SendingStarts_OnTheDayTheSizeSets(FrenchCompanySize size, int year, int month, int day) =>
        Assert.Equal(new DateOnly(year, month, day), FrenchStatuses.SendingStart(size));

    [Fact]
    public void ARejection_OutweighsEverythingBeforeIt_AndARefusalEndsTheInvoice()
    {
        FrenchInvoiceTrack Track(params int[] codes) => new() { Events = [.. codes.Select(c => new FrenchStatusEvent { Code = c })] };

        Assert.Equal(EInvoiceStatus.Sending, FrenchStatuses.StatusOf(Track()));
        Assert.Equal(EInvoiceStatus.Accepted, FrenchStatuses.StatusOf(Track(200, 201, 202, 203)));
        Assert.Equal(EInvoiceStatus.RejectedByCustomer, FrenchStatuses.StatusOf(Track(200, 203, 210)));
        Assert.Equal(EInvoiceStatus.Rejected, FrenchStatuses.StatusOf(Track(200, 213)));
        Assert.Equal(EInvoiceStatus.Rejected, FrenchStatuses.StatusOf(Track(FrenchStatuses.Inadmissible)));
    }
}
