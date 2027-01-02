using ArgoBooks.Core.Models;
using ArgoBooks.Services;
using Xunit;

namespace ArgoBooks.Tests.Services;

public class PremiumTrialMessagesTests
{
    [Fact]
    public void Titles_UseSingularForOneDay()
    {
        Assert.Equal("You have 1 day of Premium", PremiumTrialMessages.WelcomeTitle(1));
        Assert.Equal("You have 14 days of Premium", PremiumTrialMessages.WelcomeTitle(14));
        Assert.Equal("1 day of Premium left", PremiumTrialMessages.EndingTitle(1));
        Assert.Equal("3 days of Premium left", PremiumTrialMessages.EndingTitle(3));
    }

    [Fact]
    public void UsedSentence_NamesTwoUsesWithPlurals()
    {
        var text = PremiumTrialMessages.UsedSentence(new PremiumTrialUsage { InsightsOpens = 6, ReceiptsScanned = 23 });

        Assert.Equal("During your trial you opened Insights 6 times and scanned 23 receipts.", text);
    }

    [Fact]
    public void UsedSentence_UsesSingularsAndListsThree()
    {
        var text = PremiumTrialMessages.UsedSentence(new PremiumTrialUsage
        {
            PayrollRuns = 1, InsightsOpens = 1, ApiKeysCreated = 1, ReceiptsScanned = 1
        });

        Assert.Equal("During your trial you ran payroll once, opened Insights once and created an API key.", text);
    }

    [Fact]
    public void UsedSentence_PluralPayrollAndKeysAndSignIn()
    {
        var text = PremiumTrialMessages.UsedSentence(new PremiumTrialUsage
        {
            PayrollRuns = 4, ApiKeysCreated = 2, BiometricSignInTurnedOn = true
        });

        Assert.Equal("During your trial you ran payroll 4 times, created 2 API keys and turned on fingerprint or face sign-in.", text);
    }

    [Fact]
    public void EndedNotice_NamesWhatWasUsedAndWhatStays()
    {
        var text = PremiumTrialMessages.EndedNotice(new PremiumTrialUsage { InsightsOpens = 6, ReceiptsScanned = 23 }, offersPayroll: true);

        Assert.Equal(
            "Your Premium trial has ended. During your trial you opened Insights 6 times and scanned 23 receipts. Everything you entered stays in your books.",
            text);
    }

    [Fact]
    public void EndedNotice_MentionsPayRunsKeysAndPasswordWhenUsed()
    {
        var text = PremiumTrialMessages.EndedNotice(
            new PremiumTrialUsage { PayrollRuns = 2, ApiKeysCreated = 1, BiometricSignInTurnedOn = true }, offersPayroll: true);

        Assert.Equal(
            "Your Premium trial has ended. During your trial you ran payroll 2 times, created an API key and turned on fingerprint or face sign-in. " +
            "Everything you entered stays in your books, including your pay runs and pay stubs. " +
            "Your API keys start working again when you upgrade. Until you upgrade, sign in with your password.",
            text);
    }

    [Fact]
    public void EndedNotice_NothingUsed_SuggestsPayrollOnlyWhereItRuns()
    {
        var unused = new PremiumTrialUsage { ReceiptsScanned = 4 };

        Assert.Equal(
            "Your Premium trial has ended. Premium adds a revenue forecast in Insights and more receipt scans each month. " +
            "Premium with payroll also runs your payroll. Everything you entered stays in your books.",
            PremiumTrialMessages.EndedNotice(unused, offersPayroll: true));
        Assert.Equal(
            "Your Premium trial has ended. Premium adds a revenue forecast in Insights and more receipt scans each month. " +
            "Everything you entered stays in your books.",
            PremiumTrialMessages.EndedNotice(unused, offersPayroll: false));
    }

    [Fact]
    public void EndingBody_InvitesWhenNothingUsed()
    {
        Assert.Equal("There is still time to try what Premium adds.", PremiumTrialMessages.EndingBody(new PremiumTrialUsage()));
        Assert.Equal(
            "During your trial you opened Insights 2 times. Everything you entered stays in your books when the trial ends.",
            PremiumTrialMessages.EndingBody(new PremiumTrialUsage { InsightsOpens = 2 }));
    }
}
