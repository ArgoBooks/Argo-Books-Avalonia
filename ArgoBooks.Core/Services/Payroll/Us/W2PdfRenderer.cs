using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us.Efw2;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace ArgoBooks.Core.Services.Payroll.Us;

/// <summary>Renders each employee's W-2 Copies B, C, 2, 1 and D to the box layout of IRS Publication 1141, then a W-3 summary.</summary>
public static class W2PdfRenderer
{
    private const float Line = 0.75f;

    private sealed record Copy(string Name, string Purpose, string? Notice, bool NoticeToEmployeeFollows = false);

    private sealed record Employer(string Name, IReadOnlyList<string> Address, string Ein, string Contact, string Phone, string Email,
        bool FilesForm944, IReadOnlyDictionary<string, string> StateIds, UsKindOfEmployer Kind = UsKindOfEmployer.None);

    // Copy A is left out because paper filing needs the red-ink form; it goes to the SSA electronically instead.
    private static readonly Copy[] Copies =
    [
        new("Copy B", "To Be Filed With Employee's FEDERAL Tax Return.",
            "This information is being furnished to the Internal Revenue Service.", NoticeToEmployeeFollows: true),
        new("Copy C", "For EMPLOYEE'S RECORDS (See Notice to Employee on the back of Copy B.)",
            "This information is being furnished to the Internal Revenue Service. If you are required to file a tax return, "
            + "a negligence penalty or other sanction may be imposed on you if this income is taxable and you fail to report it."),
        new("Copy 2", "To Be Filed With Employee's State, City, or Local Income Tax Return.", null),
        new("Copy 1", "For State, City, or Local Tax Department", null),
        new("Copy D", "For Employer.", null),
    ];

    /// <summary>Every employee's copies, each employee starting a new page, and the W-3 on the last page.</summary>
    public static byte[] Render(CompanyData data, IReadOnlyList<UsW2> w2s)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(w2s);

        QuestPdfSetup.Apply();

        var employer = EmployerOf(data);
        var year = (w2s.Count > 0 ? w2s[0].Year : DateTime.Today.Year).ToString(CultureInfo.InvariantCulture);
        using var ms = new MemoryStream();

        Document.Create(container =>
        {
            container.Page(page =>
            {
                Setup(page);
                page.Content().Column(col =>
                {
                    var forms = w2s.SelectMany(Forms).ToList();
                    for (var i = 0; i < forms.Count; i++)
                    {
                        var (w2, extra) = forms[i];
                        if (i > 0)
                        {
                            col.Item().PageBreak();
                        }

                        foreach (var copy in Copies)
                        {
                            col.Item().ShowEntire().PaddingBottom(16).Element(c => DrawCopy(c, employer, w2, copy, year));
                            if (copy.NoticeToEmployeeFollows && !extra)
                            {
                                col.Item().ShowEntire().PaddingBottom(16).Element(NoticeToEmployee);
                            }
                        }
                    }
                });
            });

            container.Page(page =>
            {
                Setup(page);
                page.Content().Element(c => DrawW3(c, employer, w2s, year));
            });
        }).GeneratePdf(ms);

