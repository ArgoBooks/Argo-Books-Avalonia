using ArgoBooks.Core.Data;
using ArgoBooks.Core.Services.Payroll.Us.Rates;

namespace ArgoBooks.Core.Services.Payroll.Us.Efw2;

/// <summary>Builds the SSA's EFW2C file of W-2 corrections to Publication 42-014, EFW2C Tax Year 2026.</summary>
public static class Efw2cWriter
{
    public const int RecordLength = 1024;

    /// <summary>Each W-2 box the RCW record corrects, with the positions of its originally reported amount in the RCW and the RCT; the correct amount follows each.</summary>
    private static readonly (string Box, int Rcw, int Rct)[] EmployeeFields =
    [
        ("1", 244, 11), ("2", 266, 41), ("3", 288, 71), ("4", 310, 101), ("5", 332, 131), ("6", 354, 161), ("7", 376, 191),
        ("12 D", 442, 281), ("12 W", 618, 521),
    ];

    /// <summary>Each box 12 code the RCO record corrects, with the positions of its originally reported amount in the RCO and the RCU.</summary>
    private static readonly (string Box, int Rco, int Rcu)[] OptionalFields =
    [
        ("12 A", 299, 401), ("12 B", 321, 431), ("12 S", 79, 101), ("12 TP", 453, 611), ("12 TT", 475, 641),
    ];

    /// <summary>Whether the SSA has published the EFW2C format the writer follows for <paramref name="year"/>.</summary>
    public static bool Supports(int year) => year == 2026;

    /// <summary>Whether a correction changes a figure the SSA holds, rather than only state or local ones.</summary>
    public static bool ChangesSsaFigures(UsW2Correction correction)
    {
        ArgumentNullException.ThrowIfNull(correction);

        return Changed(correction, EmployeeFields.Select(f => f.Box).Concat(OptionalFields.Select(f => f.Box))).Count > 0
               || correction.Previous.StatutoryEmployee != correction.Correct.StatutoryEmployee
               || correction.Previous.RetirementPlan != correction.Correct.RetirementPlan
               || correction.Previous.TippedOccupationCode != correction.Correct.TippedOccupationCode;
    }

    /// <summary>The corrections file for every employee whose filed W-2 differs from today's figures in a box the SSA holds.</summary>
    public static byte[] Write(CompanyData data, int year, Efw2Submitter submitter, UsPayrollRateService? rates = null)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(submitter);

        if (!Supports(year))
        {
            throw new NotSupportedException($"The SSA has not published the EFW2C format for tax year {year}.");
        }

        var corrections = UsFormFigures.W2Corrections(data, year, rates).Where(ChangesSsaFigures).ToList();
        if (corrections.Count == 0)
        {
            throw new InvalidOperationException("No W-2 the SSA holds has changed since it was filed.");
        }

        var employer = Efw2Employer.From(data, submitter);
        var records = new List<Efw2Record> { Rca(employer), Rce(employer, year) };
        var employeeTotals = new Dictionary<string, (decimal Previous, decimal Correct)>(StringComparer.Ordinal);
        var optionalTotals = new Dictionary<string, (decimal Previous, decimal Correct)>(StringComparer.Ordinal);
        var optionalCount = 0;

        foreach (var correction in corrections)
        {
            records.Add(Rcw(correction, employeeTotals));

            var optional = Changed(correction, OptionalFields.Select(f => f.Box));
            if (optional.Count > 0)
            {
                var rco = new Efw2Record(RecordLength, "RCO");
                foreach (var (box, at, _) in OptionalFields.Where(f => optional.Contains(f.Box)))
                {
                    Pair(rco, at, 11, correction, box, optionalTotals);
                }

                records.Add(rco);
                optionalCount++;
            }
        }

        var rct = new Efw2Record(RecordLength, "RCT").Count(4, 10, corrections.Count);
        foreach (var (box, _, at) in EmployeeFields)
        {
            Total(rct, at, box, employeeTotals);
        }

        records.Add(rct);

        if (optionalCount > 0)
        {
            var rcu = new Efw2Record(RecordLength, "RCU").Count(4, 10, optionalCount);
            foreach (var (box, _, at) in OptionalFields)
            {
                Total(rcu, at, box, optionalTotals);
            }

            records.Add(rcu);
        }

