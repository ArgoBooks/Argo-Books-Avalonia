using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Payroll;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace ArgoBooks.Core.Services.Payroll.Us;

/// <summary>One W-2 box on a W-2c, named as <see cref="UsFormFigures.W2Lines"/> names it, with what was reported and what is right.</summary>
public sealed record W2cBox(string Box, decimal Previous, decimal Correct);

/// <summary>Renders each employee's Form W-2c (Rev. 1-2026) Copies B, C, 2 and 1, filling only the boxes being corrected.</summary>
public static class W2cPdfRenderer
{
    private const float Line = 0.75f;
    private const float MoneyRow = 26f;
    private const string Box12Prefix = "12 ";
    private const string Box14Prefix = "14a ";
    private const string Box14bPrefix = "14b ";

    private sealed record Copy(string Name, string Purpose, bool NoticeToEmployeeFollows = false);

    private sealed record Employer(string Name, IReadOnlyList<string> Address, string Ein);

    // Copy A goes to the SSA in the EFW2C file, and Copy D is the employer's own, so neither is printed.
    private static readonly Copy[] Copies =
    [
        new("Copy B", "To Be Filed With Employee's FEDERAL Tax Return"),
        new("Copy C", "For EMPLOYEE'S RECORDS", NoticeToEmployeeFollows: true),
        new("Copy 2", "To Be Filed With Employee's State, City, or Local Income Tax Return"),
        new("Copy 1", "For State, City, or Local Tax Department"),
    ];

    /// <summary>The boxes whose amount changed, in W-2 box order, each with the amount filed and the correct one.</summary>
    public static IReadOnlyList<W2cBox> ChangedBoxes(UsW2Correction correction)
    {
        ArgumentNullException.ThrowIfNull(correction);

        var previous = UsFormFigures.W2Lines([correction.Previous]);
        var correct = UsFormFigures.W2Lines([correction.Correct]);
        var boxes = previous.Select(UsFormFigures.BoxOf)
            .Concat(correct.Select(UsFormFigures.BoxOf))
            .Distinct(StringComparer.Ordinal);

        decimal Amount(IReadOnlyList<UsFormLine> lines, string box) =>
            lines.Where(l => UsFormFigures.BoxOf(l) == box).Sum(l => l.Amount);

        return boxes
            .Select(box => new W2cBox(box, Amount(previous, box), Amount(correct, box)))
            .Where(b => b.Previous != b.Correct)
            .ToList();
    }

    /// <summary>An amount as a W-2c shows it: the General Instructions for Forms W-2 and W-3 have a changed amount of zero entered as "-0-".</summary>
    public static string AmountText(decimal amount) => amount == 0m ? "-0-" : PayrollPdf.Money(amount);

    /// <summary>Each employee's copies, each copy on its own page and the Notice to Employee after Copy C.</summary>
    public static byte[] Render(CompanyData data, IReadOnlyList<UsW2Correction> corrections)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(corrections);

        if (corrections.Count == 0)
        {
            throw new ArgumentException("There is no correction to render.", nameof(corrections));
        }

        QuestPdfSetup.Apply();

        var employer = EmployerOf(data);
        using var ms = new MemoryStream();

        Document.Create(container =>
        {
            foreach (var correction in corrections)
            {
                var sets = CodeSets(ChangedBoxes(correction)).Count;
                for (var set = 0; set < sets; set++)
                {
                    var thisSet = set;
                    foreach (var copy in Copies)
                    {
                        container.Page(page =>
                        {
                            Setup(page);
                            page.Content().Element(c => DrawCopy(c, employer, correction, copy, thisSet));
                        });

                        if (copy.NoticeToEmployeeFollows && thisSet == 0)
                        {
                            container.Page(page =>
                            {
                                Setup(page);
                                page.Content().Element(NoticeToEmployee);
                            });
                        }
                    }
                }
            }
        }).GeneratePdf(ms);

