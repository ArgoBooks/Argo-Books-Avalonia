using System.Globalization;
using System.Text;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us.Rates;

namespace ArgoBooks.Core.Services.Payroll.Us.Efw2;

/// <summary>Who sends a W-2 file to the SSA: the BSO user ID of the person who attests to it, and who the SSA contacts about it.</summary>
public sealed record Efw2Submitter(string UserId, string ContactName, string ContactPhone, string ContactEmail);

/// <summary>Builds the SSA's EFW2 file of a year's W-2s to Publication 42-007, EFW2 Tax Year 2026.</summary>
public static class Efw2Writer
{
    public const int RecordLength = 512;

    /// <summary>Each W-2 box the RW record holds, with its RW position and the RT position that totals it.</summary>
    internal static readonly (string Box, int Rw, int Rt)[] EmployeeFields =
    [
        ("1", 188, 10), ("2", 199, 25), ("3", 210, 40), ("4", 221, 55), ("5", 232, 70), ("6", 243, 85), ("7", 254, 100),
        ("12 D", 287, 145), ("12 W", 364, 250),
    ];

    /// <summary>Each box 12 code the RO record holds, with its RO position and the RU position that totals it.</summary>
    internal static readonly (string Box, int Ro, int Ru)[] OptionalFields =
    [
        ("12 A", 155, 205), ("12 B", 166, 220), ("12 S", 45, 55), ("12 TP", 232, 310), ("12 TT", 243, 325),
    ];

    // Every money field of each record, so the ones the app never fills are zeros rather than blanks.
    private static readonly int[] RwMoney = [188, 199, 210, 221, 232, 243, 254, 276, 287, 298, 309, 320, 331, 353, 364, 375, 386, 408, 419, 430, 441, 452, 463, 474];
    private static readonly int[] RtMoney = [10, 25, 40, 55, 70, 85, 100, 130, 145, 160, 175, 190, 205, 235, 250, 265, 280, 295, 310, 325, 340, 355, 370, 385, 400];
    private static readonly int[] RoMoney = [12, 23, 34, 45, 56, 67, 78, 89, 111, 122, 133, 144, 155, 166, 177, 188, 199, 210, 221, 232, 243, 275, 286, 297, 308, 319, 330, 341, 363, 374];
    private static readonly int[] RuMoney = [10, 25, 40, 55, 70, 85, 100, 115, 145, 160, 175, 190, 205, 220, 235, 250, 265, 280, 295, 310, 325, 355, 370, 385, 400, 415, 430, 445, 460, 475];

    /// <summary>Whether an SSN is nine digits in an area the SSA issues: Publication 42-007 refuses one beginning with 666 or 9, and none begins with 000.</summary>
    public static bool IsValidSsn(string? ssn)
    {
        var digits = Efw2Fields.DigitsOf(ssn);
        return digits.Length == 9 && digits[..3] is not ("000" or "666") && digits[0] != '9';
    }

    /// <summary>Whether the SSA has published the EFW2 format the writer follows for <paramref name="year"/>.</summary>
    public static bool Supports(int year) => year == 2026;

    /// <summary>The W-2s the next file holds: those not yet sent whose employee has a valid SSN, so one still waiting for a number goes in a later file.</summary>
    public static IReadOnlyList<UsW2> Sendable(CompanyData data, int year, UsPayrollRateService? rates = null) =>
        UsFormFigures.UnsentW2s(data, year, rates).Where(w => IsValidSsn(w.Employee.Us?.Ssn)).ToList();

    /// <summary>The year's file of the W-2s not yet sent: the submitter, the employer, each employee's W-2 with any optional record straight after, the totals, and the final record.</summary>
    public static byte[] Write(CompanyData data, int year, Efw2Submitter submitter, UsPayrollRateService? rates = null)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(submitter);

        if (!Supports(year))
        {
            throw new NotSupportedException($"The SSA has not published the EFW2 format for tax year {year}.");
        }

