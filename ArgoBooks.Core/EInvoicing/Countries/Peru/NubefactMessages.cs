namespace ArgoBooks.Core.EInvoicing.Peruvian;

/// <summary>What Nubefact's answers and SUNAT's codes mean, in plain words. The texts are constants because the windows translate them when they show them.</summary>
public static class NubefactMessages
{
    // Connection test.
    public const string NoAccount = "Paste your Nubefact ruta and token first.";
    public const string NotARuta = "This isn't a Nubefact ruta. Copy it again from your Nubefact account, under API (Integración).";
    public const string TokenRefused = "Nubefact didn't accept this token. Copy the token again from the same page as the ruta.";
    public const string RutaRefused = "Nubefact doesn't know this ruta. Copy it again from your Nubefact account, under API (Integración).";
    public const string Suspended = "Nubefact has suspended this account. Check its plan and payment in Nubefact.";
    public const string Unavailable = "Nubefact isn't answering right now. Try again in a few minutes.";
    public const string Connected = "Connected to Nubefact. Every comprobante you issue goes to SUNAT through it.";

    // History lines.
    public const string SentToNubefact = "Sent to Nubefact";
    public const string InDailySummary = "Issued and handed to the customer; Nubefact sends it to SUNAT in the daily summary";
    public const string WaitingForSunat = "Nubefact has the comprobante and is sending it to SUNAT";
    public const string Accepted = "SUNAT accepted the comprobante";
    public const string AcceptedWithObservation = "SUNAT accepted the comprobante with an observation";
    public const string SummaryAccepted = "SUNAT accepted the daily summary with this boleta";
    public const string Rejected = "SUNAT rejected the comprobante";
    public const string Unreachable = "Couldn't reach Nubefact, trying again soon";
    public const string BajaSent = "Comunicación de baja sent to SUNAT through Nubefact";
    public const string BajaAccepted = "SUNAT accepted the baja. The comprobante is voided";
    public const string BajaRejected = "SUNAT didn't accept the baja, so the comprobante stands";
    public const string BajaRefused = "Nubefact couldn't send the baja";

    // What a refusal means and what to do about it.
    public const string TokenNotAccepted = "Nubefact didn't accept your token.";
    public const string TokenStep = "In Settings, E-invoicing, paste the token again from your Nubefact account and press Test connection.";
    public const string RutaNotFound = "Nubefact doesn't know the ruta in your settings.";
    public const string RutaStep = "In Settings, E-invoicing, paste the ruta again from your Nubefact account and press Test connection.";
    public const string AccountSuspended = "Nubefact has suspended your account, so it sends nothing to SUNAT.";
    public const string AccountStep = "Check your plan and payment in Nubefact, then send the comprobante again.";
    public const string Refused = "Nubefact found something on the comprobante that SUNAT wouldn't take.";
    public const string RefusedStep = "Fix what Nubefact's message names, then send the comprobante again.";
    public const string OutOfPeriod = "SUNAT no longer takes a comprobante with this issue date.";
    public const string OutOfPeriodStep = "Issue the sale again with today's date.";
    public const string NumberTaken = "Nubefact already has a comprobante with this series and number, issued outside Argo.";
    public const string NumberTakenStep = "In Settings, E-invoicing, set the series' next number past the last one you issued in Nubefact, then send the comprobante again.";
    public const string SunatRejected = "SUNAT rejected the comprobante, so its number is used up.";
    public const string SunatRejectedStep = "Fix what SUNAT's message names, then send it again. It goes under the next number of its series.";
    public const string OseMissing = "SUNAT doesn't have Nubefact registered as your OSE yet, so it won't take comprobantes Nubefact sends for your RUC.";
    public const string OseMissingStep = "In SUNAT Operaciones en Línea, register Nubefact as your OSE (Empresas, Comprobantes de pago, SEE - OSE).";
    public const string OseTickStep = "In Settings, E-invoicing, tick Nubefact is registered as my OSE with SUNAT.";
}
