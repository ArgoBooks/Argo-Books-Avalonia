using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.Core.Services.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us.Engine;
using Xunit;
using static ArgoBooks.Tests.Services.Payroll.Us.Engine.UsEngineTestData;

namespace ArgoBooks.Tests.Services.Payroll.Us.Engine;

/// <summary>Reciprocity decided once, by the engine, from the home state's list, whichever box records the employee's certificate.</summary>
public class UsReciprocityTests
{
    // Every case pays 2,000 biweekly on 2026-07-15 with blank forms.
    private static UsPayResult Pay(string work, string home, UsEmployee us) =>
        new UsPayrollEngine().Calculate(Input(Employee(work, home, us), UsTestEditions.Load("2026-07"), 2000m));

    private static UsEmployee WithForm(params (string Key, string Value)[] fields)
    {
        var us = new UsEmployee();
        foreach ((string key, string value) in fields)
        {
            us.StateForm.Fields[key] = value;
        }

        return us;
    }

    private static decimal? State(UsPayResult result, string state) =>
        result.Taxes.FirstOrDefault(t => t.Code == UsTaxCodes.State(state))?.Employee;

    [Fact]
    public void MichiganWithholdsAnOhioResidentWhoGaveNoCertificate()
    {
        // Form 446: 2,000 x 4.25% = 85.00.
        UsPayResult result = Pay("MI", "OH", new UsEmployee());

        Assert.Equal(85.00m, State(result, "MI"));
        Assert.Null(State(result, "OH"));
    }

    [Fact]
    public void OhioWithholdsInsteadOfMichiganWhenTheCertificateIsFiled()
    {
        // Ohio formula before August: TW 52,000; 25,950 x 2.99% = 775.905 + 462.39 = 1,238.295 / 26 = 47.63.
        UsPayResult result = Pay("MI", "OH", new UsEmployee { HomeStateCertificateFiled = true });

        Assert.Null(State(result, "MI"));
        Assert.Equal(47.63m, State(result, "OH"));
    }

    [Fact]
    public void ADistrictD4DomicileAnswerMakesVirginiaWithholdInstead()
    {
        // Virginia as below: 85.73; the District can't tax a nonresident, and its D-4 line 5 is the employee's claim.
        UsPayResult result = Pay("DC", "VA", WithForm(("domicileElsewhere", "true")));

        Assert.Null(State(result, "DC"));
        Assert.Equal(85.73m, State(result, "VA"));
    }

    [Fact]
    public void AHomeOutsideTheTablesNeverRefusesTheRunThroughAReciprocityClaim()
    {
        // Puerto Rico isn't in the tables and can list no work state, so Kentucky withholds as for any nonresident.
        UsPayResult byWorkForm = Pay("KY", "PR", WithForm(("exemption", "reciprocal")));
        UsPayResult byCertificate = Pay("KY", "PR", new UsEmployee { HomeStateCertificateFiled = true });

        Assert.NotNull(State(byWorkForm, "KY"));
        Assert.Equal(State(byWorkForm, "KY"), State(byCertificate, "KY"));
        Assert.Null(byWorkForm.HomeWithholdingState);
    }

    [Fact]
    public void AMarylandLine4ClaimMakesVirginiaWithholdInstead()
    {
        // Virginia: 52,000 - 8,750 = 43,250; 720 + 5.75% x 26,250 = 2,229.375, rounded to 2,229 / 26 = 85.73.
        UsPayResult result = Pay("MD", "VA", WithForm(("line4", "true")));

        Assert.Null(State(result, "MD"));
        Assert.Equal(85.73m, State(result, "VA"));
    }

    [Fact]
    public void AMarylandLine5ClaimMakesPennsylvaniaWithholdInstead()
    {
        // REV-415: 2,000 x 3.07% = 61.40.
        UsPayResult result = Pay("MD", "PA", WithForm(("line5", "true")));

        Assert.Null(State(result, "MD"));
        Assert.Equal(61.40m, State(result, "PA"));
    }

    [Fact]
    public void TheKentuckyReciprocalExemptionMakesOhioWithholdInstead()
    {
        // Ohio as above: 47.63.
        UsPayResult result = Pay("KY", "OH", WithForm(("exemption", "reciprocal")));

        Assert.Null(State(result, "KY"));
        Assert.Equal(47.63m, State(result, "OH"));
    }

    [Fact]
    public void TheKentuckyReciprocalExemptionDoesNothingForAStateWithoutAnAgreement()
    {
        // 42A003: 52,000 - 3,360 = 48,640 x 3.5% = 1,702.40 / 26 = 65.48.
        UsPayResult result = Pay("KY", "TN", WithForm(("exemption", "reciprocal")));

        Assert.Equal(65.48m, State(result, "KY"));
    }

    [Fact]
    public void TheOhioReciprocityBoxMakesPennsylvaniaWithholdInstead()
    {
        // REV-415: 2,000 x 3.07% = 61.40.
        UsPayResult result = Pay("OH", "PA", WithForm(("reciprocityResident", "true")));

        Assert.Null(State(result, "OH"));
        Assert.Equal(61.40m, State(result, "PA"));
    }

    [Fact]
    public void TheOhioReciprocityBoxDoesNothingForAStateWithoutAnAgreement()
    {
        // Illinois has no agreement with Ohio, so Ohio withholds 47.63 as above.
        UsPayResult result = Pay("OH", "IL", WithForm(("reciprocityResident", "true")));

        Assert.Equal(47.63m, State(result, "OH"));
    }

    [Theory]
    [InlineData("MD", "VA", true)]
    [InlineData("MI", "OH", true)]
    [InlineData("KY", "TN", false)]
    [InlineData("NY", "NJ", false)]
    public void ReciprocityAppliesOnlyToPairsTheHomeStateLists(string work, string home, bool expected)
    {
        UsPayrollRateTable rates = UsTestEditions.Load("2026-07");

        Assert.Equal(expected, UsPayrollEngine.HasReciprocity(rates, home, work, PayDate));
    }
}