        // A W-2 the SSA already has changes only through a W-2c, so sending it again would post its wages twice.
        var w2s = Sendable(data, year, rates);
        if (w2s.Count == 0)
        {
            throw new InvalidOperationException(UsFormFigures.UnsentW2s(data, year, rates).Count > 0
                ? $"No {year} W-2 left to send has a valid Social Security number."
                : UsFormFigures.FindFiled(data, UsFormKind.W2, year, null, null) == null
                    ? $"No employee was paid in {year}."
                    : $"Every {year} W-2 is already in an SSA file.");
        }

        var employer = Efw2Employer.From(data, submitter);
        var records = new List<Efw2Record> { Ra(employer), Re(employer, year) };
        var optional = new List<UsW2>();

        foreach (var w2 in w2s)
        {
            records.Add(Rw(w2));
            if (OptionalFields.Any(f => Efw2Fields.Amount(w2, f.Box) != 0m))
            {
                records.Add(Ro(w2));
                optional.Add(w2);
            }
        }

        records.Add(Rt(w2s));
        if (optional.Count > 0)
        {
            records.Add(Ru(optional));
        }

        records.Add(new Efw2Record(RecordLength, "RF").Count(8, 16, w2s.Count));
        return Efw2Record.File(records);
    }

    private static Efw2Record Ra(Efw2Employer employer)
    {
        var record = new Efw2Record(RecordLength, "RA")
            .Digits(3, 11, employer.Ein)
            .Text(12, 19, employer.Submitter.UserId)
            .Text(20, 23, Efw2Fields.SoftwareVendorCode)
            .Text(29, 29, "0")
            .Text(36, 37, Efw2Fields.SoftwareCode)
            .Text(38, 94, employer.Name);
        employer.Address.WriteTo(record, 95, 117, 177);
        record.Text(217, 273, employer.Name);
        employer.Address.WriteTo(record, 274, 296, 356);

        return record
            .Text(396, 422, employer.Submitter.ContactName)
            .Text(423, 437, employer.Phone)
            .Text(438, 442, employer.PhoneExtension)
            .Exact(446, 485, employer.Submitter.ContactEmail)
            .Text(500, 500, Efw2Fields.SelfPrepared);
    }

    private static Efw2Record Re(Efw2Employer employer, int year)
    {
        var record = new Efw2Record(RecordLength, "RE")
            .Count(3, 6, year)
            .Digits(8, 16, employer.Ein)
            .Text(26, 26, "0")
            .Text(40, 96, employer.Name);
        employer.Address.WriteTo(record, 97, 119, 179);

        return record
            .Text(174, 174, employer.KindOfEmployer)
            .Text(219, 219, employer.EmploymentCode)
            .Text(221, 221, "0")
            .Text(222, 248, employer.Submitter.ContactName)
            .Text(249, 263, employer.Phone)
            .Text(264, 268, employer.PhoneExtension)
            .Exact(279, 318, employer.Submitter.ContactEmail);
    }

    private static Efw2Record Rw(UsW2 w2)
    {
        var employee = w2.Employee;
        var name = Efw2Name.Split(employee.Name);
        var record = new Efw2Record(RecordLength, "RW")
            .Digits(3, 11, Efw2Fields.Ssn(employee))
            .Name(12, 26, name.First)
            .Name(27, 41, name.Middle)
            .Name(42, 61, name.Last)
            .Name(62, 65, name.Suffix);
        Efw2Fields.AddressOf(employee).WriteTo(record, 66, 88, 148);

        record.Zeros(RwMoney, 11);
        foreach (var (box, rw, _) in EmployeeFields)
        {
            record.Money(rw, rw + 10, Efw2Fields.Amount(w2, box));
        }

        return record
            .Text(486, 486, w2.StatutoryEmployee ? "1" : "0")
            .Text(488, 488, w2.RetirementPlan ? "1" : "0")
            .Text(489, 489, "0")
            .Text(490, 492, w2.TippedOccupationCode);
    }

    private static Efw2Record Ro(UsW2 w2)
    {
        var record = new Efw2Record(RecordLength, "RO").Zeros(RoMoney, 11);
        foreach (var (box, ro, _) in OptionalFields)
        {
            record.Money(ro, ro + 10, Efw2Fields.Amount(w2, box));
        }

        return record;
    }

    private static Efw2Record Rt(IReadOnlyList<UsW2> w2s)
    {
        var record = new Efw2Record(RecordLength, "RT").Count(3, 9, w2s.Count).Zeros(RtMoney, 15);
        foreach (var (box, _, rt) in EmployeeFields)
        {
            record.Money(rt, rt + 14, w2s.Sum(w => Efw2Fields.Amount(w, box)));
        }

        return record;
    }

    private static Efw2Record Ru(IReadOnlyList<UsW2> w2s)
    {
        var record = new Efw2Record(RecordLength, "RU").Count(3, 9, w2s.Count).Zeros(RuMoney, 15);
        foreach (var (box, _, ru) in OptionalFields)
        {
            record.Money(ru, ru + 14, w2s.Sum(w => Efw2Fields.Amount(w, box)));
        }

        return record;
    }
}

