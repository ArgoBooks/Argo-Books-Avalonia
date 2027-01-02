namespace ArgoBooks.Core.Enums;

/// <summary>
/// Payment method used for transactions.
/// </summary>
public enum PaymentMethod
{
    /// <summary>Cash payment.</summary>
    Cash,

    /// <summary>Credit card payment.</summary>
    CreditCard,

    /// <summary>Debit card payment.</summary>
    DebitCard,

    /// <summary>Bank transfer payment.</summary>
    BankTransfer,

    /// <summary>Check payment.</summary>
    Check,

    /// <summary>PayPal payment.</summary>
    PayPal,

    /// <summary>Stripe payment.</summary>
    Stripe,

    /// <summary>Square payment.</summary>
    Square,

    /// <summary>Other payment method.</summary>
    Other,

    /// <summary>A payment through India's Unified Payments Interface, whose reference is the 12-digit UTR.</summary>
    Upi,

    /// <summary>Razorpay payment, by UPI, card or netbanking on the payment portal.</summary>
    Razorpay
}

/// <summary>
/// Extension methods for PaymentMethod.
/// </summary>
public static class PaymentMethodExtensions
{
    public static string GetDisplayName(this PaymentMethod method)
    {
        return method switch
        {
            PaymentMethod.BankTransfer => "Bank Transfer",
            PaymentMethod.CreditCard => "Credit Card",
            PaymentMethod.DebitCard => "Debit Card",
            PaymentMethod.Stripe => "Stripe",
            PaymentMethod.Upi => "UPI",
            _ => method.ToString()
        };
    }

    /// <summary>
    /// Parses a display name back to the PaymentMethod enum. Returns Cash if unrecognized.
    /// </summary>
    public static PaymentMethod ParseDisplayName(string? displayName)
    {
        foreach (var method in Enum.GetValues<PaymentMethod>())
        {
            if (string.Equals(method.GetDisplayName(), displayName, StringComparison.OrdinalIgnoreCase))
                return method;
        }
        return PaymentMethod.Cash;
    }

    /// <summary>Sets a form's options to the common ones plus the method the form is showing, since a dropdown saves a method it doesn't list as Cash.</summary>
    /// <param name="upi">True for an Indian company, whose forms offer UPI.</param>
    public static void ListWith(IList<string> options, string current, bool upi = false)
    {
        var wanted = GetCommonOptions(upi).ToList();
        if (!wanted.Contains(current))
            wanted.Add(current);
        foreach (var extra in options.Where(o => !wanted.Contains(o)).ToList())
            options.Remove(extra);

        // Missing options are slotted in around the ones already listed, because moving the chosen one would clear the form's selection.
        var at = 0;
        foreach (var option in wanted)
        {
            var found = options.IndexOf(option);
            if (found < 0)
                options.Insert(at++, option);
            else
                at = found + 1;
        }
    }

    /// <summary>
    /// Gets the common payment method options for transaction forms.
    /// </summary>
    /// <param name="upi">True for an Indian company, whose customers mostly pay by UPI.</param>
    public static string[] GetCommonOptions(bool upi = false)
    {
        return
        [
            PaymentMethod.Cash.GetDisplayName(),
            .. upi ? [PaymentMethod.Upi.GetDisplayName()] : Array.Empty<string>(),
            PaymentMethod.CreditCard.GetDisplayName(),
            PaymentMethod.DebitCard.GetDisplayName(),
            PaymentMethod.BankTransfer.GetDisplayName(),
            PaymentMethod.Check.GetDisplayName(),
            PaymentMethod.PayPal.GetDisplayName(),
            PaymentMethod.Other.GetDisplayName()
        ];
    }
}
