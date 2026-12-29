using System.Globalization;
using System.Text;
using ArgoBooks.Core.Validation;

namespace ArgoBooks.Core.Services.Tds;

/// <summary>Builds a quarterly TDS or TCS statement file to Protean's formats of 22 July 2026 for Forms 138 (Q1 to Q3), 140 and 143, which File Validation Utility 1.2 checks.</summary>
public static class TdsStatementWriter
{
    /// <summary>The name the file header gives as the software that prepared the statement.</summary>
    public static string SoftwareName => $"Argo Books {AppInfo.VersionNumber}";

    /// <summary>Whether Protean has published the layout the form's statement for the quarter needs.</summary>
    public static bool Supports(TdsForm form, int taxYear, TdsQuarter quarter) =>
        taxYear >= TdsStatementLayout.FirstTaxYear && TdsStatementLayout.Find(form, quarter) != null;

    /// <summary>A name for the file such as "PNED12345F_140_Q3_2026-27.txt"; the validation utility takes any name ending in .txt.</summary>
    public static string FileName(TdsStatement statement) =>
        $"{TdsText.Clean(IndianIds.Clean(statement.Deductor.Tan), 10)}_{(int)statement.Form}_Q{(int)statement.Quarter}_{TaxYearLabel(statement.TaxYear)}.txt";

    /// <summary>What stops the statement passing the validation utility's checks on its structure, which <see cref="Write"/> refuses to write.</summary>
    public static IReadOnlyList<TdsStatementProblem> Check(TdsStatement statement, DateOnly createdOn) =>
        TdsStatementCheck.Run(statement, createdOn);

    /// <summary>The statement as the file, created on <paramref name="createdOn"/>, which no date in it may be after.</summary>
    /// <param name="fileSequence">The file's sequence number, which the format asks to be unique across the deductor's files.</param>
    public static byte[] Write(TdsStatement statement, DateOnly createdOn, int fileSequence = 1)
    {
        ArgumentNullException.ThrowIfNull(statement);

        if (!Supports(statement.Form, statement.TaxYear, statement.Quarter))
        {
            throw new NotSupportedException(
                $"Protean hasn't published the Form {(int)statement.Form} file format for {statement.Quarter} of {TaxYearLabel(statement.TaxYear)}.");
        }

        var problems = Check(statement, createdOn);
        if (problems.Count > 0)
        {
            throw new InvalidOperationException(
                "The statement can't be written until these are fixed: " + string.Join(", ", problems.Select(p => p.ToString())));
        }

        var layout = TdsStatementLayout.Find(statement.Form, statement.Quarter)!;
        var records = new List<TdsRecord>
        {
            FileHeader(statement, layout, createdOn, fileSequence),
            BatchHeader(statement, layout),
        };

        for (var c = 0; c < statement.Challans.Count; c++)
        {
            var challan = statement.Challans[c];
            records.Add(Challan(statement, challan, c + 1));
            for (var d = 0; d < challan.Deductees.Count; d++)
            {
                records.Add(Deductee(layout, challan, challan.Deductees[d], c + 1, d + 1));
            }
        }

        return TdsRecord.File(records);
    }

    /// <summary>"2026-27" for the tax year starting in 2026.</summary>
    public static string TaxYearLabel(int taxYear) => $"{taxYear}-{(taxYear + 1) % 100:00}";

    private static TdsRecord FileHeader(TdsStatement statement, TdsStatementLayout layout, DateOnly createdOn, int fileSequence) =>
        new TdsRecord(TdsStatementLayout.FileHeaderFields, "FH")
            .Put(3, layout.FileType)
            .Put(4, "R")
            .Date(5, createdOn)
            .Count(6, fileSequence)
            .Put(7, "D")
            .Id(8, statement.Deductor.Tan, 10)
            .Count(9, 1)
            .Put(10, TdsText.Clean(SoftwareName, 75));