        records.Add(new Efw2Record(RecordLength, "RCF").Count(4, 12, corrections.Count));
        return Efw2Record.File(records);
    }

    private static Efw2Record Rca(Efw2Employer employer)
    {
        var record = new Efw2Record(RecordLength, "RCA")
            .Digits(4, 12, employer.Ein)
            .Text(13, 20, employer.Submitter.UserId)
            .Text(21, 24, Efw2Fields.SoftwareVendorCode)
            .Text(30, 31, Efw2Fields.SoftwareCode)
            .Text(32, 88, employer.Name)
            // A submitter with no location address enters the delivery address in both fields.
            .Text(89, 110, employer.Street);
        Efw2Writer.Address(record, 111, employer.Street, employer.City, employer.State, employer.Zip);

        return record
            .Text(212, 238, employer.Submitter.ContactName)
            .Digits(239, 253, employer.Submitter.ContactPhone)
            .Exact(262, 301, employer.Submitter.ContactEmail)
            .Text(316, 316, Efw2Fields.SelfPrepared)
            .Text(317, 317, "0");
    }

    private static Efw2Record Rce(Efw2Employer employer, int year)
    {
        var record = new Efw2Record(RecordLength, "RCE")
            .Count(4, 7, year)
            .Digits(17, 25, employer.Ein)
            .Text(44, 100, employer.Name);
        Efw2Writer.Address(record, 123, employer.Street, employer.City, employer.State, employer.Zip);

        return record
            .Text(223, 223, employer.EmploymentCode)
            .Text(227, 227, Efw2Fields.NoneApply)
            .Text(228, 254, employer.Submitter.ContactName)
            .Digits(255, 269, employer.Submitter.ContactPhone)
            .Exact(285, 324, employer.Submitter.ContactEmail);
    }

    private static Efw2Record Rcw(UsW2Correction correction, Dictionary<string, (decimal Previous, decimal Correct)> totals)
    {
        var employee = correction.Correct.Employee;
        var name = Efw2Name.Split(employee.Name);
        var record = new Efw2Record(RecordLength, "RCW")
            .Digits(13, 21, Efw2Fields.Ssn(employee))
            .Name(72, 86, name.First)
            .Name(87, 101, name.Middle)
            .Name(102, 121, name.Last);
        Efw2Writer.Address(record, 144, employee.Address.Street, employee.Address.City, employee.Address.State, employee.Address.ZipCode);

        var boxes = Changed(correction, EmployeeFields.Select(f => f.Box));

        // Section 2.2: correcting social security wages or tips, or Medicare wages, repeats the others as reported in both columns.
        if (boxes.Contains("3") || boxes.Contains("5") || boxes.Contains("7"))
        {
            boxes.Add("3");
            boxes.Add("5");

            // A W-2 without tips leaves box 7 blank.
            if (correction.Previous.Box7 != 0m || correction.Correct.Box7 != 0m)
            {
                boxes.Add("7");
            }
        }

        foreach (var (box, at, _) in EmployeeFields.Where(f => boxes.Contains(f.Box)))
        {
            Pair(record, at, 11, correction, box, totals);
        }

        // A box 13 tick is reported only when it changed, as reported then as correct, and is otherwise left blank.
        Indicator(record, 1003, correction.Previous.StatutoryEmployee, correction.Correct.StatutoryEmployee);
        Indicator(record, 1005, correction.Previous.RetirementPlan, correction.Correct.RetirementPlan);
        if (correction.Previous.TippedOccupationCode != correction.Correct.TippedOccupationCode)
        {
            record
                .Text(1009, 1011, correction.Previous.TippedOccupationCode)
                .Text(1012, 1014, correction.Correct.TippedOccupationCode);
        }

        return record;
    }

    private static void Indicator(Efw2Record record, int at, bool previous, bool correct)
    {
        if (previous != correct)
        {
            record.Text(at, at, previous ? "1" : "0").Text(at + 1, at + 1, correct ? "1" : "0");
        }
    }

    /// <summary>The boxes among <paramref name="boxes"/> whose filed amount differs from today's.</summary>
    private static HashSet<string> Changed(UsW2Correction correction, IEnumerable<string> boxes) =>
        boxes.Where(b => Efw2Fields.Amount(correction.Previous, b) != Efw2Fields.Amount(correction.Correct, b))
            .ToHashSet(StringComparer.Ordinal);

    /// <summary>The originally reported amount and the correct one side by side, added to the totals record's running sums.</summary>
    private static void Pair(Efw2Record record, int at, int length, UsW2Correction correction, string box,
        Dictionary<string, (decimal Previous, decimal Correct)> totals)
    {
        var previous = Efw2Fields.Amount(correction.Previous, box);
        var correct = Efw2Fields.Amount(correction.Correct, box);
        record.Money(at, at + length - 1, previous).Money(at + length, at + 2 * length - 1, correct);

        var sum = totals.GetValueOrDefault(box);
        totals[box] = (sum.Previous + previous, sum.Correct + correct);
    }

    // Only fields some employee record completed are totalled; the rest stay blank.
    private static void Total(Efw2Record record, int at, string box, Dictionary<string, (decimal Previous, decimal Correct)> totals)
    {
        if (totals.TryGetValue(box, out var total))
        {
            record.Money(at, at + 14, total.Previous).Money(at + 15, at + 29, total.Correct);
        }
    }
}
