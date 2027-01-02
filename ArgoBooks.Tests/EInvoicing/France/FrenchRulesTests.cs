using ArgoBooks.Core.EInvoicing.French;
using ArgoBooks.Core.Enums;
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

    private static readonly DateOnly Today = new(2027, 10, 20);

    private static Payment Paid(decimal amount, DateTime on, bool refund = false) => new() { Amount = amount, Date = on, IsRefund = refund, CreatedAt = on };

    private static FrenchInvoiceTrack Reported(decimal amount) => new() { Events = [new FrenchStatusEvent { Code = FrenchStatuses.Cashed, Amount = amount }] };

    [Fact]
    public void APayment_IsSharedOverTheRates_WithTheRoundingOnTheLast()
    {
        var shares = FrenchCashing.Split(TwoRates(), 1000m);

        Assert.Equal([(20m, 685.71m), (10m, 314.29m)], shares.Select(s => (s.Rate, s.Amount)));
    }

    [Fact]
    public void OnlyWhatIsNotYetReported_IsOwed_PaymentByPayment_LessWhatWasPaidBack()
    {
        var payments = new[]
        {
            Paid(1000m, new DateTime(2027, 10, 5)), Paid(750m, new DateTime(2027, 10, 12)), Paid(-100m, new DateTime(2027, 10, 13), refund: true)
        };

        var due = Assert.Single(FrenchCashing.Due(payments, Reported(1000m), TwoRates(), Today));

        Assert.Equal((new DateOnly(2027, 10, 12), 650m), (due.Day, due.Amount));
        Assert.Equal(650m, due.ByRate.Sum(r => r.Amount));
    }

    [Fact]
    public void ARefundAfterTheEncaissee_IsSentAsANegativeEncaissee_OnTheRefundsDay()
    {
        var payments = new[] { Paid(1750m, new DateTime(2027, 10, 5)), Paid(-350m, new DateTime(2027, 10, 18), refund: true) };

        var due = Assert.Single(FrenchCashing.Due(payments, Reported(1750m), TwoRates(), Today));

        Assert.Equal((new DateOnly(2027, 10, 18), -350m), (due.Day, due.Amount));
        Assert.Equal([(20m, -240m), (10m, -110m)], due.ByRate.Select(r => (r.Rate, r.Amount)));
        Assert.Equal(1400m, FrenchCashing.Received(payments));
    }

    [Fact]
    public void ADeletedPayment_TakesItsEncaisseeBackToday_AndACreditNoteMovesNoMoney()
    {
        var creditNote = new Payment { Amount = -200m, Date = new DateTime(2027, 10, 6), IsRefund = true, IsCreditNote = true };

        var due = Assert.Single(FrenchCashing.Due([creditNote], Reported(1000m), TwoRates(), Today));

        Assert.Equal((Today, -1000m), (due.Day, due.Amount));
        Assert.Equal(0m, FrenchCashing.Received([creditNote]));
        Assert.Empty(FrenchCashing.Due([Paid(1000m, new DateTime(2027, 10, 5)), creditNote], Reported(1000m), TwoRates(), Today));
    }

    [Theory]
    [InlineData(false, FrenchVatRegime.MonthlyReal, true)]
    [InlineData(true, FrenchVatRegime.MonthlyReal, false)]
    [InlineData(false, FrenchVatRegime.Franchise, true)]
    public void PaymentsAreReported_UnlessVatIsDueOnInvoicing(bool debits, FrenchVatRegime regime, bool reported)
    {
        var settings = new FranceEInvoiceSettings { VatOnDebits = debits, VatRegime = regime };

        Assert.Equal(reported, FrenchReports.ReportsPayments(settings));
        Assert.Equal(reported, FrenchReports.Kinds(settings).Contains(FrenchReportKind.Payments));
        Assert.Contains(FrenchReportKind.Transactions, FrenchReports.Kinds(settings));
    }

    [Fact]
    public void TwoPeriodsDueTheSameDay_EachGetTheirOwnReminder()
    {
        var day = new DateOnly(2027, 10, 25);
        var sales = FrenchReportCalendar.For(FrenchVatRegime.MonthlyReal, FrenchReportKind.Transactions, day);
        var payments = FrenchReportCalendar.For(FrenchVatRegime.MonthlyReal, FrenchReportKind.Payments, day);

        Assert.Equal(sales.Due, payments.Due);
        Assert.NotEqual(FrenchReports.ReminderKey(sales), FrenchReports.ReminderKey(payments));
    }

    [Theory]
    [InlineData("regular", SalesTaxFrequency.Monthly, false, FrenchVatRegime.MonthlyReal, true)]
    [InlineData("services-cash-basis", SalesTaxFrequency.Monthly, true, FrenchVatRegime.MonthlyReal, false)]
    [InlineData("services-cash-basis", SalesTaxFrequency.Quarterly, true, FrenchVatRegime.QuarterlyReal, false)]
    [InlineData("franchise", SalesTaxFrequency.Yearly, false, FrenchVatRegime.Franchise, false)]
    public void ANewSetup_TakesItsRegimeFromHowTheVatIsFiled(string method, SalesTaxFrequency frequency, bool cashBasis, FrenchVatRegime regime, bool debits)
    {
        var data = FrenchKit.Company();
        var home = data.Settings.Company.SalesTaxRegistrations.Single();
        (home.FilingMethodId, home.Frequency, home.CashBasis) = (method, frequency, cashBasis);
        var settings = new FranceEInvoiceSettings();

        FrenchReports.FillFromFiling(data, settings);

        Assert.Equal((regime, debits), (settings.VatRegime, settings.VatOnDebits));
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
        Assert.Contains(FrenchReasons.Refusal, r => r is { Code: "TRANSAC_INC", Choice: FrenchReasons.UnknownTransactionChoice });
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
    [InlineData("TRANSAC_INC", "Transaction inconnue")]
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