    private static TdsRecord BatchHeader(TdsStatement statement, TdsStatementLayout layout)
    {
        var deductor = statement.Deductor;
        var person = statement.ResponsiblePerson;
        return new TdsRecord(TdsStatementLayout.BatchHeaderFields, "BH")
            .Count(3, 1)
            .Count(4, statement.Challans.Count)
            .Put(5, layout.FormNumber)
            .Put(9, TdsText.Digits(statement.PreviousToken))
            .Id(13, deductor.Tan, 10)
            .Id(15, deductor.Pan, 10)
            .Put(16, Years(statement.TaxYear + 1))
            .Put(17, Years(statement.TaxYear))
            .Put(18, "Q" + (int)statement.Quarter)
            .Text(19, deductor.Name, 75)
            .Text(20, "India", 25)
            .Address(21, deductor.Address)
            .Email(28, deductor.Email)
            .Put(29, TdsText.IndiaCallingCode)
            .Put(30, TdsText.Phone(deductor.Phone))
            .Put(32, ((char)deductor.Type).ToString())
            .Text(33, person.Name, 75)
            .Text(34, person.Designation, 20)
            .Address(35, person.Address)
            .Email(42, person.Email)
            .Text(43, "India", 25)
            .Put(44, TdsText.IndiaCallingCode)
            .Put(45, TdsText.Phone(person.Phone))
            .Amount(47, statement.Challans.Sum(c => c.Total))
            .Put(52, string.IsNullOrWhiteSpace(statement.PreviousToken) ? "N" : "Y")
            .Id(59, person.Pan, 10)
            .Id(69, deductor.Gstin, 15);
    }

    private static TdsRecord Challan(TdsStatement statement, TdsChallan challan, int number)
    {
        var record = new TdsRecord(TdsStatementLayout.ChallanFields, "CD")
            .Count(3, 1)
            .Count(4, number)
            .Count(5, challan.Deductees.Count)
            .Put(6, challan.IsNil ? "Y" : "N")
            .Amount(8, challan.Tax)
            .Amount(9, challan.Interest)
            .Amount(10, challan.Fee)
            .Amount(11, challan.Others)
            .Amount(12, challan.Total)
            .Amount(21, challan.Deductees.Sum(d => d.Tax))
            .Amount(22, challan.Deductees.Sum(d => d.Tax))
            // The format asks the interest and other allocations to repeat the challan's own interest and other amounts.
            .Amount(24, challan.Interest)
            .Amount(25, challan.Others);

        // A nil challan has no bank payment behind it, so the format dates it the quarter's last day and leaves the bank fields empty.
        if (challan.IsNil)
        {
            return record.Date(19, TdsQuarters.End(statement.TaxYear, statement.Quarter));
        }

        return record
            .Put(13, "C")
            .Put(15, TdsText.Digits(challan.BsrCode))
            .Put(17, TdsText.Digits(challan.SerialNumber).PadLeft(5, '0'))
            .Date(19, challan.PaidOn)
            .Count(23, (int)challan.MinorHead);
    }

    private static TdsRecord Deductee(TdsStatementLayout layout, TdsChallan challan, TdsDeductee deductee, int challanNumber, int number)
    {
        var taxed = deductee.Tax > 0m;
        var record = new TdsRecord(TdsStatementLayout.DeducteeFields, "DD")
            .Count(3, 1)
            .Count(4, number)
            .Count(5, challanNumber)
            .Put(6, "O")
            .Id(8, deductee.Pan, 10)
            .Text(9, deductee.Name, 75)
            .Text(15, deductee.SectionCode, 4)
            // The format requires the tax deducted and the tax deposited to be equal, so the tax reported is always deposited.
            .Put(18, "Y")
            .Date(19, deductee.PaidOn)
            .Amount(20, deductee.Amount)
            .Amount(24, deductee.Tax)
            .Amount(25, deductee.Tax)
            .Date(27, taxed ? deductee.DeductedOn : null)
            .Put(32, deductee.Remark?.ToString().ToUpperInvariant())
            .Text(33, deductee.CertificateNumber, 15);

        if (layout.Form == TdsForm.Form138)
        {
            record.Date(29, taxed ? challan.PaidOn : null);
        }

        if (layout.HasRate)
        {
            record.Rate(28, taxed ? deductee.Rate ?? 0m : 0m);
        }

        if (layout.Form == TdsForm.Form140)
        {
            record.Text(31, deductee.Form121Number, 26);
        }

        if (layout.Form == TdsForm.Form143 && deductee.Collectee is { } buyer)
        {
            record
                .YesNo(11, buyer.NonResident)
                .Count(12, (int)buyer.Code)
                .Put(13, buyer.NonResident ? YesNo(buyer.PermanentEstablishment ?? false) : null)
                .YesNo(14, buyer.OptedOutOfSection202);

            if (char.ToUpperInvariant(deductee.Remark ?? ' ') == 'F' && buyer.TdsDeducted is { } deducted)
            {
                record.YesNo(34, deducted);
                if (deducted)
                {
                    record.Put(35, TdsText.Digits(buyer.TdsChallanNumber)).Date(36, buyer.TdsPaidOn);
                }
            }
        }

        return record;
    }

    /// <summary>"202627" for the year starting in 2026, the way the format writes both the tax year and the assessment year.</summary>
    private static string Years(int start) => $"{start}{(start + 1) % 100:00}";

