using ArgoBooks.Core.Models;
using ArgoBooks.Core.Services;
using ArgoBooks.Localization;

namespace ArgoBooks.Services;

/// <summary>What the trial's dashboard cards and its end notice say, built from what was used during it.</summary>
public static class PremiumTrialMessages
{
    public static string WelcomeTitle(int daysLeft) => daysLeft == 1
        ? "You have 1 day of Premium".Translate()
        : "You have {0} days of Premium".TranslateFormat(daysLeft);

    public static string EndingTitle(int daysLeft) => daysLeft == 1
        ? "1 day of Premium left".Translate()
        : "{0} days of Premium left".TranslateFormat(daysLeft);

    /// <summary>The line under the last-days card's title: what was used and that it all stays, or an invitation when nothing only Premium unlocks was used.</summary>
    public static string EndingBody(PremiumTrialUsage usage) => UsedSentence(usage) is { } used
        ? used + " " + "Everything you entered stays in your books when the trial ends.".Translate()
        : "There is still time to try what Premium adds.".Translate();

    /// <summary>"During your trial you scanned 23 receipts and opened Insights 6 times.", or null when nothing only Premium unlocks was used.</summary>
    public static string? UsedSentence(PremiumTrialUsage usage)
    {
        var parts = PremiumTrialUsageTracker.Named(usage).Select(Describe).ToList();
        var list = parts.Count switch
        {
            0 => null,
            1 => parts[0],
            2 => "{0} and {1}".TranslateFormat(parts[0], parts[1]),
            _ => "{0}, {1} and {2}".TranslateFormat(parts[0], parts[1], parts[2])
        };
        return list == null ? null : "During your trial you {0}.".TranslateFormat(list);
    }

    /// <summary>The upgrade screen's note when the trial has run out.</summary>
    public static string EndedNotice(PremiumTrialUsage usage, bool offersPayroll)
    {
        var lines = new List<string> { "Your Premium trial has ended.".Translate() };
        if (UsedSentence(usage) is { } used)
        {
            lines.Add(used);
        }
        else
        {
            lines.Add("Premium adds a revenue forecast in Insights and more receipt scans each month.".Translate());
            if (offersPayroll)
                lines.Add("Premium with payroll also runs your payroll.".Translate());
        }

        lines.Add(usage.PayrollRuns > 0
            ? "Everything you entered stays in your books, including your pay runs and pay stubs.".Translate()
            : "Everything you entered stays in your books.".Translate());
        if (usage.ApiKeysCreated > 0)
            lines.Add("Your API keys start working again when you upgrade.".Translate());
        if (usage.BiometricSignInTurnedOn)
            lines.Add("Until you upgrade, sign in with your password.".Translate());

        return string.Join(" ", lines);
    }

    private static string Describe(PremiumTrialUseCount item) => item switch
    {
        { Use: PremiumTrialUse.PayrollRun, Count: 1 } => "ran payroll once".Translate(),
        { Use: PremiumTrialUse.PayrollRun } => "ran payroll {0} times".TranslateFormat(item.Count),
        { Use: PremiumTrialUse.InsightsOpened, Count: 1 } => "opened Insights once".Translate(),
        { Use: PremiumTrialUse.InsightsOpened } => "opened Insights {0} times".TranslateFormat(item.Count),
        { Use: PremiumTrialUse.ApiKeyCreated, Count: 1 } => "created an API key".Translate(),
        { Use: PremiumTrialUse.ApiKeyCreated } => "created {0} API keys".TranslateFormat(item.Count),
        { Use: PremiumTrialUse.BiometricSignInTurnedOn } => "turned on fingerprint or face sign-in".Translate(),
        { Count: 1 } => "scanned 1 receipt".Translate(),
        _ => "scanned {0} receipts".TranslateFormat(item.Count)
    };
}
