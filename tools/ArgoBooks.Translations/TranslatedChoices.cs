namespace ArgoBooks.Translations;

/// <summary>Finds the literals of a choice in parentheses that is handed to Translate, as in (paid ? "Paid {0}" : "Due {0}").TranslateFormat(date).</summary>
internal static class TranslatedChoices
{
    private enum Kind { Text, OtherString, Word, Symbol }

    private readonly record struct Token(Kind Kind, string Value);

    /// <summary>Words that can come straight before an expression in parentheses, unlike the name of a method being called.</summary>
    private static readonly HashSet<string> WordsBeforeExpression = new(StringComparer.Ordinal)
    {
        "return", "await", "throw", "in", "when", "case", "else", "is", "and", "or", "not", "yield"
    };

    /// <summary>Returns the source text of each branch of a conditional and each arm of a switch whose result is translated.</summary>
    public static IEnumerable<string> Find(string source)
    {
        var tokens = Tokenize(source);
        var opens = new Stack<int>();
        var found = new List<string>();
        for (var i = 0; i < tokens.Count; i++)
        {
            if (tokens[i] is { Kind: Kind.Symbol, Value: "(" or "?[" or "[" })
            {
                opens.Push(tokens[i].Value == "(" ? i : -1);
                continue;
            }

            if (tokens[i] is not { Kind: Kind.Symbol, Value: ")" or "]" } || opens.Count == 0)
                continue;

            var open = opens.Pop();
            if (open >= 0 && tokens[i].Value == ")" && IsTranslated(tokens, i + 1) && IsExpression(tokens, open))
                found.AddRange(Choices(tokens, open, i));
        }

        return found;
    }

    private static bool IsTranslated(List<Token> tokens, int at) =>
        at + 2 < tokens.Count
        && tokens[at] is { Kind: Kind.Symbol, Value: "." }
        && tokens[at + 1] is { Kind: Kind.Word, Value: "Translate" or "TranslateFormat" }
        && tokens[at + 2] is { Kind: Kind.Symbol, Value: "(" };

    // Parentheses straight after a name or a closing bracket hold a call's arguments, and the call's result is what gets translated.
    private static bool IsExpression(List<Token> tokens, int open)
    {
        if (open == 0)
            return true;

        var before = tokens[open - 1];
        return before.Kind switch
        {
            Kind.Word => WordsBeforeExpression.Contains(before.Value),
            Kind.Symbol => before.Value is not (")" or "]" or ">"),
            _ => false
        };
    }

    private static List<string> Choices(List<Token> tokens, int open, int close)
    {
        var choices = new List<string>();
        var depth = 0;
        var questions = 0;
        var afterChoice = false;
        for (var k = open + 1; k < close; k++)
        {
            var token = tokens[k];
            var startsChoice = afterChoice;
            afterChoice = false;

            if (token.Kind == Kind.Symbol)
            {
                switch (token.Value)
                {
                    case "(" or "[" or "?[":
                        depth++;
                        break;
                    case ")" or "]":
                        depth--;
                        break;
                    case "?" when depth == 0:
                        questions++;
                        afterChoice = true;
                        break;
                    // A colon with no question mark waiting is a property pattern or a label, not the second branch of a conditional.
                    case ":" when depth == 0 && questions > 0:
                        questions--;
                        afterChoice = true;
                        break;
                    case "=>" or "??" when depth == 0:
                        afterChoice = true;
                        break;
                }
            }
            else if (token.Kind == Kind.Text && depth == 0 && startsChoice && EndsChoice(tokens, k + 1, close))
            {
                choices.Add(token.Value);
            }
        }

        return choices;
    }

    // A literal followed by anything else, such as a + or a method call, is only part of the text that gets translated.
    private static bool EndsChoice(List<Token> tokens, int next, int close) =>
        next == close || tokens[next] is { Kind: Kind.Symbol, Value: ":" or "," or "}" };