        return ms.ToArray();
    }

    /// <summary>Box 12 in sets of four, the most one W-2 holds; there is always one set, even an empty one.</summary>
    public static IReadOnlyList<IReadOnlyList<(string Code, decimal Amount)>> Box12Sets(UsW2 w2)
    {
        ArgumentNullException.ThrowIfNull(w2);

        var sets = w2.Box12.Chunk(4).Select(IReadOnlyList<(string Code, decimal Amount)> (c) => c).ToList();
        return sets.Count > 0 ? sets : [[]];
    }

    /// <summary>The W-2 totals the W-3 carries, by box; codes A, B and TP and box 14b stay off it, as the W-3 instructions have it.</summary>
    internal static IReadOnlyDictionary<string, decimal> W3Totals(IReadOnlyList<UsW2> w2s)
    {
        decimal Sum(Func<UsW2, decimal> box) => w2s.Sum(box);

        var states = w2s.SelectMany(w => w.States).ToList();
        var locals = w2s.SelectMany(w => w.Locals).ToList();
        return new Dictionary<string, decimal>(StringComparer.Ordinal)
        {
            ["1"] = Sum(w => w.Box1),
            ["2"] = Sum(w => w.Box2),
            ["3"] = Sum(w => w.Box3),
            ["4"] = Sum(w => w.Box4),
            ["5"] = Sum(w => w.Box5),
            ["6"] = Sum(w => w.Box6),
            ["7"] = Sum(w => w.Box7),

            // Box 12a on the W-3 totals the elective deferrals, which here are the 401(k) and SIMPLE IRA codes.
            ["12a"] = w2s.SelectMany(w => w.Box12).Where(c => c.Code is "D" or "S").Sum(c => c.Amount),
            ["16"] = states.Sum(s => s.Wages),
            ["17"] = states.Sum(s => s.Tax),
            ["18"] = locals.Sum(l => l.Wages),
            ["19"] = locals.Sum(l => l.Tax),
        };
    }

    // The W-2 instructions put box 12 items past four on another W-2 that fills in only boxes a to f and box 12.
    private static IEnumerable<(UsW2 W2, bool Extra)> Forms(UsW2 w2) =>
        Box12Sets(w2).Select((set, i) => i == 0
            ? (w2 with { Box12 = set }, false)
            : (w2 with
            {
                Box1 = 0m, Box2 = 0m, Box3 = 0m, Box4 = 0m, Box5 = 0m, Box6 = 0m, Box12 = set,
                StatutoryEmployee = false, RetirementPlan = false, States = [], Locals = [],
                Box7 = 0m, TippedOccupationCode = null, Box14 = [],
            }, true));

    private static void Setup(PageDescriptor page)
    {
        page.Size(PageSizes.Letter);
        page.Margin(30);
        page.DefaultTextStyle(t => t.FontSize(8).FontFamily("Helvetica"));
    }

    /// <summary>The short notice Copy C points to, with the full text left to the IRS page.</summary>
    private static void NoticeToEmployee(IContainer container)
    {
        container.Column(col =>
        {
            col.Spacing(4);
            col.Item().Text("Notice to Employee").FontSize(11).SemiBold();
            col.Item().Text("Do you have to file? The Form 1040 instructions say whether you need to file a return. Even if you don't, "
                + "you may get back federal income tax withheld in box 2, or qualify for the earned income credit.");
            col.Item().Text("Earned income credit (EIC). If your income is under the year's limit you may be able to claim the EIC, "
                + "and any part of it that is more than the tax you owe is paid to you.");
            col.Item().Text("Wrong name, number or amount? Ask your employer for a corrected Form W-2c. Your name and social security "
                + "number should match your social security card.");

            col.Item().PaddingTop(4).Text("Instructions for Employee").FontSize(11).SemiBold();
            col.Item().Text("Box 1. Wages, tips and other pay taxed for federal income tax, after pre-tax deductions such as retirement "
                + "plan contributions.");
            col.Item().Text("Box 12. A and B are Social Security and Medicare tax on tips that your employer could not collect, which "
                + "you owe on your tax return. D is your elective deferrals to a 401(k) plan, S is your salary reductions to a SIMPLE "
                + "plan, TP is the total tips you reported, W is contributions to your health savings account, both your employer's "
                + "and your own pre-tax ones, and TT is qualified overtime compensation.");
            col.Item().Text("Box 13. If \"Retirement plan\" is checked, special limits may apply to how much of an IRA contribution "
                + "you can deduct.");
            col.Item().Text("The full notice and box instructions are on the official Form W-2 at www.irs.gov/FormW2.");
        });
    }

    private static void DrawCopy(IContainer container, Employer employer, UsW2 w2, Copy copy, string year)
    {
        var employee = w2.Employee;
        var (first, last, suffix) = SplitName(employee.Name);

        container.Column(col =>
        {
            col.Item().Border(Line).Column(form =>
            {
                form.Item().Row(top =>
                {
                    top.RelativeItem(3).BorderRight(Line).Column(c =>
                        Cell(c, "a  Employee's social security number", v => v.Item().Text(BoxA(employee)).FontSize(10).SemiBold()));
                    top.RelativeItem(2).BorderRight(Line).Padding(4).AlignMiddle().Text("OMB No. 1545-0008").FontSize(7);
                    top.RelativeItem(5).Padding(4).AlignMiddle().Text(copy.Notice ?? string.Empty).FontSize(6.5f);
                });

                form.Item().BorderTop(Line).Row(main =>
                {
                    main.RelativeItem().BorderRight(Line).Column(left =>
                    {
                        Cell(left, "b  Employer identification number (EIN)", v => v.Item().Text(employer.Ein).FontSize(9));
                        left.Item().BorderTop(Line).Column(c => Cell(c, "c  Employer's name, address, and ZIP code", v =>
                        {
                            v.Item().Text(employer.Name).FontSize(9).SemiBold();
                            foreach (var line in employer.Address)
                            {
                                v.Item().Text(line).FontSize(9);
                            }
                        }));
                        left.Item().BorderTop(Line).Column(c => Cell(c, "d  Control number", _ => { }));
                        left.Item().BorderTop(Line).Row(name =>
                        {
                            name.RelativeItem(4).BorderRight(Line).Column(c =>
                                Cell(c, "e  Employee's first name and initial", v => v.Item().Text(first).FontSize(9)));
                            name.RelativeItem(4).BorderRight(Line).Column(c =>
                                Cell(c, "Last name", v => v.Item().Text(last).FontSize(9)));
                            name.RelativeItem(1).Column(c => Cell(c, "Suff.", v => v.Item().Text(suffix).FontSize(9)));
                        });
                        left.Item().BorderTop(Line).Column(c => Cell(c, "f  Employee's address and ZIP code", v =>
                        {
                            foreach (var line in UsAddressLines(employee.Address))
                            {
                                v.Item().Text(line).FontSize(9);
                            }
                        }));
                    });

                    main.RelativeItem().Column(right =>
                    {
                        Pair(right, "1  Wages, tips, other compensation", w2.Box1, "2  Federal income tax withheld", w2.Box2, first: true);
                        Pair(right, "3  Social security wages", w2.Box3, "4  Social security tax withheld", w2.Box4);
                        Pair(right, "5  Medicare wages and tips", w2.Box5, "6  Medicare tax withheld", w2.Box6);
                        Pair(right, "7  Social security tips", w2.Box7, "8  Allocated tips", 0m);
                        Pair(right, "9", 0m, "10  Dependent care benefits", 0m, shadeLeft: true);

                        right.Item().BorderTop(Line).Row(row =>
                        {
                            row.RelativeItem().BorderRight(Line).Column(c => Cell(c, "11  Nonqualified plans", _ => { }));
                            row.RelativeItem().Column(c => Box12(c, "12a  See instructions for box 12", Box12Entry(w2, 0)));
                        });
                        right.Item().BorderTop(Line).Row(row =>
                        {
                            row.RelativeItem().BorderRight(Line).Column(c => Box13(c, w2));
                            row.RelativeItem().Column(c => Box12(c, "12b", Box12Entry(w2, 1)));
                        });
                        right.Item().BorderTop(Line).Row(row =>
                        {
                            row.RelativeItem().BorderRight(Line).Column(c => Cell(c, "14a  Other", v =>
                            {
                                foreach (var (label, amount) in w2.Box14)
                                {
                                    v.Item().Row(r =>
                                    {
                                        r.RelativeItem().Text(label).FontSize(8);
                                        r.AutoItem().Text(Amount(amount)).FontSize(8);
                                    });
                                }
                            }));
                            row.RelativeItem().Column(c => Box12(c, "12c", Box12Entry(w2, 2)));
                        });
                        right.Item().BorderTop(Line).Row(row =>
                        {
                            row.RelativeItem().BorderRight(Line).Column(c => Cell(c, "14b  Treasury Tipped Occupation Code(s)",
                                v => v.Item().Text(w2.TippedOccupationCode ?? string.Empty).FontSize(9)));
                            row.RelativeItem().Column(c => Box12(c, "12d", Box12Entry(w2, 3)));
                        });
                    });
                });

                form.Item().BorderTop(Line).Element(c => StateAndLocal(c, w2, employer.StateIds));
            });

            col.Item().PaddingTop(3).Row(footer =>
            {
                footer.AutoItem().AlignBottom().Text("Form").FontSize(7);
                footer.AutoItem().PaddingLeft(3).AlignBottom().Text("W-2").FontSize(16).Bold();
                footer.AutoItem().PaddingLeft(8).AlignBottom().Text("Wage and Tax Statement").FontSize(10).SemiBold();
                footer.RelativeItem().AlignCenter().AlignBottom().Text(year).FontSize(16).Bold();
                footer.AutoItem().AlignBottom().Text("Department of the Treasury, Internal Revenue Service").FontSize(7);
            });

            col.Item().PaddingTop(2).Text(t =>
            {
                t.Span(copy.Name).FontSize(9).Bold();
                t.Span($"  {copy.Purpose}").FontSize(8);
            });
        });
    }

    /// <summary>One line of boxes 15 to 20: a state, one of its localities, and whether the state's boxes 16 and 17 print on it.</summary>
    internal sealed record StateAndLocalRow(UsW2State? State, UsW2Local? Local, bool StateAmounts);

    /// <summary>The lines of boxes 15 to 20, each locality beside its own state, with a state's further localities on lines that repeat the state.</summary>
    internal static IReadOnlyList<StateAndLocalRow> StateAndLocalRows(UsW2 w2, IReadOnlyDictionary<string, string>? stateIds = null)
    {
        var rows = new List<StateAndLocalRow>();
        foreach (var state in w2.States)
        {
            var own = w2.Locals.Where(l => l.State == state.State).ToList();
            rows.Add(new StateAndLocalRow(state, own.FirstOrDefault(), true));
            rows.AddRange(own.Skip(1).Select(local => new StateAndLocalRow(state, local, false)));
        }

        // A locality can be taxed where the state is not, as Pennsylvania's EIT is for a New Jersey resident, so its line shows the state with boxes 16 and 17 blank.
        rows.AddRange(w2.Locals
            .Where(l => w2.States.All(s => s.State != l.State))
            .Select(local => new StateAndLocalRow(
                local.State.Length > 0 ? new UsW2State(local.State, stateIds?.GetValueOrDefault(local.State) ?? string.Empty, 0m, 0m) : null,
                local, false)));
        return rows;
    }

    private static void StateAndLocal(IContainer container, UsW2 w2, IReadOnlyDictionary<string, string> stateIds)
    {
        var lines = StateAndLocalRows(w2, stateIds);
        var rows = Math.Max(2, lines.Count);

        container.Table(table =>
        {
            table.ColumnsDefinition(c =>
            {
                c.RelativeColumn(0.6f);
                c.RelativeColumn(1.6f);
                c.RelativeColumn(1.2f);
                c.RelativeColumn(1.1f);
                c.RelativeColumn(1.2f);
                c.RelativeColumn(1.1f);
                c.RelativeColumn(1.3f);
            });

            string[] captions =
            [
                "15  State", "Employer's state ID number", "16  State wages, tips, etc.", "17  State income tax",
                "18  Local wages, tips, etc.", "19  Local income tax", "20  Locality name",
            ];
            for (var i = 0; i < captions.Length; i++)
            {
                IContainer cell = table.Cell();
                if (i < captions.Length - 1)
                {
                    cell = cell.BorderRight(Line);
                }

                cell.PaddingHorizontal(4).PaddingVertical(2).Text(captions[i]).FontSize(6.5f).FontColor(Colors.Grey.Darken2);
            }

            for (var r = 0; r < rows; r++)
            {
                var line = r < lines.Count ? lines[r] : null;
                var state = line?.State;
                var local = line?.Local;
                var amounts = line?.StateAmounts == true ? state : null;
                string[] values =
                [
                    state?.State ?? string.Empty,
                    state?.EmployerStateId ?? string.Empty,
                    amounts == null ? string.Empty : Amount(amounts.Wages),
                    amounts == null ? string.Empty : Amount(amounts.Tax),
                    local == null ? string.Empty : Amount(local.Wages),
                    local == null ? string.Empty : Amount(local.Tax),
                    local?.Name ?? string.Empty,
                ];

                for (var i = 0; i < values.Length; i++)
                {
                    var cell = table.Cell().BorderTop(Line);
                    if (i < values.Length - 1)
                    {
                        cell = cell.BorderRight(Line);
                    }

                    var text = cell.MinHeight(14).PaddingHorizontal(4).PaddingVertical(2);
                    var money = i is 2 or 3 or 4 or 5;
                    (money ? text.AlignRight() : text).Text(values[i]).FontSize(8.5f);
                }
            }
        });
    }

    private static void DrawW3(IContainer container, Employer employer, IReadOnlyList<UsW2> w2s, string year)
    {
        var totals = W3Totals(w2s);
        var states = w2s.SelectMany(w => w.States).ToList();
        var stateCodes = states.Select(s => s.State).Distinct(StringComparer.Ordinal).ToList();

        // Box c counts the forms sent, so a W-2 that box 12 runs onto a second form counts twice.
        var forms = w2s.Sum(w => Box12Sets(w).Count);

        // More than one state is shown as an X, with no state ID, as the W-3 instructions ask.
        var stateText = stateCodes.Count switch { 0 => string.Empty, 1 => stateCodes[0], _ => "X" };
        var stateId = stateCodes.Count == 1 ? states[0].EmployerStateId : string.Empty;

        container.Column(col =>
        {
            col.Spacing(8);

            col.Item().Border(Line).Column(form =>
            {
                form.Item().Row(top =>
                {
                    top.RelativeItem(3).BorderRight(Line).Column(c => Cell(c, "a  Control number", _ => { }));
                    top.RelativeItem(1).BorderRight(Line).AlignCenter().AlignMiddle().Text("33333").FontSize(12).Bold();
                    top.RelativeItem(4).Padding(4).AlignMiddle().Text("For Official Use Only: OMB No. 1545-0008").FontSize(7);
                });

                form.Item().BorderTop(Line).Row(kind =>
                {
                    kind.RelativeItem(6).BorderRight(Line).Column(c =>
                    {
                        Caption(c, "b  Kind of Payer (Check one)");
                        c.Item().PaddingHorizontal(4).PaddingBottom(3).Row(r =>
                        {
                            Tick(r.RelativeItem(), "941", !employer.FilesForm944);
                            Tick(r.RelativeItem(), "Military", false);
                            Tick(r.RelativeItem(), "943", false);
                            Tick(r.RelativeItem(), "944", employer.FilesForm944);
                            Tick(r.RelativeItem(), "CT-1", false);
                            Tick(r.RelativeItem(), "Hshld. emp.", false);
                            Tick(r.RelativeItem(), "Medicare govt. emp.", false);
                        });
                    });
                    kind.RelativeItem(5).BorderRight(Line).Column(c =>
                    {
                        Caption(c, "Kind of Employer (Check one)");
                        c.Item().PaddingHorizontal(4).PaddingBottom(3).Row(r =>
                        {
                            Tick(r.RelativeItem(), "None apply", employer.Kind == UsKindOfEmployer.None);
                            Tick(r.RelativeItem(), "501c non-govt.", employer.Kind == UsKindOfEmployer.TaxExempt);
                            Tick(r.RelativeItem(), "State/local non-501c", employer.Kind == UsKindOfEmployer.StateOrLocalGovernment);
                            Tick(r.RelativeItem(), "State/local 501c", employer.Kind == UsKindOfEmployer.TaxExemptStateOrLocalGovernment);
                            Tick(r.RelativeItem(), "Federal govt.", employer.Kind == UsKindOfEmployer.FederalGovernment);
                        });
                    });
                    kind.RelativeItem(1).Column(c =>
                    {
                        Caption(c, "Third-party sick pay");
                        c.Item().PaddingBottom(3).Element(e => Tick(e, "(Check if applicable)", false));
                    });
                });

                form.Item().BorderTop(Line).Row(main =>
                {
                    main.RelativeItem().BorderRight(Line).Column(left =>
                    {
                        left.Item().Row(r =>
                        {
                            r.RelativeItem().BorderRight(Line).Column(c => Cell(c, "c  Total number of Forms W-2",
                                v => v.Item().Text(forms.ToString(CultureInfo.InvariantCulture)).FontSize(9)));
                            r.RelativeItem().Column(c => Cell(c, "d  Establishment number", _ => { }));
                        });
                        left.Item().BorderTop(Line).Column(c =>
                            Cell(c, "e  Employer identification number (EIN)", v => v.Item().Text(employer.Ein).FontSize(9)));
                        left.Item().BorderTop(Line).Column(c =>
                            Cell(c, "f  Employer's name", v => v.Item().Text(employer.Name).FontSize(9).SemiBold()));
                        left.Item().BorderTop(Line).Column(c => Cell(c, "g  Employer's address and ZIP code", v =>
                        {
                            foreach (var line in employer.Address)
                            {
                                v.Item().Text(line).FontSize(9);
                            }
                        }));
                        left.Item().BorderTop(Line).Column(c => Cell(c, "h  Other EIN used this year", _ => { }));
                        left.Item().BorderTop(Line).Row(r =>
                        {
                            r.RelativeItem(1).BorderRight(Line).Column(c => Cell(c, "15  State", v => v.Item().Text(stateText).FontSize(9)));
                            r.RelativeItem(3).Column(c => Cell(c, "Employer's state ID number", v => v.Item().Text(stateId).FontSize(9)));
                        });
                    });

                    main.RelativeItem().Column(right =>
                    {
                        Pair(right, "1  Wages, tips, other compensation", totals["1"], "2  Federal income tax withheld",
                            totals["2"], first: true);
                        Pair(right, "3  Social security wages", totals["3"], "4  Social security tax withheld", totals["4"]);
                        Pair(right, "5  Medicare wages and tips", totals["5"], "6  Medicare tax withheld", totals["6"]);
                        Pair(right, "7  Social security tips", totals["7"], "8  Allocated tips", 0m);
                        Pair(right, "9", 0m, "10  Dependent care benefits", 0m, shadeLeft: true);
                        Pair(right, "11  Nonqualified plans", 0m, "12a  Deferred compensation", totals["12a"]);
                        Pair(right, "13  For third-party sick pay use only", 0m, "12b", 0m);
                        right.Item().BorderTop(Line).Column(c => Cell(c, "14  Income tax withheld by payer of third-party sick pay", _ => { }));
                    });
                });

                form.Item().BorderTop(Line).Row(r =>
                {
                    r.RelativeItem().BorderRight(Line).Column(c => Cell(c, "16  State wages, tips, etc.", v => Money(v, totals["16"])));
                    r.RelativeItem().BorderRight(Line).Column(c => Cell(c, "17  State income tax", v => Money(v, totals["17"])));
                    r.RelativeItem().BorderRight(Line).Column(c => Cell(c, "18  Local wages, tips, etc.", v => Money(v, totals["18"])));
                    r.RelativeItem().Column(c => Cell(c, "19  Local income tax", v => Money(v, totals["19"])));
                });

                form.Item().BorderTop(Line).Row(r =>
                {
                    r.RelativeItem(2).BorderRight(Line).Column(c => Cell(c, "Employer's contact person", v => v.Item().Text(employer.Contact).FontSize(9)));
                    r.RelativeItem(2).BorderRight(Line).Column(c => Cell(c, "Employer's telephone number", v => v.Item().Text(employer.Phone).FontSize(9)));
                    r.RelativeItem(1).Column(c => Cell(c, "For Official Use Only", _ => { }));
                });

                form.Item().BorderTop(Line).Row(r =>
                {
                    r.RelativeItem(2).BorderRight(Line).Column(c => Cell(c, "Employer's fax number", _ => { }));
                    r.RelativeItem(2).BorderRight(Line).Column(c => Cell(c, "Employer's email address", v => v.Item().Text(employer.Email).FontSize(9)));
                    r.RelativeItem(1);
                });
            });

            col.Item().Text("Under penalties of perjury, I declare that I have examined this return and accompanying documents and, "
                            + "to the best of my knowledge and belief, they are true, correct, and complete.").FontSize(7);

            col.Item().PaddingTop(10).Row(sign =>
            {
                sign.RelativeItem(4).BorderBottom(Line).Text("Signature").FontSize(7);
                sign.ConstantItem(12);
                sign.RelativeItem(3).BorderBottom(Line).Text("Title").FontSize(7);
                sign.ConstantItem(12);
                sign.RelativeItem(2).BorderBottom(Line).Text("Date").FontSize(7);
            });

            col.Item().PaddingTop(4).Row(footer =>
            {
                footer.AutoItem().AlignBottom().Text("Form").FontSize(7);
                footer.AutoItem().PaddingLeft(3).AlignBottom().Text("W-3").FontSize(16).Bold();
                footer.AutoItem().PaddingLeft(8).AlignBottom().Text("Transmittal of Wage and Tax Statements").FontSize(10).SemiBold();
                footer.RelativeItem().AlignCenter().AlignBottom().Text(year).FontSize(16).Bold();
                footer.AutoItem().AlignBottom().Text("Department of the Treasury, Internal Revenue Service").FontSize(7);
            });

            col.Item().PaddingTop(6).Text("This W-3 is a summary for your records. The W-3 and Copy A of each W-2 are filed with "
                                          + "the Social Security Administration through Business Services Online.")
                .FontSize(8).FontColor(Colors.Grey.Darken2);
        });
    }

    /// <summary>A form box: a small caption on top and the value below it.</summary>
    private static void Cell(ColumnDescriptor col, string caption, Action<ColumnDescriptor> value) =>
        col.Item().PaddingHorizontal(4).PaddingVertical(2.5f).Column(c =>
        {
            c.Item().Text(caption).FontSize(6.5f).FontColor(Colors.Grey.Darken2);
            c.Item().MinHeight(11).Column(value);
        });

    private static void Caption(ColumnDescriptor col, string caption) =>
        col.Item().PaddingHorizontal(4).PaddingTop(2.5f).Text(caption).FontSize(6.5f).FontColor(Colors.Grey.Darken2);

    /// <summary>Two money boxes side by side, such as boxes 1 and 2.</summary>
    private static void Pair(ColumnDescriptor col, string leftCaption, decimal leftAmount, string rightCaption,
        decimal rightAmount, bool first = false, bool shadeLeft = false)
    {
        var item = first ? col.Item() : col.Item().BorderTop(Line);
        item.Row(row =>
        {
            var left = row.RelativeItem().BorderRight(Line);
            if (shadeLeft)
            {
                left = left.Background(Colors.Grey.Lighten3);
            }

            left.Column(c => Cell(c, leftCaption, v => Money(v, leftAmount)));
            row.RelativeItem().Column(c => Cell(c, rightCaption, v => Money(v, rightAmount)));
        });
    }

    private static void Money(ColumnDescriptor col, decimal amount) =>
        col.Item().AlignRight().Text(Amount(amount)).FontSize(9);

    /// <summary>A box 12 slot: its letter code beside the amount.</summary>
    private static void Box12(ColumnDescriptor col, string caption, (string Code, decimal Amount)? entry) =>
        col.Item().PaddingHorizontal(4).PaddingVertical(2.5f).Column(c =>
        {
            c.Item().Text(caption).FontSize(6.5f).FontColor(Colors.Grey.Darken2);
            c.Item().MinHeight(11).Row(r =>
            {
                r.ConstantItem(24).BorderRight(Line).Text(entry?.Code ?? string.Empty).FontSize(9).SemiBold();
                r.RelativeItem().AlignRight().Text(entry is { } e ? Amount(e.Amount) : string.Empty).FontSize(9);
            });
        });

    private static (string Code, decimal Amount)? Box12Entry(UsW2 w2, int index) =>
        index < w2.Box12.Count ? w2.Box12[index] : null;

    private static void Box13(ColumnDescriptor col, UsW2 w2) =>
        col.Item().PaddingHorizontal(4).PaddingVertical(2.5f).Row(row =>
        {
            row.AutoItem().PaddingRight(4).Text("13").FontSize(6.5f).FontColor(Colors.Grey.Darken2);
            Tick(row.RelativeItem(), "Statutory employee", w2.StatutoryEmployee);
            Tick(row.RelativeItem(), "Retirement plan", w2.RetirementPlan);
            Tick(row.RelativeItem(), "Third-party sick pay", false);
        });

    /// <summary>A labelled check box, ticked with an X.</summary>
    private static void Tick(IContainer container, string label, bool ticked) =>
        container.Column(c =>
        {
            // A fixed label height keeps the boxes in line when one label wraps and the next does not.
            c.Item().MinHeight(14).AlignBottom().Text(label).FontSize(5.5f).FontColor(Colors.Grey.Darken2).AlignCenter();
            c.Item().PaddingTop(2).AlignCenter().Width(8).Height(8).Border(Line)
                .AlignCenter().AlignMiddle().Text(ticked ? "X" : string.Empty).FontSize(6).Bold();
        });

    private static string Amount(decimal amount) => amount == 0m ? string.Empty : PayrollPdf.Money(amount);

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

        var ein = new string((company.Ein ?? string.Empty).Where(char.IsAsciiDigit).ToArray());

        return new Employer(
            company.Name,
            address,
            ein.Length == 9 ? $"{ein[..2]}-{ein[2..]}" : company.Ein ?? string.Empty,
            company.PayrollContactName ?? string.Empty,
            company.PayrollContactPhone ?? company.Phone ?? string.Empty,
            company.PayrollContactEmail ?? company.Email ?? string.Empty,
            company.UsPayroll?.FilesForm944 == true,
            (company.UsPayroll?.States ?? [])
                .Where(s => s.State.Length > 0)
                .GroupBy(s => s.State, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First().WithholdingAccountNumber, StringComparer.OrdinalIgnoreCase),
            company.UsPayroll?.KindOfEmployer ?? UsKindOfEmployer.None);
    }

    /// <summary>Box a: the full number, because every W-2 copy shows it, or "Applied For" while the employee waits for one, as the General Instructions for Forms W-2 and W-3 have it.</summary>
    internal static string BoxA(Employee employee)
    {
        if (!Efw2Writer.IsValidSsn(employee.Us?.Ssn))
        {
            return "Applied For";
        }

        var digits = new string((employee.Us?.Ssn ?? string.Empty).Where(char.IsAsciiDigit).ToArray());
        return $"{digits[..3]}-{digits[3..5]}-{digits[5..]}";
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
