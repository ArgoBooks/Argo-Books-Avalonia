using System.Text;
using ArgoBooks.Mobile.UI.Localization;
using ArgoBooks.Shared.Sync.V2;

namespace ArgoBooks.Mobile.UI.Features.Capture.Logic;

/// <summary>A supplier or customer from the books, or a name that will become a new one on the computer.</summary>
public sealed record Counterparty(string? Id, string Name, SnapDefaults? Defaults)
{
    public bool IsNew => Id is null;
}

public static class CounterpartyMatcher
{
    private static readonly HashSet<string> Filler = new(StringComparer.Ordinal)
    {
        "the", "inc", "incorporated", "ltd", "limited", "llc", "llp", "corp", "corporation", "co", "company", "plc", "gmbh", "sarl", "store", "stores"
    };

    /// <summary>The suppliers (for an expense) or customers (for revenue) as picker entries.</summary>
    public static IReadOnlyList<Counterparty> All(PhoneSnapshot? books, bool expense)
    {
        if (books is null)
            return [];
        return expense
            ? books.Lists.Suppliers.Select(s => new Counterparty(s.Id, s.Name, s.Defaults)).ToList()
            : books.Lists.Customers.Select(c => new Counterparty(c.Id, c.Name, c.Defaults)).ToList();
    }

    /// <summary>The one counterparty a name read off a receipt means: the same name once punctuation and endings like "Inc." go, or one name inside the other.</summary>
    public static Counterparty? Match(PhoneSnapshot? books, bool expense, string? name)
    {
        var wanted = Normalize(name);
        if (wanted.Length == 0)
            return null;
        var all = All(books, expense);
        var exact = all.FirstOrDefault(c => Normalize(c.Name) == wanted);
        if (exact is not null)
            return exact;
        if (wanted.Length < 4)
            return null;
        var inside = all.Where(c =>
        {
            var have = Normalize(c.Name);
            return have.Length >= 4 && (have.Contains(wanted, StringComparison.Ordinal) || wanted.Contains(have, StringComparison.Ordinal));
        }).ToList();
        return inside.Count == 1 ? inside[0] : null;
    }

    /// <summary>True when two names are the same business, for spotting duplicates.</summary>
    public static bool SameName(string? a, string? b)
    {
        var x = Normalize(a);
        var y = Normalize(b);
        if (x.Length == 0 || y.Length == 0)
            return false;
        return x == y || (Math.Min(x.Length, y.Length) >= 4 && (x.Contains(y, StringComparison.Ordinal) || y.Contains(x, StringComparison.Ordinal)));
    }

    public static string Normalize(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return string.Empty;
        var text = new StringBuilder(name.Length);
        foreach (var c in name.Normalize(NormalizationForm.FormD))
        {
            if (char.IsLetterOrDigit(c))
                text.Append(char.ToLowerInvariant(c));
            else if (System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.NonSpacingMark)
                text.Append(' ');
        }
        var words = text.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(w => !Filler.Contains(w));
        return string.Join(' ', words);
    }
}

public static class PaymentMethods
{
    /// <summary>The methods the computer accepts, or the usual ones when the books haven't said.</summary>
    public static IReadOnlyList<SnapChoice> Choices(PhoneSnapshot? books) =>
        books?.Capabilities.PaymentMethods is { Count: > 0 } methods
            ? Shown(methods)
            : Shown([new SnapChoice { Value = "Cash" }, new SnapChoice { Value = "CreditCard" }, new SnapChoice { Value = "DebitCard" },
               new SnapChoice { Value = "BankTransfer" }, new SnapChoice { Value = "Check" }]);

    /// <summary>The choices with the phone's words for the usual methods.</summary>
    public static IReadOnlyList<SnapChoice> Shown(IEnumerable<SnapChoice> methods) =>
        methods.Select(m => new SnapChoice { Value = m.Value, Label = MethodLabel(m.Value, m.Label) }).ToList();

    // The computer names the usual methods in English, so the phone puts them in its own language.
    public static string MethodLabel(string? value, string? label) => value switch
    {
        "Cash" => "Cash".Translate(),
        "CreditCard" => "Credit Card".Translate(),
        "DebitCard" => "Debit Card".Translate(),
        "BankTransfer" => "Bank Transfer".Translate(),
        "Check" => "Check".Translate(),
        "Other" => "Other".Translate(),
        _ => label ?? value ?? string.Empty
    };

    /// <summary>The computer's value for a method named on a receipt ("Credit Card") or kept from before ("CreditCard"), or null when it has none like it.</summary>
    public static string? ValueFor(PhoneSnapshot? books, string? method)
    {
        if (string.IsNullOrWhiteSpace(method))
            return null;
        var squeezed = method.Replace(" ", string.Empty, StringComparison.Ordinal);
        var choices = Choices(books);
        var hit = choices.FirstOrDefault(c => string.Equals(c.Value, squeezed, StringComparison.OrdinalIgnoreCase))
                  ?? choices.FirstOrDefault(c => string.Equals(c.Label, method.Trim(), StringComparison.OrdinalIgnoreCase));
        if (hit is null && squeezed.Equals("Cheque", StringComparison.OrdinalIgnoreCase))
            hit = choices.FirstOrDefault(c => c.Value.Equals("Check", StringComparison.OrdinalIgnoreCase));
        return hit?.Value;
    }

    public static string LabelFor(PhoneSnapshot? books, string? value) =>
        Choices(books).FirstOrDefault(c => string.Equals(c.Value, value, StringComparison.OrdinalIgnoreCase))?.Label ?? value ?? string.Empty;
}
