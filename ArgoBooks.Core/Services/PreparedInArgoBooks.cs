namespace ArgoBooks.Core.Services;

/// <summary>The small "Prepared in Argo Books" link a free plan's invoices, quotes and purchase orders print at the foot of their PDF.</summary>
public static class PreparedInArgoBooks
{
    public const string Text = "Prepared in Argo Books";

    public const string InvoiceSource = "loop-invoice-pdf";
    public const string QuoteSource = "loop-quote-pdf";
    public const string PurchaseOrderSource = "loop-po-pdf";

    /// <summary>Lets the paper on screen take the line off again once its PDF is printed.</summary>
    public const string ElementId = "__argoPreparedIn";

    /// <summary>The download page, always on the live site because the reader is a customer or supplier, never a tester.</summary>
    public static string Url(string source) => $"https://argorobots.com/downloads/?source={source}";

    /// <summary>The line as HTML, in the small grey type the purchase order prints it in.</summary>
    public static string Html(string source) =>
        $"<div id=\"{ElementId}\" style=\"margin: 8px 0 0 0; text-align: center; font-family: Helvetica, Arial, sans-serif; font-size: 8pt;\">"
        + $"<a href=\"{Url(source)}\" style=\"color: #9e9e9e; text-decoration: none;\">{Text}</a></div>";

    /// <summary>The page with the line added after everything else on it.</summary>
    public static string AddTo(string html, string source)
    {
        var end = html.LastIndexOf("</body>", StringComparison.OrdinalIgnoreCase);
        return end < 0 ? html + Html(source) : html.Insert(end, Html(source));
    }
}