    private static string YesNo(bool value) => value ? "Y" : "N";
}

/// <summary>One caret-separated record of the statement file, written field by field at the numbers the format gives, counted from 1.</summary>
internal sealed class TdsRecord
{
    private readonly string[] _fields;

    public TdsRecord(int fieldCount, string type)
    {
        _fields = Enumerable.Repeat(string.Empty, fieldCount).ToArray();
        _fields[1] = type;
    }

    public TdsRecord Put(int field, string? value)
    {
        _fields[field - 1] = value ?? string.Empty;
        return this;
    }

    /// <summary>A text field in capitals, cut to its size.</summary>
    public TdsRecord Text(int field, string? value, int size) => Put(field, TdsText.Clean(value, size).ToUpperInvariant());

    /// <summary>A PAN, TAN or GSTIN, written without the spaces people type in them, as the checks read it.</summary>
    public TdsRecord Id(int field, string? value, int size) => Text(field, IndianIds.Clean(value), size);

    /// <summary>An e-mail address, which keeps its case.</summary>
    public TdsRecord Email(int field, string? value) => Put(field, TdsText.Clean(value, 75).Replace(" ", string.Empty));

    public TdsRecord Count(int field, int value) => Put(field, value.ToString(CultureInfo.InvariantCulture));

    /// <summary>Rupees with two decimals, which the format also asks of the fields that take whole rupees only.</summary>
    public TdsRecord Amount(int field, decimal amount) => Put(field, amount.ToString("0.00", CultureInfo.InvariantCulture));

    public TdsRecord Rate(int field, decimal percent) => Put(field, percent.ToString("0.0000", CultureInfo.InvariantCulture));

    public TdsRecord Date(int field, DateOnly? date) => Put(field, date?.ToString("ddMMyyyy", CultureInfo.InvariantCulture));

    public TdsRecord YesNo(int field, bool value) => Put(field, value ? "Y" : "N");

    /// <summary>The five address lines, then the state code and PIN that follow them.</summary>
    public TdsRecord Address(int firstLine, TdsAddress address)
    {
        for (var i = 0; i < 5; i++)
        {
            Text(firstLine + i, i < address.Lines.Count ? address.Lines[i] : null, TdsAddress.LineLength);
        }

        return Put(firstLine + 5, address.StateCode).Put(firstLine + 6, TdsText.Digits(address.Pin));
    }

    public string ToLine(int lineNumber)
    {
        _fields[0] = lineNumber.ToString(CultureInfo.InvariantCulture);
        return string.Join('^', _fields);
    }

    /// <summary>The records as the file: ASCII, numbered from 1, each ending with a carriage return and line feed.</summary>
    public static byte[] File(IReadOnlyList<TdsRecord> records)
    {
        var text = new StringBuilder();
        for (var i = 0; i < records.Count; i++)
        {
            text.Append(records[i].ToLine(i + 1)).Append("\r\n");
        }

        return Encoding.ASCII.GetBytes(text.ToString());
    }
}

/// <summary>How the statement file's text and number fields are cleaned.</summary>
internal static class TdsText
{
    public const string IndiaCallingCode = "91";

    /// <summary>The value in plain ASCII on one line, with accents dropped, no caret (the field separator), single spaces, and cut to the size.</summary>
    public static string Clean(string? value, int size)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        var text = new StringBuilder();
        foreach (var c in value.Normalize(NormalizationForm.FormD))
        {
            if (c is >= ' ' and <= '~' && c != '^')
            {
                text.Append(c);
            }
            else if (char.IsWhiteSpace(c) || c == '^')
            {
                text.Append(' ');
            }
        }

        var clean = string.Join(' ', text.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
        return clean.Length > size ? clean[..size].TrimEnd() : clean;
    }

    public static string Digits(string? value) => new((value ?? string.Empty).Where(char.IsAsciiDigit).ToArray());

    /// <summary>An Indian phone number's digits without the country code or the trunk zero, which the format keeps in its own field.</summary>
    public static string Phone(string? value)
    {
        var digits = Digits(value);
        if (digits.Length == 12 && digits.StartsWith(IndiaCallingCode, StringComparison.Ordinal))
        {
            return digits[2..];
        }

        return digits.Length == 11 && digits[0] == '0' ? digits[1..] : digits;
    }

    /// <summary>Whether the value has a letter or digit, since the format refuses a name made only of spaces, dots or symbols.</summary>
    public static bool HasText(string? value) => Clean(value, int.MaxValue).Any(char.IsAsciiLetterOrDigit);
}
