using System.Text;
using System.Text.RegularExpressions;

namespace ArgoBooks.UsPayrollRates;

/// <summary>Sets <c>"carriedForward": true</c> on a rate file's top-level object, or on each entry of a top-level array, editing the text so the rest of the file keeps its layout.</summary>
internal static partial class CarriedForward
{
    [GeneratedRegex(@"""carriedForward""\s*:\s*(true|false)")]
    private static partial Regex Flag();

    public static string Mark(string json)
    {
        List<(int Open, int Close)> entries = Entries(json);
        var text = new StringBuilder(json);

        // From the last entry back, so an edit never moves an entry still to come.
        foreach ((int open, int close) in Enumerable.Reverse(entries))
        {
            string entry = json[open..(close + 1)];
            Match flag = Flag().Match(entry);
            if (flag.Success)
            {
                Group value = flag.Groups[1];
                text.Remove(open + value.Index, value.Length).Insert(open + value.Index, "true");
                continue;
            }

            int next = open + 1;
            while (next < json.Length && char.IsWhiteSpace(json[next]))
            {
                next++;
            }

            // The new line copies the spacing that comes before the entry's first field, so it lines up with it.
            string spacing = json[(open + 1)..next];
            string insert = json[next] == '}'
                ? "\"carriedForward\": true"
                : spacing.Contains('\n') ? spacing + "\"carriedForward\": true," : " \"carriedForward\": true,";
            text.Insert(open + 1, insert);
        }

        return text.ToString();
    }

    // The objects at the top of the file: the root object, or each object directly inside a root array.
    private static List<(int Open, int Close)> Entries(string json)
    {
        var entries = new List<(int, int)>();
        bool inString = false;
        int depth = 0;
        int rootArray = -1;
        int start = -1;
        for (int i = 0; i < json.Length; i++)
        {
            char c = json[i];
            if (inString)
            {
                if (c == '\\')
                {
                    i++;
                }
                else if (c == '"')
                {
                    inString = false;
                }

                continue;
            }

            switch (c)
            {
                case '"':
                    inString = true;
                    break;
                case '[' or '{':
                    if (depth == 0 && c == '[')
                    {
                        rootArray = i;
                    }

                    if (c == '{' && depth == (rootArray >= 0 ? 1 : 0))
                    {
                        start = i;
                    }

                    depth++;
                    break;
                case ']' or '}':
                    depth--;
                    if (c == '}' && depth == (rootArray >= 0 ? 1 : 0) && start >= 0)
                    {
                        entries.Add((start, i));
                        start = -1;
                    }

                    break;
            }
        }

        return entries;
    }
}
