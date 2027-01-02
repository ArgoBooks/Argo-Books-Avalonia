using ArgoBooks.Core.EInvoicing.Records;

namespace ArgoBooks.Core.EInvoicing.French;

/// <summary>What the platform's answers mean, in plain words. The texts are constants because the windows translate them when they show them.</summary>
public static class FrenchPlatformMessages
{
    // Connection test.
    public const string CredentialsMissing = "Enter the client ID and secret of your platform's API application first.";
    public const string CredentialsRefused = "Your platform didn't accept the client ID and secret. Copy them again from the API application in your platform account.";
    public const string NotAllowed = "Your platform refused access. If it is still checking your identity, wait for its email; otherwise check the API application in your platform account.";
    public const string VerificationFailed = "Your platform couldn't confirm that you may act for this company. Contact its support, then test again.";
    public const string VerificationPending = "Connected. Your platform is still checking your identity and your company, and sends nothing until it has. Argo tries again by itself.";
    public const string SirenMismatch = "The company in your platform account has another SIREN than the one in Settings. Check the SIREN, or use the API application of the right company.";
    public const string Unreachable = "Argo Books couldn't reach your platform. Check your internet connection and try again.";
    public const string ConnectedSandbox = "Connected to your platform's sandbox. Nothing sent there reaches a real customer or the tax administration.";
    public const string ConnectedLive = "Connected. Invoices to French businesses now go through your platform.";
    public const string ReceivingElsewhere = "Connected. The national directory sends your SIREN's invoices to another platform, so Argo left it as it is. To receive here, change your receiving platform first.";
    public const string ReceivingRegistered = "Connected. Your SIREN is now listed in the national directory at this platform, so your suppliers' invoices come here.";
    public const string ReceivingNotRegistered = "Connected, but your platform couldn't list your SIREN in the national directory. Check it in your platform account.";
    public const string ReceivingNotChecked = "Connected, but Argo couldn't read the national directory, so your SIREN isn't listed at this platform yet. Argo tries again every hour.";

    // History lines.
    public const string SentToPlatform = "Sent to your platform, which checks it and passes it on";
    public const string StillChecking = "Your platform is still checking it";
    public const string Deposited = "Déposée: your platform checked it and passed it on to the customer's platform";
    public const string RejectedByPlatform = "Rejetée: a platform turned it down before the customer got it";
    public const string RefusedByCustomer = "Refusée: the customer refused it";
    public const string CouldNotReach = "Couldn't reach your platform, trying again soon";
    public const string WaitingForCredentials = "Waiting for a working client ID and secret for your platform";
    public const string WaitingForVerification = "Waiting for your platform to finish checking your identity";
    public const string EnvironmentDoesNotMatch = "Waiting: the platform account is for a different system than this invoice. Test the connection again";
    public const string CashedSent = "Encaissée sent to your platform";
    public const string CashedTakenBack = "Encaissée with a negative amount sent to your platform, since the payments recorded are now less than it was told";
    public const string CashedRefused = "Your platform refused the Encaissée for a payment. Check the payment and the invoice in your platform account";

    // Problems.
    public const string FileRefused = "Your platform refused the invoice file.";
    public const string FileRefusedStep = "Read what the platform says, fix it on the invoice, and send it again with the same number.";
    public const string PlatformRejected = "A platform turned the invoice down before the customer got it, so for tax purposes it was never issued.";
    public const string PlatformRejectedStep = "Read the reason, fix the invoice or the customer's directory address, and send it again with the same number.";
    public const string CustomerRefused = "Your customer refused the invoice, and the tax administration was told.";
    public const string CustomerRefusedStep = "Read their reason, then issue a credit note (avoir) and, if one is owed, a new invoice.";
    public const string Missing = "Your platform no longer has this invoice.";
    public const string MissingStep = "Send it again, or check it in your platform account first.";

    // Statuses the business sends.
    public const string StatusNotSent = "Couldn't reach your platform. Try again in a moment.";
    public const string NotConnected = "Connect your platform in Settings, E-invoicing first.";
    public const string NotOnPlatformYet = "This invoice hasn't reached your platform yet. Try again once it has.";

    // E-reporting.
    public const string ReportRejected = "The tax administration rejected the data. Check the invoices and payments of these days.";
    /// <summary>The notice's page for the e-reporting window, which the app opens when the notice is clicked.</summary>
    public const string EReportingPage = "FrenchEReporting";
    public const string ReminderTitle = "E-reporting due";
    public const string RejectedTitle = "E-reporting rejected";
    public const string ReportRejectedNotice = "The tax administration rejected a period of e-reporting. Open the e-reporting window to see which one and send it again.";
    public const string TransactionsReminder = "Your sales from {0} to {1} have to reach the tax administration by {2}. Open the e-reporting window to send them.";
    public const string PaymentsReminder = "Your payments from {0} to {1} have to reach the tax administration by {2}. Open the e-reporting window to send them.";

    /// <summary>The words for a call that didn't go through.</summary>
    public static string For<T>(FrenchCall<T> call) => call.Outcome switch
    {
        FrenchCallOutcome.Credentials => CredentialsRefused,
        FrenchCallOutcome.NotVerified => NotAllowed,
        FrenchCallOutcome.Unreachable or FrenchCallOutcome.Busy => Unreachable,
        _ => call.PlatformText ?? Unreachable
    };

    public static EInvoiceProblem Problem(string? code, string? systemText, string meaning, string step,
        EInvoiceProblemSource source = EInvoiceProblemSource.TaxSystem) => new()
    {
        Source = source, Code = code ?? string.Empty, SystemText = systemText, Meaning = meaning, WhatToDo = [step]
    };
}
