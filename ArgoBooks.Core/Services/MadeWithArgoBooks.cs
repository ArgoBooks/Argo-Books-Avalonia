using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace ArgoBooks.Core.Services;

/// <summary>The small "Made with Argo Books" link the free plan prints at the foot of every document a business gives its customers or suppliers.</summary>
public static class MadeWithArgoBooks
{
    public const string Text = "Made with Argo Books";

    /// <summary>The one source every document's link carries, so the website counts the visitors the line brings as a single referral link.</summary>
    public const string Source = "made-with-argo";

    /// <summary>The home page, always on the live site because the reader is a customer or supplier, never a tester.</summary>
    public const string Url = "https://argorobots.com/?source=" + Source;

    /// <summary>A grey lighter than any text a template prints, so the line never competes with the business's own words.</summary>
    public const string Grey = "#9ca3af";

    /// <summary>The line's size in points, smaller than the smallest text on any template.</summary>
    public const float FontSize = 8f;

    /// <summary>Lets the paper on screen take the line off again once its PDF is printed.</summary>
    public const string ElementId = "__argoMadeWith";

    private const string MarginStyleId = "__argoMadeWithMargin";

    private static readonly string Size = FontSize.ToString(CultureInfo.InvariantCulture) + "pt";

    /// <summary>The line as HTML, centred under the last thing on the page.</summary>
    public static string Html() =>
        $"<div id=\"{ElementId}\" style=\"margin: 24px 0 0 0; padding: 0; text-align: center; font-family: Helvetica, Arial, sans-serif; font-size: {Size}; font-weight: 400; line-height: 1.4;\">"
        + $"<a href=\"{Url}\" style=\"color: {Grey}; text-decoration: none;\">{Text}</a></div>";

    /// <summary>The page with the line added after everything else on it.</summary>
    public static string AddTo(string html)
    {
        var end = html.LastIndexOf("</body>", StringComparison.OrdinalIgnoreCase);
        return end < 0 ? html + Html() : html.Insert(end, Html());
    }

    /// <summary>Moves the line out from under the content into the bottom margin of the printed page, where it is plain text because a margin cannot hold a link.</summary>
    public static readonly string MoveToMarginScript =
        "(function(){var e=document.getElementById('" + ElementId + "');if(e)e.style.display='none';"
        + "if(document.getElementById('" + MarginStyleId + "'))return;"
        + "var s=document.createElement('style');s.id='" + MarginStyleId + "';s.media='print';"
        + "s.textContent='@page { @bottom-center { content: \"" + Text + "\"; font-family: Helvetica, Arial, sans-serif; font-size: " + Size + "; font-weight: 400; color: " + Grey + "; } }';"
        + "document.head.appendChild(s);})();";

    /// <summary>Takes the line off the page again, wherever it was printed.</summary>
    public const string RemoveScript =
        "(function(){['" + ElementId + "','" + MarginStyleId + "'].forEach(function(id){var e=document.getElementById(id);if(e)e.remove();});})();";

    /// <summary>The number of pages in a printed PDF.</summary>
    public static int PageCount(byte[] pdf) =>
        Regex.Matches(Encoding.Latin1.GetString(pdf), @"/Type\s*/Page(?![A-Za-z])").Count;
}
