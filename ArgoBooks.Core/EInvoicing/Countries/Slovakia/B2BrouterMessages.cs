using System.Net;
using ArgoBooks.Core.EInvoicing.Records;

namespace ArgoBooks.Core.EInvoicing.Slovak;

/// <summary>What B2Brouter's answers and states mean, in plain words. The texts are constants because the windows translate them when they show them.</summary>
public static class B2BrouterMessages
{
    // Connection test.
    public const string KeyMissing = "Enter your B2Brouter API key first.";
    public const string KeyRefused = "B2Brouter didn't accept the API key. Copy it again from the Developers tab in B2Brouter.";
    public const string KeyNotAllowed = "This API key isn't allowed to send invoices. In B2Brouter's Developers tab, give it Writing access to accounts and invoices, or use the standard key.";
    public const string NoCompany = "This API key has no company in B2Brouter yet. Add your company in B2Brouter, then test again.";
    public const string SeveralCompanies = "Your B2Brouter group has several companies, and none has this company's IČ DPH. Add the IČ DPH to the right company in B2Brouter, then test again.";
    public const string AccessRefused = "B2Brouter refused access to this company. Check in B2Brouter that the company is active and the key belongs to it.";
    public const string NotSlovak = "The company in B2Brouter isn't set up in Slovakia. Choose Slovakia as its country in B2Brouter, then test again.";
    public const string SandboxKeyForLive = "This is a sandbox key, which starts with test_. To send real invoices, make a live API key in B2Brouter's Developers tab and enter it here.";
    public const string Unreachable = "Argo Books couldn't reach B2Brouter. Check your internet connection and try again.";
    public const string ConnectedSandbox = "Connected to B2Brouter's sandbox. Sandbox invoices aren't delivered.";
    public const string ConnectedLive = "Connected to B2Brouter. Invoices now go to your customers over Peppol.";
    public const string PlanFormat = "{0} of {1} transactions used";

    // History lines.
    public const string SentToB2Brouter = "Sent to B2Brouter, which delivers it over Peppol";
    public const string StillSending = "B2Brouter is still delivering it over Peppol";
    public const string Delivered = "Delivered to your customer over Peppol";
    public const string NotOnPeppol = "Your customer isn't on Peppol yet, so B2Brouter couldn't deliver it. Send them the PDF";
    public const string RefusedByCustomer = "Your customer refused it";
    public const string TaxDataReported = "The Financial Administration received the invoice's tax data";
    public const string TaxDataRefused = "The Financial Administration refused the invoice's tax data. Make a corrective invoice to put it right";
    public const string TaxDataNotReported = "B2Brouter couldn't report the invoice's tax data to the Financial Administration yet";
    public const string WaitingForKey = "Waiting for a working B2Brouter API key";
    public const string KeyDoesNotMatch = "Waiting: the B2Brouter API key is for a different system than this invoice. Test the connection again";

    // Refusing a supplier's invoice.
    public const string RejectSent = "B2Brouter told the supplier you refused the invoice.";
    public const string RejectNotPossible = "B2Brouter couldn't refuse this invoice. Refuse it in B2Brouter instead.";

    // Problems.
    public const string FileRefused = "B2Brouter refused the invoice file.";
    public const string FileRefusedStep = "Read what B2Brouter says, fix it on the invoice, and save it to send it again.";
    public const string DeliveryFailed = "B2Brouter couldn't deliver the invoice over Peppol.";
    public const string DeliveryFailedStep = "Read what B2Brouter says, fix the invoice or the customer's details, and save it to send it again.";
    public const string WrongAddress = "Your customer's Peppol provider says their Peppol address is wrong.";
    public const string WrongAddressStep = "Check the customer's DIČ and Peppol address, then save the invoice to send it again.";
    public const string FileFault = "Your customer's Peppol provider found a mistake in the file.";
    public const string Missing = "B2Brouter no longer has this invoice, for example because it was deleted there.";
    public const string MissingStep = "Save the invoice to send it again, or check it in B2Brouter first.";
    public const string CustomerRefused = "Your customer refused the invoice.";
    public const string CustomerRefusedStep = "Read their reason, agree the change with them, and put it right with a corrective invoice.";

    /// <summary>The problem for an answer that refused a file or a send, with B2Brouter's own words kept beside the plain ones.</summary>
    public static List<EInvoiceProblem> Refusal(B2BrouterAnswer answer, IEnumerable<string>? extra = null)
    {
        var problems = answer.Errors.Select(e => Problem(e.Code, e.Text, FileRefused, FileRefusedStep)).ToList();
        problems.AddRange((extra ?? []).Select(text => Delivery(text)));
        if (problems.Count == 0)
            problems.Add(Problem(((int)answer.Status).ToString(System.Globalization.CultureInfo.InvariantCulture), null, FileRefused, FileRefusedStep));
        return problems;
    }

    /// <summary>The problem for one reason a delivery failed, such as "REJ_ADR: Invalid receiver endpoint ID".</summary>
    public static EInvoiceProblem Delivery(string text)
    {
        var colon = text.IndexOf(':');
        var code = colon is > 0 and <= 40 && !text[..colon].Contains(' ') ? text[..colon].Trim() : null;
        var (meaning, step) = code?.ToUpperInvariant() switch
        {
            "REJ_ADR" or "REC" => (WrongAddress, WrongAddressStep),
            "SV" or "BV" or "REJ_SYN" or "REJ_SEM" => (FileFault, FileRefusedStep),
            _ => (DeliveryFailed, DeliveryFailedStep)
        };
        return Problem(code, text, meaning, step, EInvoiceProblemSource.TaxSystem);
    }

    public static EInvoiceProblem Problem(string? code, string? systemText, string meaning, string step, EInvoiceProblemSource source = EInvoiceProblemSource.TaxSystem) => new()
    {
        Source = source, Code = code ?? string.Empty, SystemText = systemText, Meaning = meaning, WhatToDo = [step]
    };

    /// <summary>The words for an HTTP answer that said the key can't be used.</summary>
    public static string KeyText(B2BrouterAnswer answer) =>
        answer.Errors.Any(e => e.Text.Contains("insufficient permissions", StringComparison.OrdinalIgnoreCase)) ? KeyNotAllowed
        : answer.Errors.Any(e => e.Code == "no_account_group") ? NoCompany
        : answer.Status == HttpStatusCode.Forbidden ? AccessRefused
        : KeyRefused;

    /// <summary>Whether an answer means the key itself is the problem, so the outbox waits for the business to fix it.</summary>
    public static bool IsKeyProblem(B2BrouterAnswer answer) => answer.Status is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden;

    /// <summary>Whether an answer is worth asking again later: rate limits, conflicts and B2Brouter's own outages.</summary>
    public static bool IsPassing(B2BrouterAnswer answer) =>
        answer.Status is HttpStatusCode.TooManyRequests or HttpStatusCode.Conflict or HttpStatusCode.RequestTimeout || (int)answer.Status >= 500;
}
