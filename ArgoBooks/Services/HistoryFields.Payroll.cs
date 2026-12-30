using System.Globalization;
using ArgoBooks.Converters;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Data;

namespace ArgoBooks.Services;

public static partial class HistoryFields
{
    public static readonly SecretHistoryFields<Employee> CaEmployee = new HistoryFields<Employee>(_ => "CAD")
        .Text("Name", e => e.Name)
        .Text("Employee number", e => e.EmployeeNumber)
        .Text("Province of employment", e => Region("Canada", e.Province))
        .Text("Pay frequency", e => e.PayFrequency.DisplayName())
        .Field("Pay", (e, c) => PayRate(e.PayType, e.PayRate, c))
        .Number("Hours in a normal week", e => e.StandardHoursPerWeek)
        .Field("Federal TD1", (e, c) => CaClaim(e.FederalClaimAmount, e.FederalClaimIsZero, c))
        .Field("Provincial TD1", (e, c) => CaClaim(e.ProvincialClaimAmount, e.ProvincialClaimIsZero, c))
        .Number("Dependants on their TD1ON", e => e.OntarioDependants == 0 ? null : e.OntarioDependants)
        .YesNo("Exempt from CPP", e => e.IsCppExempt)
        .YesNo("Exempt from EI", e => e.IsEiExempt)
        .Date("Start date", e => e.StartDate)
        .Date("End date", e => e.EndDate)
        .Text("Home address", e => e.Address.ToString())
        .Text("Dental coverage you offered", e => DentalBenefitConverter.Instance.Convert(e.DentalBenefit, typeof(string), null, CultureInfo.InvariantCulture) as string)
        .Date("Paid up to (earlier this year)", e => e.EarlierThisYear?.PaidThrough)
        .Field("Gross pay (earlier this year)", CaEarlier(x => x.GrossPay))
        .Field("Pensionable earnings (earlier this year)", CaEarlier(x => x.PensionableEarnings))
        .Field("Insurable earnings (earlier this year)", CaEarlier(x => x.InsurableEarnings))
        .Field("CPP / QPP (earlier this year)", CaEarlier(x => x.Cpp))
        .Field("CPP2 / QPP2 (earlier this year)", CaEarlier(x => x.Cpp2))
        .Field("EI (earlier this year)", CaEarlier(x => x.Ei))
        .Field("QPIP (earlier this year)", CaEarlier(x => x.Qpip))
        .Field("Federal tax (earlier this year)", CaEarlier(x => x.FederalTax))
        .Field("Provincial tax (earlier this year)", CaEarlier(x => x.ProvincialTax))
        .Text("Notes", e => e.Notes)
        .Secret("Social insurance number", e => e.Sin);

    public static readonly HistoryFields<CompanyInfo> CaFilingDetails = new HistoryFields<CompanyInfo>()
        .Text("Payroll account number", c => c.PayrollAccountNumber)
        .Text("Contact name", c => c.PayrollContactName)
        .Text("Contact phone", c => c.PayrollContactPhone)
        .Text("Contact email", c => c.PayrollContactEmail)
        .Text("How often does CRA want your remittances?", c => c.RemitterType.DisplayName())
        .Text("Revenu Quebec identification number", c => c.QuebecIdentificationNumber);

    /// <summary>A field the history names only by its last four characters, such as an identity or bank account number.</summary>
    public static SecretHistoryFields<T> Secret<T>(this HistoryFields<T> fields, string label, Func<T, string?> value) =>
        new SecretHistoryFields<T>(fields).Secret(label, value);

    public static string Employee(string? id) => NameOf(id, i => Data?.Employees.FirstOrDefault(e => e.Id == i)?.Name);

    /// <summary>A province or state by its English name, for a code saved in its place.</summary>
    public static string Region(string country, string? code) => Regions.NameFor(country, code) ?? code ?? string.Empty;

    /// <summary>A pay rate with what it is a rate for, such as "$52,000.00 a year".</summary>
    public static string PayRate(PayType type, decimal rate, string currency) =>
        rate == 0m ? string.Empty : $"{Money(rate, currency)} {(type == PayType.Salary ? "a year" : "an hour")}";

    /// <summary>The last four letters and digits behind dots, so the history never holds the whole number.</summary>
    public static string Masked(string? value)
    {
        var characters = (value ?? string.Empty).Where(char.IsLetterOrDigit).ToArray();
        if (characters.Length == 0) return string.Empty;
        return characters.Length <= 4 ? "••••" : "•••• " + new string(characters[^4..]);
    }

    /// <summary>A change to a number the history must not hold in full.</summary>
    public static FieldChange SecretChange(string? before, string? after)
    {
        var old = Masked(before);
        var now = Masked(after);
        // Two numbers that end alike would read as unchanged, so the history says only that it changed.
        return old == now ? new FieldChange { NewValue = "Changed" } : new FieldChange { OldValue = old, NewValue = now };
    }

    // A blank TD1 means the basic personal amount, which differs from a TD1 that claims nothing.
    private static string CaClaim(decimal amount, bool isZero, string currency) =>
        isZero || amount != 0m ? Money(amount, currency) : string.Empty;

    private static Func<Employee, string, string?> CaEarlier(Func<EarlierThisYear, decimal> amount) =>
        (e, c) => e.EarlierThisYear is { } earlier ? Money(amount(earlier), c) : null;
}

/// <summary>A record's history fields, with numbers such as an identity or bank account number that the history shows only by their last four characters.</summary>
public sealed class SecretHistoryFields<T>
{
    private readonly HistoryFields<T> _fields;
    private readonly List<(string Label, Func<T, string?> Value)> _secrets = [];

    public SecretHistoryFields(HistoryFields<T> fields) => _fields = fields;

    public SecretHistoryFields<T> Secret(string label, Func<T, string?> value)
    {
        _secrets.Add((label, value));
        return this;
    }

    /// <summary>The record's fields as they stand, taken before an edit to compare with after it.</summary>
    public SecretHistoryValues Capture(T record) =>
        new(_fields.Capture(record), [.. _secrets.Select(s => s.Value(record)?.Trim() ?? string.Empty)]);

    public Dictionary<string, FieldChange> Changes(SecretHistoryValues before, T after)
    {
        var changes = _fields.Changes(before.Values, after);
        for (var i = 0; i < _secrets.Count; i++)
        {
            var now = _secrets[i].Value(after)?.Trim() ?? string.Empty;
            if (now != before.Secrets[i])
                changes[_secrets[i].Label] = HistoryFields.SecretChange(before.Secrets[i], now);
        }
        return changes;
    }

    public Dictionary<string, FieldChange> Changes(T before, T after) => Changes(Capture(before), after);

    /// <summary>Hands the version history what the edit changed, for the undo step recorded next.</summary>
    public void Note(SecretHistoryValues before, T after) => HistoryFields.Note(Changes(before, after));

    /// <inheritdoc cref="Note(SecretHistoryValues, T)"/>
    public void Note(T before, T after) => HistoryFields.Note(Changes(before, after));
}

/// <summary>A record's fields taken before an edit, with its secret numbers kept whole only in memory to compare against.</summary>
public sealed record SecretHistoryValues(HistoryValues Values, string[] Secrets);