        return ms.ToArray();
    }

    private static void Setup(PageDescriptor page)
    {
        page.Size(PageSizes.Letter);
        page.Margin(30);
        page.DefaultTextStyle(t => t.FontSize(8).FontFamily("Helvetica"));
    }

    /// <summary>The Notice to Employee printed on the back of Copy C of the official form.</summary>
    private static void NoticeToEmployee(IContainer container)
    {
        container.Column(col =>
        {
            col.Spacing(6);
            col.Item().Text("Notice to Employee").FontSize(11).SemiBold();
            col.Item().Text("This is a corrected Form W-2 (or Form W-2AS, W-2CM, W-2GU, W-2VI, or W-2c) for the tax year shown in box c. "
                            + "If you have filed an income tax return for the year shown, you may have to file an amended return. Compare "
                            + "amounts on this form with those reported on your income tax return. If the corrected amounts change your U.S. "
                            + "income tax, file Form 1040-X with Copy B of this Form W-2c to amend the return you already filed.");
            col.Item().Text("If there is a correction in box 5, Medicare wages and tips, use the corrected amount to determine if you need "
                            + "to file or amend Form 8959. Attach an original or amended Form 8959 to Form 1040 or 1040-X, as applicable.");
            col.Item().Text("If you have not filed your return for the year shown in box c, attach Copy B of the original Form W-2 you "
                            + "received from your employer and Copy B of this Form W-2c to your return when you file it.");
            col.Item().Text("For more information, contact your nearest Internal Revenue Service office. Employees in American Samoa, the "
                            + "Commonwealth of the Northern Mariana Islands, Guam, or the U.S. Virgin Islands should contact their local "
                            + "taxing authority for more information.");
            col.Item().Text("Future developments. For the latest information about Form W-2c and its instructions, such as legislation "
                            + "enacted after we release them, go to www.irs.gov/FormW2c.");
        });
    }

    // The W-2c holds four box 12 codes, so more changed codes go on another W-2c that fills in only the employee and box 12.
    private static List<List<W2cBox>> CodeSets(IReadOnlyList<W2cBox> changed)
    {
        var sets = changed.Where(b => b.Box.StartsWith(Box12Prefix, StringComparison.Ordinal)).Chunk(4).Select(c => c.ToList()).ToList();
        return sets.Count > 0 ? sets : [[]];
    }

    private static void DrawCopy(IContainer container, Employer employer, UsW2Correction correction, Copy copy, int set)
    {
        var employee = correction.Correct.Employee;
        var (first, last, suffix) = SplitName(employee.Name);
        var all = ChangedBoxes(correction);
        var codes = CodeSets(all)[set];
        var changed = set == 0 ? all : codes;
        var year = correction.Correct.Year.ToString(CultureInfo.InvariantCulture);
        var previous = set == 0 ? correction.Previous : correction.Previous with { StatutoryEmployee = false, RetirementPlan = false };
        var correct = set == 0 ? correction.Correct : correction.Correct with { StatutoryEmployee = false, RetirementPlan = false };

        string Previous(string box) => changed.FirstOrDefault(b => b.Box == box) is { } b ? AmountText(b.Previous) : string.Empty;
        string Correct(string box) => changed.FirstOrDefault(b => b.Box == box) is { } b ? AmountText(b.Correct) : string.Empty;
        var other = changed.Where(b => b.Box.StartsWith(Box14Prefix, StringComparison.Ordinal)).ToList();
        var occupation = changed.Where(b => b.Box.StartsWith(Box14bPrefix, StringComparison.Ordinal)).ToList();

        container.Column(col =>
        {
            col.Item().PaddingBottom(4).Row(head =>
            {
                head.RelativeItem().AlignBottom().Text("OMB No. 1545-0029").FontSize(7);
                head.AutoItem().AlignBottom().Text(t =>
                {
                    t.Span(copy.Name).FontSize(9).Bold();
                    t.Span($"--{copy.Purpose}").FontSize(8);
                });
            });

            col.Item().Border(Line).Column(form =>
            {
                form.Item().Row(top =>
                {
                    top.RelativeItem(5).BorderRight(Line).Column(left =>
                    {
                        Cell(left, "a  Employer's name, address, and ZIP code", v =>
                        {
                            v.Item().Text(employer.Name).FontSize(9).SemiBold();
                            foreach (var line in employer.Address)
                            {
                                v.Item().Text(line).FontSize(9);
                            }
                        });
                        left.Item().BorderTop(Line).Column(c =>
                            Cell(c, "b  Employer identification number (EIN)", v => v.Item().Text(employer.Ein).FontSize(9)));
                    });

                    top.RelativeItem(6).Column(right =>
                    {
                        right.Item().Row(r =>
                        {
                            r.RelativeItem().BorderRight(Line).Column(c =>
                                Cell(c, "c  Tax year/Form corrected", v => v.Item().Text($"{year} / W-2").FontSize(9)));
                            r.RelativeItem().Column(c =>
                                Cell(c, "d  Employee's correct SSN", v => v.Item().Text(Ssn(employee)).FontSize(9)));
                        });
                        right.Item().BorderTop(Line).PaddingHorizontal(4).PaddingVertical(3).Row(r =>
                        {
                            r.ConstantItem(12).AlignMiddle().Width(8).Height(8).Border(Line).AlignCenter().AlignMiddle()
                                .Text(correction.SsnChanged || correction.NameChanged ? "X" : string.Empty).FontSize(6).Bold();
                            r.RelativeItem().Text("e  Corrected SSN and/or name. (Check this box and complete boxes f and/or g if incorrect "
                                                  + "on form previously filed.)").FontSize(6.5f).FontColor(Colors.Grey.Darken2);
                        });
                        right.Item().BorderTop(Line).PaddingHorizontal(4).PaddingTop(2).Text(
                            "Complete boxes f and/or g only if incorrect on form previously filed:").FontSize(6.5f).FontColor(Colors.Grey.Darken2);
                        right.Item().Column(c => Cell(c, "f  Employee's previously reported SSN", v =>
                            v.Item().Text(correction.SsnChanged ? FormatSsn(correction.ReportedSsn) : string.Empty).FontSize(9)));
                        right.Item().BorderTop(Line).Column(c => Cell(c, "g  Employee's previously reported name", v =>
                            v.Item().Text(correction.NameChanged ? correction.ReportedName ?? string.Empty : string.Empty).FontSize(9)));
                        right.Item().BorderTop(Line).Row(name =>
                        {
                            name.RelativeItem(4).BorderRight(Line).Column(c =>
                                Cell(c, "h  Employee's first name and initial", v => v.Item().Text(first).FontSize(9)));
                            name.RelativeItem(4).BorderRight(Line).Column(c => Cell(c, "Last name", v => v.Item().Text(last).FontSize(9)));
                            name.RelativeItem(1).Column(c => Cell(c, "Suff.", v => v.Item().Text(suffix).FontSize(9)));
                        });
                        right.Item().BorderTop(Line).Column(c => Cell(c, "i  Employee's address and ZIP code", v =>
                        {
                            foreach (var line in UsAddressLines(employee.Address))
                            {
                                v.Item().Text(line).FontSize(9);
                            }
                        }));
                    });
                });

                form.Item().BorderTop(Line).PaddingHorizontal(4).PaddingVertical(3).Text(
                    "Note: Only complete money fields that are being corrected. (Exception: For corrections involving MQGE, see Boxes 5 "
                    + "and 6 under Specific Instructions for Form W-2c in the General Instructions for Forms W-2 and W-3.)").FontSize(6.5f);

                form.Item().BorderTop(Line).Row(money =>
                {
                    money.RelativeItem().BorderRight(Line).Column(c =>
                        OddBoxes(c, "Previously reported", Previous, previous, other, OccupationText(occupation, b => b.Previous), b => b.Previous));
                    money.RelativeItem().BorderRight(Line).Column(c =>
                        OddBoxes(c, "Correct information", Correct, correct, other, OccupationText(occupation, b => b.Correct), b => b.Correct));
                    money.RelativeItem().BorderRight(Line).Column(c => EvenBoxes(c, "Previously reported", Previous, codes, b => b.Previous));
                    money.RelativeItem().Column(c => EvenBoxes(c, "Correct information", Correct, codes, b => b.Correct));
                });

                form.Item().BorderTop(Line).Element(c => StateCorrection(c, correction, changed));
                form.Item().BorderTop(Line).Element(c => LocalCorrection(c, correction, changed));
            });

            col.Item().PaddingTop(3).Row(footer =>
            {
                footer.AutoItem().AlignBottom().Text("Form").FontSize(7);
                footer.AutoItem().PaddingLeft(3).AlignBottom().Text("W-2c").FontSize(16).Bold();
                footer.AutoItem().PaddingLeft(4).AlignBottom().Text("(Rev. 1-2026)").FontSize(7);
                footer.RelativeItem().AlignCenter().AlignBottom().Text("Corrected Wage and Tax Statement").FontSize(10).SemiBold();
                footer.AutoItem().AlignBottom().Text("Department of the Treasury, Internal Revenue Service").FontSize(7);
            });
        });
    }

    /// <summary>The box 14b code on one side of a changed occupation code, kept as a 1 against the code it names.</summary>
    private static string OccupationText(IReadOnlyList<W2cBox> occupation, Func<W2cBox, decimal> side) =>
        string.Join(", ", occupation.Where(b => side(b) != 0m).Select(b => b.Box[Box14bPrefix.Length..]));

    /// <summary>A column of boxes 1, 3, 5, 7, 9, 11, 13 and 14 under one heading, as the left half of the form lays them out, with each changed box 14a item.</summary>
    private static void OddBoxes(ColumnDescriptor col, string heading, Func<string, string> amount, UsW2 w2, IReadOnlyList<W2cBox> other,
        string occupation, Func<W2cBox, decimal> side)
    {
        Heading(col, heading);
        MoneyBox(col, "1  Wages, tips, other compensation", amount("1"));
        MoneyBox(col, "3  Social security wages", amount("3"));
        MoneyBox(col, "5  Medicare wages and tips", amount("5"));
        MoneyBox(col, "7  Social security tips", amount("7"));
        col.Item().BorderTop(Line).MinHeight(MoneyRow).Background(Colors.Grey.Lighten3).PaddingHorizontal(4).PaddingTop(2.5f)
            .Text("9").FontSize(6.5f).FontColor(Colors.Grey.Darken2);
        MoneyBox(col, "11  Nonqualified plans", string.Empty);

        // The General Instructions check box 13 under "Previously reported" as it was on the original W-2, and under "Correct information" as it should be.
        col.Item().BorderTop(Line).MinHeight(MoneyRow).PaddingHorizontal(4).PaddingVertical(2).Row(row =>
        {
            row.AutoItem().PaddingRight(3).Text("13").FontSize(6.5f).FontColor(Colors.Grey.Darken2);
            Tick(row.RelativeItem(), "Statutory employee", w2.StatutoryEmployee);
            Tick(row.RelativeItem(), "Retirement plan", w2.RetirementPlan);
            Tick(row.RelativeItem(), "Third-party sick pay", false);
        });
        col.Item().BorderTop(Line).MinHeight(MoneyRow).PaddingHorizontal(4).PaddingVertical(2.5f).Column(c =>
        {
            c.Item().Text("14a  Other (see instructions)").FontSize(6.5f).FontColor(Colors.Grey.Darken2);
            foreach (var entry in other)
            {
                c.Item().Row(r =>
                {
                    r.RelativeItem().Text(entry.Box[Box14Prefix.Length..]).FontSize(8);
                    r.AutoItem().Text(AmountText(side(entry))).FontSize(8);
                });
            }
        });
        MoneyBox(col, "14b  Treasury Tipped Occupation Code(s)", occupation);
    }

    /// <summary>A column of boxes 2, 4, 6, 8, 10 and 12a to 12d under one heading, as the right half of the form lays them out.</summary>
    private static void EvenBoxes(ColumnDescriptor col, string heading, Func<string, string> amount, IReadOnlyList<W2cBox> codes,
        Func<W2cBox, decimal> side)
    {
        Heading(col, heading);
        MoneyBox(col, "2  Federal income tax withheld", amount("2"));
        MoneyBox(col, "4  Social security tax withheld", amount("4"));
        MoneyBox(col, "6  Medicare tax withheld", amount("6"));
        MoneyBox(col, "8  Allocated tips", string.Empty);
        MoneyBox(col, "10  Dependent care benefits", string.Empty);

        string[] slots = ["12a  See instructions for box 12", "12b", "12c", "12d"];
        for (var i = 0; i < slots.Length; i++)
        {
            var entry = i < codes.Count ? codes[i] : null;
            col.Item().BorderTop(Line).MinHeight(MoneyRow).PaddingHorizontal(4).PaddingVertical(2.5f).Column(c =>
            {
                c.Item().Text(slots[i]).FontSize(6.5f).FontColor(Colors.Grey.Darken2);
                c.Item().Row(r =>
                {
                    r.ConstantItem(24).BorderRight(Line).Text(entry?.Box[Box12Prefix.Length..] ?? string.Empty).FontSize(9).SemiBold();
                    r.RelativeItem().AlignRight().Text(entry is null ? string.Empty : AmountText(side(entry))).FontSize(9);
                });
            });
        }
    }

    private static void Heading(ColumnDescriptor col, string heading) =>
        col.Item().Background(Colors.Grey.Lighten4).PaddingVertical(2).AlignCenter().Text(heading).FontSize(7.5f).SemiBold();

    private static void MoneyBox(ColumnDescriptor col, string caption, string amount) =>
        col.Item().BorderTop(Line).MinHeight(MoneyRow).PaddingHorizontal(4).PaddingVertical(2.5f).Column(c =>
        {
            c.Item().Text(caption).FontSize(6.5f).FontColor(Colors.Grey.Darken2);
            c.Item().AlignRight().Text(amount).FontSize(9);
        });

    /// <summary>Boxes 15 to 17 for each state whose figures changed, two to a row as the form has them.</summary>
    private static void StateCorrection(IContainer container, UsW2Correction correction, IReadOnlyList<W2cBox> changed)
    {
        var states = changed
            .Where(b => b.Box.StartsWith("16 ", StringComparison.Ordinal) || b.Box.StartsWith("17 ", StringComparison.Ordinal))
            .Select(b => b.Box[3..])
            .Distinct(StringComparer.Ordinal)
            .ToList();

        string Id(UsW2 w2, string state) =>
            $"{state}  {w2.States.FirstOrDefault(s => s.State == state)?.EmployerStateId ?? string.Empty}".Trim();

        Correction(container, "State Correction Information", states,
        [
            ("15  State / Employer's state ID number", (w2, state, _) => Id(w2, state)),
            ("16  State wages, tips, etc.", (_, state, side) => Changed(changed, $"16 {state}", side)),
            ("17  State income tax", (_, state, side) => Changed(changed, $"17 {state}", side)),
        ], correction);
    }

    /// <summary>Boxes 18 to 20 for each locality whose figures changed, kept apart by area code and named in box 20.</summary>
    private static void LocalCorrection(IContainer container, UsW2Correction correction, IReadOnlyList<W2cBox> changed)
    {
        var localities = changed
            .Where(b => b.Box.StartsWith("18 ", StringComparison.Ordinal) || b.Box.StartsWith("19 ", StringComparison.Ordinal))
            .Select(b => b.Box[3..])
            .Distinct(StringComparer.Ordinal)
            .ToList();

        string Name(UsW2 w2, string areaId) =>
            w2.Locals.Concat(correction.Correct.Locals).Concat(correction.Previous.Locals)
                .FirstOrDefault(l => l.AreaId == areaId)?.Name ?? areaId;

        Correction(container, "Locality Correction Information", localities,
        [
            ("18  Local wages, tips, etc.", (_, areaId, side) => Changed(changed, $"18 {areaId}", side)),
            ("19  Local income tax", (_, areaId, side) => Changed(changed, $"19 {areaId}", side)),
            ("20  Locality name", (w2, areaId, _) => Name(w2, areaId)),
        ], correction);
    }

    private static string Changed(IReadOnlyList<W2cBox> changed, string box, bool correct) =>
        changed.FirstOrDefault(b => b.Box == box) is { } b ? AmountText(correct ? b.Correct : b.Previous) : string.Empty;

    /// <summary>A correction table: "Previously reported" and "Correct information", each with slots 1. and 2., and a row of boxes per pair of places.</summary>
    private static void Correction(IContainer container, string title, IReadOnlyList<string> places,
        (string Caption, Func<UsW2, string, bool, string> Value)[] rows, UsW2Correction correction)
    {
        var pairs = places.Chunk(2).ToList();
        if (pairs.Count == 0)
        {
            pairs.Add([]);
        }

        container.Column(col =>
        {
            col.Item().Background(Colors.Grey.Lighten4).PaddingVertical(2).AlignCenter().Text(title).FontSize(7.5f).SemiBold();
            foreach (var pair in pairs)
            {
                col.Item().BorderTop(Line).Table(table =>
                {
                    table.ColumnsDefinition(c =>
                    {
                        for (var i = 0; i < 4; i++)
                        {
                            c.RelativeColumn();
                        }
                    });

                    string[] headings = ["Previously reported  1.", "2.", "Correct information  1.", "2."];
                    for (var i = 0; i < headings.Length; i++)
                    {
                        IContainer cell = table.Cell();
                        if (i < headings.Length - 1)
                        {
                            cell = cell.BorderRight(Line);
                        }

                        cell.PaddingHorizontal(4).PaddingVertical(2).Text(headings[i]).FontSize(6.5f).SemiBold();
                    }

                    foreach (var (caption, value) in rows)
                    {
                        for (var i = 0; i < 4; i++)
                        {
                            var place = i % 2 < pair.Length ? pair[i % 2] : null;
                            var correct = i >= 2;
                            var w2 = correct ? correction.Correct : correction.Previous;
                            var cell = table.Cell().BorderTop(Line);
                            if (i < 3)
                            {
                                cell = cell.BorderRight(Line);
                            }

                            cell.MinHeight(MoneyRow).PaddingHorizontal(4).PaddingVertical(2.5f).Column(c =>
                            {
                                c.Item().Text(caption).FontSize(6.5f).FontColor(Colors.Grey.Darken2);
                                c.Item().AlignRight().Text(place is null ? string.Empty : value(w2, place, correct)).FontSize(9);
                            });
                        }
                    }
                });
            }
        });
    }

    /// <summary>A form box: a small caption on top and the value below it.</summary>
    private static void Cell(ColumnDescriptor col, string caption, Action<ColumnDescriptor> value) =>
        col.Item().PaddingHorizontal(4).PaddingVertical(2.5f).Column(c =>
        {
            c.Item().Text(caption).FontSize(6.5f).FontColor(Colors.Grey.Darken2);
            c.Item().MinHeight(11).Column(value);
        });

    /// <summary>A labelled check box, ticked with an X.</summary>
    private static void Tick(IContainer container, string label, bool ticked) =>
        container.Column(c =>
        {
            c.Item().Text(label).FontSize(5.5f).FontColor(Colors.Grey.Darken2).AlignCenter();
            c.Item().PaddingTop(1).AlignCenter().Width(8).Height(8).Border(Line)
                .AlignCenter().AlignMiddle().Text(ticked ? "X" : string.Empty).FontSize(6).Bold();
        });

    private static Employer EmployerOf(CompanyData data)
    {
        var company = data.Settings.Company;
        var address = new List<string>();
        if (!string.IsNullOrWhiteSpace(company.Address))
        {
            address.Add(company.Address);
        }

        var city = CityLine(company.City, company.ProvinceState, company.PostalCode);
        if (city.Length > 0)
        {
            address.Add(city);
        }

        // Box b takes the full EIN in the 00-0000000 format.
        var ein = new string((company.Ein ?? string.Empty).Where(char.IsAsciiDigit).ToArray());
        return new Employer(company.Name, address, ein.Length == 9 ? $"{ein[..2]}-{ein[2..]}" : company.Ein ?? string.Empty);
    }

    /// <summary>The full number, which box d always shows.</summary>
    private static string Ssn(Employee employee) => FormatSsn(employee.Us?.Ssn);

    private static string FormatSsn(string? ssn)
    {
        var raw = ssn ?? string.Empty;
        var digits = new string(raw.Where(char.IsAsciiDigit).ToArray());
        return digits.Length == 9 ? $"{digits[..3]}-{digits[3..5]}-{digits[5..]}" : raw;
    }

    private static (string First, string Last, string Suffix) SplitName(string name)
    {
        var parts = (name ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
        var suffix = string.Empty;
        if (parts.Count > 2 && parts[^1].TrimEnd('.') is "Jr" or "Sr" or "II" or "III" or "IV")
        {
            suffix = parts[^1];
            parts.RemoveAt(parts.Count - 1);
        }

        return parts.Count switch
        {
            0 => (string.Empty, string.Empty, suffix),
            1 => (parts[0], string.Empty, suffix),
            _ => (string.Join(' ', parts.Take(parts.Count - 1)), parts[^1], suffix),
        };
    }

    private static IEnumerable<string> UsAddressLines(Address address)
    {
        if (!string.IsNullOrWhiteSpace(address.Street))
        {
            yield return address.Street;
        }

        var city = CityLine(address.City, address.State, address.ZipCode);
        if (city.Length > 0)
        {
            yield return city;
        }
    }

    // A US address has no comma before the ZIP code.
    private static string CityLine(string? city, string? state, string? zip)
    {
        var region = string.Join(" ", new[] { state, zip }.Where(s => !string.IsNullOrWhiteSpace(s)));
        return string.Join(", ", new[] { city, region }.Where(s => !string.IsNullOrWhiteSpace(s)));
    }
}
