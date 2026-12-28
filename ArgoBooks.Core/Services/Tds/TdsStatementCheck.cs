using System.Text.RegularExpressions;

namespace ArgoBooks.Core.Services.Tds;

/// <summary>A rule of the file format that the statement breaks.</summary>
public enum TdsProblem
{
    DeductorTan,
    DeductorPan,
    DeductorName,
    DeductorAddress,
    DeductorPhone,
    DeductorGstin,
    ResponsibleName,
    ResponsiblePan,
    ResponsibleAddress,
    ResponsiblePhone,

    /// <summary>Neither the deductor nor the responsible person has an e-mail address, and the format needs one of them.</summary>
    NoEmail,
    Email,

    /// <summary>The previous regular statement's token isn't 15 digits.</summary>
    PreviousToken,

    /// <summary>The statement has no deductee, and a regular statement needs at least one.</summary>
    NoDeductees,
    ChallanBsrCode,
    ChallanSerialNumber,

    /// <summary>The challan has no date, a date after the file's, or one before the previous tax year began.</summary>
    ChallanDate,

    /// <summary>A challan amount has paise or is negative, a paid challan is for nothing, or a nil challan carries tax.</summary>
    ChallanAmount,

    /// <summary>The challan's tax is less than the tax of the deductees it carries.</summary>
    ChallanShort,
    DeducteePan,
    DeducteeName,
    DeducteeSectionCode,

    /// <summary>The amount paid isn't above zero, or the tax is negative or more than the amount.</summary>
    DeducteeAmount,

    /// <summary>The amount was paid or credited outside the statement's quarter, or after the file's date.</summary>
    DeducteePaidOn,

    /// <summary>Tax was taken with no date of deduction, or with one before the quarter or after the file's date.</summary>
    DeducteeDeductedOn,

    /// <summary>The remark isn't one the form allows, or a deductee on a nil challan has no remark explaining why nothing was taken.</summary>
    DeducteeRemark,

    /// <summary>Remark A has no 10 or 15 character certificate number.</summary>
    DeducteeCertificate,

    /// <summary>Remark C, for a deductee without a PAN, took less than 20% on Form 138.</summary>
    DeducteeHigherRate,

    /// <summary>Tax was taken with no rate, or the rate isn't between 0 and 100.</summary>
    DeducteeRate,

    /// <summary>A Form 143 buyer has no buyer details, or a non-resident buyer doesn't say whether it has a permanent establishment in India.</summary>
    DeducteeCollectee,
}

/// <summary>A broken rule, with the challan and the deductee within it that break it, each counted from 1.</summary>
public sealed record TdsStatementProblem(TdsProblem Kind, int? Challan = null, int? Deductee = null);

/// <summary>The rules of the file format that the validation utility checks and that the statement's own figures can break.</summary>
internal static partial class TdsStatementCheck
{
    /// <summary>The words the format takes in place of a deductee's PAN: applied for, not sure of its format, and not given.</summary>
    public static readonly string[] PanPlaceholders = ["PANAPPLIED", "PANINVALID", "PANNOTAVBL"];

    public const string PanNotRequired = "PANNOTREQD";

    [GeneratedRegex("^[A-Z]{5}[0-9]{4}[A-Z]$")]
    private static partial Regex PanPattern();

    [GeneratedRegex("^[A-Z]{4}[0-9]{5}[A-Z]$")]
    private static partial Regex TanPattern();

    [GeneratedRegex("^[0-9]{2}[A-Z]{5}[0-9]{4}[A-Z][1-9A-Z]Z[0-9A-Z]$")]
    private static partial Regex GstinPattern();

