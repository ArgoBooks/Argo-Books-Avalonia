using System.Text.Json.Nodes;
using ArgoBooks.Core.EInvoicing.Records;

namespace ArgoBooks.Core.EInvoicing.Greek;

/// <summary>Plain-English texts for what Invopop and AADE answer. They are constants because the windows translate them when they show them, and the translation tool reads constants.</summary>
public static class GreekMessages
{
    public const string ConnectedSandbox = "Connected to Invopop's sandbox. Invoices get a test MARK.";
    public const string ConnectedLive = "Connected to Invopop. Invoices go to myDATA.";
    public const string ConnectedMyDataRefused = "Connected to Invopop, but myDATA didn't accept the user ID and subscription key, so classifications and supplier invoices won't work.";
    public const string ApiKeyMissing = "The Invopop API key is missing.";
    public const string ApiKeyStep = "In Settings, E-invoicing, paste the API key from your Invopop workspace.";
    public const string KeyRefused = "Invopop didn't accept the API key.";
    public const string KeyRefusedStep = "In Settings, E-invoicing, paste a current API key from your Invopop workspace and click Test connection.";
    public const string NoWorkflow = "Connected to Invopop, but the workspace has no workflow that sends invoices to myDATA. Add the IAPR Greece invoice workflow in Invopop and test again.";
    public const string WorkflowMissing = "Argo hasn't found the Invopop workflow that sends invoices to myDATA.";
    public const string WorkflowStep = "In Invopop, add the IAPR Greece invoice workflow, then click Test connection in Settings, E-invoicing.";
    public const string Unreachable = "Argo couldn't reach Invopop. Check the internet connection and try again.";
    public const string MyDataUnreachable = "Argo couldn't reach myDATA. Check the internet connection and try again.";
    public const string MyDataKeysMissing = "Add your myDATA user ID and subscription key in Settings, E-invoicing first.";
    public const string MyDataKeysRefused = "myDATA didn't accept the user ID and subscription key.";
    public const string NoMark = "This supplier invoice has no MARK, so myDATA can't take an answer to it.";

    public const string SentToInvopop = "Sent to Invopop, waiting for myDATA's MARK";
    public const string MarkReceived = "MARK received from myDATA";
    public const string OriginalNotReady = "myDATA hasn't finished recording the original invoice yet, trying again soon";
    public const string IncomeClassified = "Income classification sent to myDATA";
    public const string IncomeRefused = "myDATA didn't accept the income classification. Check the default classification in Settings, E-invoicing.";
    public const string Rejected = "Rejected in myDATA.";
    public const string ExpenseClassified = "Expense classification sent to myDATA.";
    public const string ExpenseRefused = "myDATA didn't accept the expense classification. Check the default expense classification in Settings, E-invoicing.";

    public const string Validation = "Invopop found a problem with the invoice's details.";
    public const string ValidationStep = "Read Invopop's message below, fix the invoice and issue it again.";
    public const string Refused = "myDATA refused the invoice.";
    public const string RefusedStep = "Read myDATA's message below, fix the invoice and issue it again.";
    public const string WrongDate = "myDATA takes an invoice only on the day it is issued.";
    public const string WrongDateStep = "Issue the invoice again dated today.";
    public const string WrongPayment = "myDATA didn't accept the invoice's payment method or its amount.";
    public const string WrongPaymentStep = "Check the payment method on the invoice, then issue it again.";
    public const string NotFound = "myDATA can't find the original invoice this one cites.";
    public const string NotFoundStep = "Check that the original invoice has its MARK, then issue this one again.";
    public const string NotReadable = "myDATA couldn't read the invoice Argo sent.";
    public const string NotReadableStep = "Try again later. If it keeps happening, contact Argo Books support.";
    public const string Unfinished = "Invopop finished the job without a MARK from myDATA.";
    public const string UnfinishedStep = "In Invopop, check that the workflow has the step that sends to myDATA, then issue the invoice again.";

    /// <summary>A problem for one of Invopop's faults or myDATA's errors, with the system's own words kept beside the plain one.</summary>
    public static EInvoiceProblem Problem(string? code, string? message)
    {
        var text = message ?? string.Empty;
        var (meaning, step) = code switch
        {
            "238" => (WrongDate, WrongDateStep),
            "402" or "407" => (WrongPayment, WrongPaymentStep),
            "301" => (NotFound, NotFoundStep),
            "XMLSyntaxError" or "101" => (NotReadable, NotReadableStep),
            "validation" or "invalid" or "gobl" => (Validation, ValidationStep),
            _ => (Refused, RefusedStep)
        };
        return new EInvoiceProblem
        {
            Source = EInvoiceProblemSource.TaxSystem, Code = string.IsNullOrWhiteSpace(code) ? "MYDATA" : code, SystemText = text, Meaning = meaning, WhatToDo = [step]
        };
    }

    public static EInvoiceProblem Fixed(string code, string meaning, string step) => new()
    {
        Source = EInvoiceProblemSource.TaxSystem, Code = code, Meaning = meaning, WhatToDo = [step]
    };

    /// <summary>The text of a JSON value whatever its kind, or null.</summary>
    internal static string? Text(JsonNode? node) => node switch
    {
        null => null,
        JsonValue value when value.TryGetValue<string>(out var text) => text,
        _ => node.ToJsonString()
    };
}
