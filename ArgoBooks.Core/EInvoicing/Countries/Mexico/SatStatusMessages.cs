namespace ArgoBooks.Core.EInvoicing.Mexican;

/// <summary>What the SAT's status answers mean for a CFDI the business received, in plain words. The texts are constants because the incoming window translates them when it shows them.</summary>
public static class SatStatusMessages
{
    // The state, first in the status line.
    public const string Current = "Vigente: the SAT has this CFDI as valid.";
    public const string Cancelled = "Cancelado: the supplier cancelled this CFDI with the SAT.";
    public const string NotFound = "The SAT doesn't have this folio fiscal.";
    public const string Unreadable = "The SAT couldn't look this CFDI up from its details.";
    public const string NotChecked = "Not checked with the SAT yet.";
    public const string Unreachable = "Argo Books couldn't reach the SAT. Try again later.";

    // Whether the supplier can still cancel it.
    public const string NotCancellable = "It can't be cancelled while another CFDI relates to it.";
    public const string CancellableWithoutAcceptance = "The supplier can cancel it without asking you.";
    public const string CancellableWithAcceptance = "If the supplier cancels it, you'll be asked to accept in the SAT portal.";

    // Where a cancellation stands.
    public const string WaitingForAcceptance = "The supplier asked the SAT to cancel this CFDI. Accept or reject the request in the SAT portal within three days of it; if you say nothing, it counts as accepted.";
    public const string Refused = "The supplier asked to cancel it and the request was rejected, so it stays valid.";
    public const string CancelledWithAcceptance = "It was cancelled after the request was accepted.";
    public const string CancelledWithoutAcceptance = "It was cancelled without needing your acceptance.";
    public const string CancelledAfterDeadline = "It was cancelled because nobody answered the request within three days.";

    /// <summary>When the answer came, with {0} the date and time.</summary>
    public const string CheckedAt = "Checked {0}.";

    // Warnings shown above the expense choices.
    public const string CancelledWarning = "The supplier cancelled this CFDI, so it no longer backs an expense for tax. Ask the supplier for the CFDI that replaces it.";
    public const string NotFoundWarning = "The SAT doesn't have this folio fiscal. A CFDI stamped moments ago can take a while to reach the SAT; if it still isn't there later, ask the supplier, because a CFDI the SAT doesn't have doesn't count for tax.";
    public const string IssuerListedWarning = "The SAT lists this supplier among businesses that invoice for operations that never took place (article 69-B of the CFF). An expense backed by its CFDI may not count for tax, so talk to your accountant.";

    /// <summary>The status line's text for a state.</summary>
    public static string For(CfdiSatState state) => state switch
    {
        CfdiSatState.Current => Current,
        CfdiSatState.Cancelled => Cancelled,
        CfdiSatState.NotFound => NotFound,
        _ => Unreadable
    };

    public static string? For(CfdiCancellable? cancellable) => cancellable switch
    {
        CfdiCancellable.No => NotCancellable,
        CfdiCancellable.WithoutAcceptance => CancellableWithoutAcceptance,
        CfdiCancellable.WithAcceptance => CancellableWithAcceptance,
        _ => null
    };

    public static string? For(CfdiCancellationStage? stage) => stage switch
    {
        CfdiCancellationStage.WaitingForAcceptance => WaitingForAcceptance,
        CfdiCancellationStage.Refused => Refused,
        CfdiCancellationStage.CancelledWithAcceptance => CancelledWithAcceptance,
        CfdiCancellationStage.CancelledWithoutAcceptance => CancelledWithoutAcceptance,
        CfdiCancellationStage.CancelledAfterDeadline => CancelledAfterDeadline,
        _ => null
    };

    /// <summary>The warnings the answer calls for, most serious first.</summary>
    public static IEnumerable<string> WarningsFor(CfdiSatStatus status)
    {
        if (status.IssuerListed)
            yield return IssuerListedWarning;
        if (status.State == CfdiSatState.Cancelled)
            yield return CancelledWarning;
        else if (status.State == CfdiSatState.NotFound)
            yield return NotFoundWarning;
        else if (status.Cancellation == CfdiCancellationStage.WaitingForAcceptance)
            yield return WaitingForAcceptance;
    }
}
