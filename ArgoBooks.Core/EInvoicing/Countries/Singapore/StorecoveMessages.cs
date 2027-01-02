using ArgoBooks.Core.EInvoicing.Records;

namespace ArgoBooks.Core.EInvoicing.Singapore;

/// <summary>What Storecove's answers mean, in plain words. The texts are constants because the windows translate them when they show them.</summary>
public static class StorecoveMessages
{
    // Connection test.
    public const string KeyMissing = "Enter your Storecove API key first.";
    public const string KeyRefused = "Storecove didn't accept the API key. Copy it again from the API keys page in Storecove.";
    public const string UenMissing = "Enter your UEN first. Your Peppol ID is made from it.";
    public const string AddressMissing = "Storecove needs your company's street address, city and postal code. Enter them in Settings, Company, then test again.";
    public const string CompanyRefused = "Storecove couldn't set up your company. Check its name, address and postal code in Settings, Company, then test again.";
    public const string Unreachable = "Argo Books couldn't reach Storecove. Check your internet connection and try again.";
    public const string Connected = "Connected to Storecove. Your Peppol ID is registered, so invoices go to your customers over InvoiceNow.";
    public const string ConnectedIrasAsked = "Connected to Storecove. Your Peppol ID is registered, and Storecove emailed your Corppass Admin to authorise sending your invoice data to IRAS.";
    public const string NeedAdmin = "Connected to Storecove. Enter your Corppass Admin's name and email, then test again to register your Peppol ID.";
    public const string AdminAsked = "Connected to Storecove. Storecove emailed your Corppass Admin to authorise your Peppol ID. Test again once they have.";
    public const string AdminStillToAuthorise = "Connected to Storecove. Your Peppol ID waits for your Corppass Admin to authorise it from Storecove's email.";
    public const string AdminRefused = "Your Corppass Admin's authorisation didn't go through. Check their name and email, then test again to send a new request.";
    public const string PeppolIdRefused = "Storecove couldn't register your Peppol ID. Check your UEN, and that no other access point holds your Peppol ID.";

    // History lines.
    public const string SentToStorecove = "Sent to Storecove, which delivers it over InvoiceNow";
    public const string StillSending = "Storecove is still delivering it over InvoiceNow";
    public const string Delivered = "Delivered to the customer's access point";
    public const string IrasReceived = "IRAS received the invoice data";
    public const string IrasRejected = "IRAS refused the invoice data. Read why in the InvoiceNow details";
    public const string WaitingForKey = "Waiting for a working Storecove API key";
    public const string WaitingForPeppolId = "Waiting for your Peppol ID to be authorised through Corppass";
    public const string CouldNotReach = "Couldn't reach Storecove, trying again soon";

    // Refusing a supplier's invoice.
    public const string RejectSent = "Storecove told the supplier you refused the invoice.";
    public const string RejectNotPossible = "Storecove couldn't refuse this invoice. Refuse it in Storecove instead.";

    // Problems.
    public const string FileRefused = "Storecove refused the invoice.";
    public const string FileRefusedStep = "Read what Storecove says, fix it on the invoice, and save it to send it again.";
    public const string DeliveryFailed = "Storecove couldn't deliver the invoice over InvoiceNow.";
    public const string DeliveryFailedStep = "Check the customer's Peppol ID, then save the invoice to send it again, or send them the PDF.";
    public const string CustomerRefused = "Your customer refused the invoice.";
    public const string CustomerRefusedStep = "Read their reason, agree the change with them, and put it right with a credit note.";

    public static EInvoiceProblem Problem(string? code, string? systemText, string meaning, string step, EInvoiceProblemSource source = EInvoiceProblemSource.TaxSystem) => new()
    {
        Source = source, Code = code ?? string.Empty, SystemText = systemText, Meaning = meaning, WhatToDo = [step]
    };

    /// <summary>The problems for an answer that refused a document, with Storecove's own words kept beside the plain ones.</summary>
    public static List<EInvoiceProblem> Refusal(StorecoveAnswer answer)
    {
        var problems = answer.Errors.Select(e => Problem(e.Source, e.Text, FileRefused, FileRefusedStep)).ToList();
        if (problems.Count == 0)
            problems.Add(Problem(((int)answer.Status).ToString(System.Globalization.CultureInfo.InvariantCulture), null, FileRefused, FileRefusedStep));
        return problems;
    }

    /// <summary>Storecove's errors as one line, for a message that quotes them.</summary>
    public static string Said(StorecoveAnswer answer) =>
        answer.Errors.Count > 0 ? string.Join("; ", answer.Errors.Select(e => e.Source is { Length: > 0 } source ? $"{source}: {e.Text}" : e.Text))
            : ((int)answer.Status).ToString(System.Globalization.CultureInfo.InvariantCulture);
}
