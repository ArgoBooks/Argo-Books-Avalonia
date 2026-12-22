using ArgoBooks.Core.Services;
using Xunit;

namespace ArgoBooks.Tests.Services.Invariants;

/// <summary>
/// Rules that must hold for any company, checked on companies built from seeds. A failure names its seed, which
/// builds the same company again: set ARGO_INVARIANT_SEEDS to it (for example "7") to run that one alone, or to a
/// range such as "1-300" to look further.
/// </summary>
[Collection("ModalViewModels")]
public class CompanyInvariantTests
{
    private static void NoFailures(int seed, string rule, IReadOnlyCollection<string> failures) =>
        Assert.True(failures.Count == 0,
            $"Seed {seed} breaks \"{rule}\" ({failures.Count} problems):{Environment.NewLine}  " + string.Join(Environment.NewLine + "  ", failures.Take(25)));

    [Theory]
    [MemberData(nameof(Seeds))]
    public async Task TheReportsAgreeWithEachOther(int seed)
    {
        var company = await RandomCompanyMaker.Get(seed);

        NoFailures(seed, "the reports agree with each other", ReportChecks.Run(company));
    }

    [Theory]
    [MemberData(nameof(Seeds))]
    public async Task EveryInvoiceAddsUpToItsPaymentsAndHasTheRightStatus(int seed)
    {
        var company = await RandomCompanyMaker.Get(seed);

        NoFailures(seed, "each invoice's balance and status follow from its payments", InvoiceChecks.Run(company));
    }

    [Theory]
    [MemberData(nameof(Seeds))]
    public async Task SavingAndReopeningTheCompanyChangesNothing(int seed)
    {
        var company = await RandomCompanyMaker.Get(seed);

        NoFailures(seed, "saving and reopening changes nothing", await ReopenChecks.Run(company));
    }

    [Theory]
    [MemberData(nameof(Seeds))]
    public async Task DeletingARecordAndUndoingItBringsItBackExactly(int seed)
    {
        var company = await RandomCompanyMaker.Get(seed);
        using var scope = CompanyScope.Enter(company.Data, company.Rates);

        NoFailures(seed, "delete then undo restores exactly", await DeleteUndoChecks.Run(company));
    }

    [Theory]
    [MemberData(nameof(Seeds))]
    public async Task NoMileageTripIsPaidBackTwice(int seed)
    {
        var company = await RandomCompanyMaker.Get(seed);

        NoFailures(seed, "no trip is paid twice", MileageChecks.Run(company));
    }

    [Theory]
    [MemberData(nameof(Seeds))]
    public async Task EveryLineHoldsItsTaxRateAsAFraction(int seed)
    {
        var company = await RandomCompanyMaker.Get(seed);

        NoFailures(seed, "every line's tax rate is a fraction", LineRateChecks.Run(company));
    }

    [Theory]
    [MemberData(nameof(Seeds))]
    public async Task EveryPaymentGroupHangsTogether(int seed)
    {
        var company = await RandomCompanyMaker.Get(seed);

        PaymentGroupChecks.EveryGroupHangsTogether(company.Data);
    }

    [Theory]
    [MemberData(nameof(Seeds))]
    public async Task HealKeepsEveryAmount(int seed)
    {
        var company = await RandomCompanyMaker.Get(seed);

        NoFailures(seed, "the tax code update keeps every amount", await HealChecks.Run(company));
    }

    public static IEnumerable<object[]> Seeds() => InvariantSeeds.All();
}