    public static IReadOnlyList<TdsStatementProblem> Run(TdsStatement statement, DateOnly createdOn)
    {
        ArgumentNullException.ThrowIfNull(statement);
        var problems = Header(statement).Select(kind => new TdsStatementProblem(kind)).ToList();
        for (var c = 0; c < statement.Challans.Count; c++)
        {
            var challan = statement.Challans[c];
            problems.AddRange(Challan(statement, challan, createdOn).Select(kind => new TdsStatementProblem(kind, c + 1)));
            for (var d = 0; d < challan.Deductees.Count; d++)
            {
                problems.AddRange(Deductee(statement, challan, challan.Deductees[d], createdOn).Select(kind => new TdsStatementProblem(kind, c + 1, d + 1)));
            }
        }

        return problems;
    }

    private static IEnumerable<TdsProblem> Header(TdsStatement statement)
    {
        var deductor = statement.Deductor;
        var person = statement.ResponsiblePerson;
        if (!TanPattern().IsMatch(Upper(deductor.Tan))) yield return TdsProblem.DeductorTan;
        if (!IsPan(deductor.Pan) && Upper(deductor.Pan) != PanNotRequired) yield return TdsProblem.DeductorPan;
        if (!TdsText.HasText(deductor.Name)) yield return TdsProblem.DeductorName;
        if (!IsAddress(deductor.Address)) yield return TdsProblem.DeductorAddress;
        if (!IsPhone(deductor.Phone)) yield return TdsProblem.DeductorPhone;
        if (!string.IsNullOrWhiteSpace(deductor.Gstin) && !GstinPattern().IsMatch(Upper(deductor.Gstin))) yield return TdsProblem.DeductorGstin;
        if (!TdsText.HasText(person.Name) || !TdsText.HasText(person.Designation)) yield return TdsProblem.ResponsibleName;
        if (!IsPan(person.Pan)) yield return TdsProblem.ResponsiblePan;
        if (!IsAddress(person.Address)) yield return TdsProblem.ResponsibleAddress;
        if (!IsPhone(person.Phone)) yield return TdsProblem.ResponsiblePhone;

        if (string.IsNullOrWhiteSpace(deductor.Email) && string.IsNullOrWhiteSpace(person.Email)) yield return TdsProblem.NoEmail;
        else if (!IsEmailOrBlank(deductor.Email) || !IsEmailOrBlank(person.Email)) yield return TdsProblem.Email;

        if (!string.IsNullOrWhiteSpace(statement.PreviousToken) && !IsDigits(statement.PreviousToken, 15, 15)) yield return TdsProblem.PreviousToken;
        if (statement.Challans.All(c => c.Deductees.Count == 0)) yield return TdsProblem.NoDeductees;
    }

    private static IEnumerable<TdsProblem> Challan(TdsStatement statement, TdsChallan challan, DateOnly createdOn)
    {
        var amounts = new[] { challan.Tax, challan.Interest, challan.Fee, challan.Others };
        var paidFor = challan.IsNil ? challan.Total == 0m && challan.Deductees.All(d => d.Tax == 0m) : challan.Total > 0m;
        if (!paidFor || amounts.Any(a => a < 0m || a != decimal.Truncate(a))) yield return TdsProblem.ChallanAmount;

        if (challan.IsNil)
        {
            yield break;
        }

        if (!IsDigits(challan.BsrCode, 7, 7)) yield return TdsProblem.ChallanBsrCode;
        if (!IsDigits(challan.SerialNumber, 1, 5)) yield return TdsProblem.ChallanSerialNumber;
        if (challan.PaidOn is not { } paid || paid > createdOn || paid < new DateOnly(statement.TaxYear - 1, 4, 1)) yield return TdsProblem.ChallanDate;
        if (challan.Tax < challan.Deductees.Sum(d => Math.Max(d.Tax, 0m))) yield return TdsProblem.ChallanShort;
    }