/// <summary>The employer and submitter fields of the SSA's files, which are the company's own since the employer prepares the file itself.</summary>
internal sealed record Efw2Employer(
    string Ein,
    string Name,
    Efw2Address Address,
    string EmploymentCode,
    string KindOfEmployer,
    string Phone,
    string PhoneExtension,
    Efw2Submitter Submitter)
{
    public static Efw2Employer From(CompanyData data, Efw2Submitter submitter)
    {
        var company = data.Settings.Company;
        if (!Efw2Input.IsValidEin(company.Ein))
        {
            throw new ArgumentException("The company's EIN must have nine digits and begin with a prefix the IRS issues.", nameof(data));
        }

        if (string.IsNullOrWhiteSpace(company.Address) || string.IsNullOrWhiteSpace(company.City)
            || Efw2Input.AddressProblem(company.Address, company.City, company.ProvinceState, company.PostalCode, company.Country, required: true) != Efw2AddressProblem.None)
        {
            throw new ArgumentException("The company's address needs a street, a city, a US state and a five- or nine-digit ZIP code, or a country the SSA lists.", nameof(data));
        }

        if (Efw2Fields.Clean(submitter.UserId).Length != 8)
        {
            throw new ArgumentException("The BSO user ID must have eight characters.", nameof(submitter));
        }

        if (!Efw2Input.IsValidPhone(submitter.ContactPhone) || !Efw2Input.IsValidEmail(submitter.ContactEmail))
        {
            throw new ArgumentException("The contact needs a phone number with area code and an e-mail address the SSA accepts.", nameof(submitter));
        }

        var (phone, extension) = Efw2Input.SplitPhone(submitter.ContactPhone);
        return new Efw2Employer(
            Efw2Fields.DigitsOf(company.Ein),
            company.Name,
            Efw2Address.Of(company.Address, company.City, company.ProvinceState, company.PostalCode, company.Country),
            // Appendix E: F is a Form 944 filer, R every other Form 941 filer.
            company.UsPayroll?.FilesForm944 == true ? "F" : "R",
            Efw2Fields.KindOfEmployer(company.UsPayroll?.KindOfEmployer ?? UsKindOfEmployer.None),
            phone,
            extension,
            submitter);
    }
}

/// <summary>An employee's name in the separate fields the SSA asks for.</summary>
internal sealed record Efw2Name(string First, string Middle, string Last, string Suffix)
{
    private static readonly string[] Suffixes = ["JR", "SR", "II", "III", "IV"];

    // Lower-case words that begin a surname such as "de la Cruz" or "van Beethoven"; a capitalised Van or Le is as often a given name, as in "Anh Van Nguyen".
    private static readonly string[] Particles = ["da", "das", "de", "del", "della", "den", "der", "di", "dos", "du", "la", "le", "ten", "ter", "van", "von"];

