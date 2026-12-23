namespace ArgoBooks.Core.Services.Payroll.Us.States;

/// <summary>One box on a state's withholding certificate. Its value is saved in <c>UsStateForm.Fields</c> under <paramref name="Key"/>.</summary>
/// <param name="Label">The English text shown beside the box, as a string literal in this call so the translation tool finds it; the employee form translates it.</param>
/// <param name="Options">The choices for a <see cref="UsStateFormFieldKind.Choice"/> field, in the certificate's order; the first is the default.</param>
/// <param name="Help">An optional line under the box, such as which certificate line it is, written as <c>Help: "..."</c> with a string literal.</param>
/// <param name="AllowNegative">True for a <see cref="UsStateFormFieldKind.Money"/> box the certificate fills with a negative amount, such as a decrease.</param>
public record UsStateFormField(
    string Key,
    string Label,
    UsStateFormFieldKind Kind,
    IReadOnlyList<UsStateFormOption>? Options = null,
    string? Help = null,
    bool AllowNegative = false);

public enum UsStateFormFieldKind
{
    /// <summary>One of the field's options, saved as the option's key; read with <c>UsStateForm.Choice</c>.</summary>
    Choice,

    /// <summary>A whole number such as allowances or dependents; read with <c>UsStateForm.Number</c>.</summary>
    Count,

    /// <summary>A dollar amount; read with <c>UsStateForm.Number</c>.</summary>
    Money,

    /// <summary>A percent as written on the certificate, so 1.5 means 1.5%; read with <c>UsStateForm.Number</c>.</summary>
    Percent,

    /// <summary>A checkbox; read with <c>UsStateForm.Toggle</c>.</summary>
    Toggle,
}

/// <summary>One choice of a <see cref="UsStateFormFieldKind.Choice"/> field: the key saved and the English label shown.</summary>
public record UsStateFormOption(string Key, string Label);