    private static IEnumerable<TdsProblem> Deductee(TdsStatement statement, TdsChallan challan, TdsDeductee deductee, DateOnly createdOn)
    {
        var layout = TdsStatementLayout.Find(statement.Form, statement.Quarter);
        var quarterStart = TdsQuarters.Start(statement.TaxYear, statement.Quarter);
        var quarterEnd = TdsQuarters.End(statement.TaxYear, statement.Quarter);
        var placeholder = PanPlaceholders.Contains(Upper(deductee.Pan));
        var remark = deductee.Remark is { } r ? char.ToUpperInvariant(r) : (char?)null;

        // Remark C reports a deductee who gave no PAN, while remarks A and T are only valid with one.
        if (!(IsPan(deductee.Pan) || placeholder) || remark == 'C' && !placeholder || remark is 'A' or 'T' && placeholder) yield return TdsProblem.DeducteePan;
        if (!TdsText.HasText(deductee.Name)) yield return TdsProblem.DeducteeName;
        if (!IsDigits(deductee.SectionCode, 4, 4)) yield return TdsProblem.DeducteeSectionCode;
        if (deductee.Amount <= 0m || deductee.Tax < 0m || deductee.Tax > deductee.Amount) yield return TdsProblem.DeducteeAmount;
        if (deductee.PaidOn < quarterStart || deductee.PaidOn > quarterEnd || deductee.PaidOn > createdOn) yield return TdsProblem.DeducteePaidOn;

        if (deductee.Tax > 0m && (deductee.DeductedOn is not { } deducted || deducted < quarterStart || deducted > createdOn))
        {
            yield return TdsProblem.DeducteeDeductedOn;
        }

        if (layout != null && (remark is { } letter && !layout.Remarks.Contains(letter) || challan.IsNil && (remark is not { } nil || !layout.NilChallanRemarks.Contains(nil))))
        {
            yield return TdsProblem.DeducteeRemark;
        }

        if (remark == 'A' && Trimmed(deductee.CertificateNumber) is var certificate && (certificate.Length is not (10 or 15) || !certificate.All(char.IsAsciiLetterOrDigit)))
        {
            yield return TdsProblem.DeducteeCertificate;
        }

        if (statement.Form == TdsForm.Form138 && remark == 'C' && deductee.Tax < deductee.Amount * 0.2m) yield return TdsProblem.DeducteeHigherRate;
        if (layout is { HasRate: true } && (deductee.Rate is < 0m or > 100m || deductee.Tax > 0m && deductee.Rate is not > 0m)) yield return TdsProblem.DeducteeRate;

        if (statement.Form == TdsForm.Form143 && (deductee.Collectee is not { } buyer || buyer.NonResident && buyer.PermanentEstablishment == null))
        {
            yield return TdsProblem.DeducteeCollectee;
        }
    }

    public static bool IsPan(string? pan) => PanPattern().IsMatch(Upper(pan));

    private static string Upper(string? value) => Trimmed(value).ToUpperInvariant();

    private static string Trimmed(string? value) => (value ?? string.Empty).Trim();

    private static bool IsAddress(TdsAddress address) =>
        address.Lines.Count is > 0 and <= 5
        && TdsText.HasText(address.Lines[0])
        && address.Lines.All(l => l.Length <= TdsAddress.LineLength)
        && TdsStateCodes.IsValid(address.StateCode)
        && TdsText.Digits(address.Pin).Length == 6;

    private static bool IsDigits(string? value, int min, int max) =>
        Trimmed(value) is var text && text.Length >= min && text.Length <= max && text.All(char.IsAsciiDigit);

    private static bool IsPhone(string? phone) => TdsText.Phone(phone).Length is > 0 and <= 10;

    // The format's e-mail rules: an @ and a later dot, each with a character on both sides, and no space or caret.
    private static bool IsEmailOrBlank(string? email)
    {
        var text = Trimmed(email);
        if (text.Length == 0)
        {
            return true;
        }

        if (text.Length > 75 || text.Any(c => c is <= ' ' or > '~' or '^'))
        {
            return false;
        }

        var at = text.IndexOf('@');
        var domain = at > 0 ? text[(at + 1)..] : string.Empty;
        var dot = domain.IndexOf('.');
        return dot > 0 && !domain.EndsWith('.') && !domain.Contains('@');
    }
}