    public static Efw2Name Split(string? name)
    {
        var parts = (name ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
        var suffix = string.Empty;
        var last = parts.Count > 0 ? parts[^1].TrimEnd('.', ',').ToUpperInvariant() : string.Empty;

        // A V needs two names before it, since after a single name it is more likely a last initial than "the fifth".
        if ((parts.Count >= 2 && Suffixes.Contains(last)) || (parts.Count >= 3 && last == "V"))
        {
            suffix = parts[^1].TrimEnd('.', ',');
            parts.RemoveAt(parts.Count - 1);
        }

        // Publication 42-007 makes the last name the required one, so a single name goes there.
        if (parts.Count <= 1)
        {
            return new Efw2Name(string.Empty, string.Empty, parts.FirstOrDefault() ?? string.Empty, suffix);
        }

        var surname = parts.Count - 1;
        while (surname > 1 && Particles.Contains(parts[surname - 1], StringComparer.Ordinal))
        {
            surname--;
        }

        return new Efw2Name(parts[0], string.Join(' ', parts.Skip(1).Take(surname - 1)), string.Join(' ', parts.Skip(surname)), suffix);
    }

    /// <summary>A name part as the SSA's name fields hold it: upper case letters, hyphens, apostrophes and spaces.</summary>
    public static string Field(string? value) =>
        new string(Efw2Fields.Clean(value).Where(c => char.IsAsciiLetter(c) || c is '-' or '\'' or ' ').ToArray()).Trim().ToUpperInvariant();

    /// <summary>Whether two names fill the SSA's name fields the same way, so writing one differently from the other needs no correction.</summary>
    public static bool Same(string? a, string? b)
    {
        var (x, y) = (Split(a), Split(b));
        return Field(x.First) == Field(y.First) && Field(x.Middle) == Field(y.Middle) && Field(x.Last) == Field(y.Last) && Field(x.Suffix) == Field(y.Suffix);
    }
}

/// <summary>Values the EFW2 and EFW2C files share.</summary>
internal static class Efw2Fields
{
    /// <summary>The NACTP vendor code that goes with software code 99; Argo Books has none yet, so the field stays blank.</summary>
    public const string SoftwareVendorCode = "";

    public const string SoftwareCode = "99";

    public const string SelfPrepared = "L";

    /// <summary>The kind of employer's letter in RE position 174 and RCE position 227.</summary>
    public static string KindOfEmployer(UsKindOfEmployer kind) => kind switch
    {
        UsKindOfEmployer.TaxExempt => "T",
        UsKindOfEmployer.StateOrLocalGovernment => "S",
        UsKindOfEmployer.TaxExemptStateOrLocalGovernment => "Y",
        UsKindOfEmployer.FederalGovernment => "F",
        _ => "N",
    };

    /// <summary>An employee's home address in the SSA's fields, refused when the SSA would reject it.</summary>
    public static Efw2Address AddressOf(Employee employee)
    {
        var address = employee.Address;
        if (Efw2Input.AddressProblem(address.Street, address.City, address.State, address.ZipCode, address.Country) != Efw2AddressProblem.None)
        {
            throw new ArgumentException($"{employee.Name}'s address needs a US state and a five- or nine-digit ZIP code, or a country the SSA lists.", nameof(employee));
        }

        return Efw2Address.Of(address.Street, address.City, address.State, address.ZipCode, address.Country);
    }

    /// <summary>A W-2 box as <see cref="UsFormFigures.W2Lines"/> names it, such as "1" or "12 D".</summary>
    public static decimal Amount(UsW2 w2, string box) => box switch
    {
        "1" => w2.Box1,
        "2" => w2.Box2,
        "3" => w2.Box3,
        "4" => w2.Box4,
        "5" => w2.Box5,
        "6" => w2.Box6,
        "7" => w2.Box7,
        _ when box.StartsWith("12 ", StringComparison.Ordinal) => w2.Box12.Where(c => c.Code == box[3..]).Sum(c => c.Amount),
        _ => 0m,
    };

    /// <summary>The SSN's nine digits, or zeros when it is missing, as both specifications ask.</summary>
    public static string Ssn(Employee employee)
    {
        var digits = DigitsOf(employee.Us?.Ssn);
        return digits.Length == 9 ? digits : new string('0', 9);
    }