    private static List<Token> Tokenize(string s)
    {
        var tokens = new List<Token>();
        var i = 0;
        while (i < s.Length)
        {
            var c = s[i];
            if (char.IsWhiteSpace(c))
            {
                i++;
            }
            else if (c == '/' && At(s, i + 1) == '/')
            {
                var end = s.IndexOf('\n', i);
                i = end < 0 ? s.Length : end;
            }
            else if (c == '/' && At(s, i + 1) == '*')
            {
                var end = s.IndexOf("*/", i + 2, StringComparison.Ordinal);
                i = end < 0 ? s.Length : end + 2;
            }
            else if (IsStringStart(s, i))
            {
                tokens.Add(ReadString(s, ref i));
            }
            else if (c == '\'')
            {
                i = SkipChar(s, i);
                tokens.Add(new Token(Kind.OtherString, string.Empty));
            }
            else if (char.IsLetterOrDigit(c) || c == '_' || c == '@')
            {
                var start = i++;
                while (i < s.Length && (char.IsLetterOrDigit(s[i]) || s[i] == '_'))
                    i++;
                tokens.Add(new Token(Kind.Word, s[start..i]));
            }
            else
            {
                var pair = i + 1 < s.Length ? s.Substring(i, 2) : string.Empty;
                if (pair is "=>" or "??" or "?." or "?[" or "==" or "!=" or "<=" or ">=" or "&&" or "||")
                {
                    tokens.Add(new Token(Kind.Symbol, pair));
                    i += 2;
                }
                else
                {
                    tokens.Add(new Token(Kind.Symbol, c.ToString()));
                    i++;
                }
            }
        }

        return tokens;
    }

    private static char At(string s, int i) => i < s.Length ? s[i] : '\0';

    private static bool IsStringStart(string s, int i)
    {
        var j = i;
        while (At(s, j) == '$')
            j++;
        if (At(s, j) == '@')
            j++;
        while (At(s, j) == '$')
            j++;
        return At(s, j) == '"';
    }

    /// <summary>Reads any kind of string literal, keeping the text only of an ordinary one, which is the only kind the translator is handed.</summary>
    private static Token ReadString(string s, ref int i)
    {
        var interpolated = false;
        var verbatim = false;
        while (s[i] != '"')
        {
            interpolated |= s[i] == '$';
            verbatim |= s[i] == '@';
            i++;
        }

        var quotes = 0;
        while (At(s, i + quotes) == '"')
            quotes++;

        if (quotes >= 3 && !verbatim)
        {
            var close = s.IndexOf(new string('"', quotes), i + quotes, StringComparison.Ordinal);
            i = close < 0 ? s.Length : close + quotes;
            return new Token(Kind.OtherString, string.Empty);
        }

        i++;
        var start = i;
        while (i < s.Length)
        {
            var c = s[i];
            if (verbatim && c == '"' && At(s, i + 1) == '"')
            {
                i += 2;
            }
            else if (c == '"')
            {
                break;
            }
            else if (!verbatim && c == '\\')
            {
                i += 2;
            }
            else if (!verbatim && c == '\n')
            {
                break;
            }
            else if (interpolated && c == '{' && At(s, i + 1) == '{')
            {
                i += 2;
            }
            else if (interpolated && c == '{')
            {
                i = SkipHole(s, i + 1);
            }
            else
            {
                i++;
            }
        }

        var end = Math.Min(i, s.Length);
        i = Math.Min(i + 1, s.Length);
        return interpolated || verbatim ? new Token(Kind.OtherString, string.Empty) : new Token(Kind.Text, s[start..end]);
    }

    private static int SkipHole(string s, int i)
    {
        var depth = 0;
        while (i < s.Length)
        {
            var c = s[i];
            if (IsStringStart(s, i))
            {
                ReadString(s, ref i);
                continue;
            }

            if (c == '\'')
            {
                i = SkipChar(s, i);
                continue;
            }

            if (c == '{')
                depth++;
            else if (c == '}' && depth-- == 0)
                return i + 1;
            i++;
        }

        return i;
    }

    private static int SkipChar(string s, int i)
    {
        var j = i + 1;
        j += At(s, j) == '\\' ? 2 : 1;
        while (j < s.Length && s[j] != '\'' && s[j] != '\n')
            j++;
        return j + 1;
    }
}