    public static string DigitsOf(string? value) => new((value ?? string.Empty).Where(char.IsAsciiDigit).ToArray());

    public static (string Code, string Extension) Zip(string? zip)
    {
        var digits = DigitsOf(zip);
        return (digits.Length >= 5 ? digits[..5] : digits, digits.Length >= 9 ? digits[5..9] : string.Empty);
    }

    /// <summary>The value in the keyboard characters Appendix D allows, with accents taken off letters and runs of spaces closed up.</summary>
    public static string Clean(string? value)
    {
        var decomposed = (value ?? string.Empty).Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder(decomposed.Length);
        foreach (var c in decomposed)
        {
            if (c is >= ' ' and <= '~')
            {
                builder.Append(c);
            }
            else if (char.IsWhiteSpace(c))
            {
                builder.Append(' ');
            }
        }

        return string.Join(' ', builder.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }
}

/// <summary>One fixed-length record, written field by field at the positions the specification gives, counted from 1.</summary>
internal sealed class Efw2Record
{
    private readonly char[] _chars;

    public Efw2Record(int length, string identifier)
    {
        _chars = new string(' ', length).ToCharArray();
        Put(1, identifier.Length, identifier);
    }

    /// <summary>An alphanumeric field: upper case, left-justified and blank-filled.</summary>
    public Efw2Record Text(int from, int to, string? value) =>
        Put(from, to, Efw2Fields.Clean(value).ToUpperInvariant());

    /// <summary>A name field, which holds letters, hyphens, apostrophes and spaces only.</summary>
    public Efw2Record Name(int from, int to, string? value) => Put(from, to, Efw2Name.Field(value));

    /// <summary>The e-mail address, which keeps its case.</summary>
    public Efw2Record Exact(int from, int to, string? value) => Put(from, to, Efw2Fields.Clean(value).Replace(" ", string.Empty));

    public Efw2Record Digits(int from, int to, string? value) => Put(from, to, Efw2Fields.DigitsOf(value));

    /// <summary>A count, right-justified and zero-filled.</summary>
    public Efw2Record Count(int from, int to, long value) =>
        Put(from, to, Fill(value.ToString(CultureInfo.InvariantCulture), to - from + 1));

    /// <summary>Dollars and cents with the decimal point assumed, right-justified and zero-filled, never negative.</summary>
    public Efw2Record Money(int from, int to, decimal amount)
    {
        if (amount < 0m)
        {
            throw new InvalidOperationException("The SSA's files take no negative amounts.");
        }

        var cents = Math.Round(amount * 100m, 0, MidpointRounding.AwayFromZero);
        return Put(from, to, Fill(cents.ToString("0", CultureInfo.InvariantCulture), to - from + 1));
    }

    /// <summary>Zeros in each money field starting at <paramref name="starts"/>, each <paramref name="length"/> long.</summary>
    public Efw2Record Zeros(IEnumerable<int> starts, int length)
    {
        foreach (var start in starts)
        {
            Put(start, start + length - 1, new string('0', length));
        }

        return this;
    }

    public override string ToString() => new(_chars);

    /// <summary>The records as the file: ASCII, each record followed by a carriage return and line feed.</summary>
    public static byte[] File(IEnumerable<Efw2Record> records)
    {
        var text = new StringBuilder();
        foreach (var record in records)
        {
            text.Append(record).Append("\r\n");
        }

        return Encoding.ASCII.GetBytes(text.ToString());
    }

    private static string Fill(string digits, int length) =>
        digits.Length <= length
            ? digits.PadLeft(length, '0')
            : throw new InvalidOperationException("The amount is too large for its field in the SSA's file.");

    private Efw2Record Put(int from, int to, string value)
    {
        var length = to - from + 1;
        var text = value.Length > length ? value[..length] : value;
        text.CopyTo(0, _chars, from - 1, text.Length);
        for (var i = from - 1 + text.Length; i < to; i++)
        {
            _chars[i] = ' ';
        }

        return this;
    }
}
