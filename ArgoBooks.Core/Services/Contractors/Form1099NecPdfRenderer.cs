using System.Globalization;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Contractors;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using static ArgoBooks.Core.Services.Payroll.PayrollPdf;

namespace ArgoBooks.Core.Services.Contractors;

/// <summary>Renders the recipient's 1099-NEC Copy B and a private sheet of figures for typing into IRIS.</summary>
public static class Form1099NecPdfRenderer
{
    private const float Line = 0.75f;

    /// <summary>One contractor's Copy B, laid out as a boxed form that follows IRS Publication 1179.</summary>
    public static byte[] RenderCopyB(Form1099NecReturn r, Form1099NecSlip slip)
    {
        ArgumentNullException.ThrowIfNull(r);
        ArgumentNullException.ThrowIfNull(slip);

        QuestPDF.Settings.License = LicenseType.Community;

        using var ms = new MemoryStream();
        var year = r.TaxYear.ToString(CultureInfo.InvariantCulture);

        Document.Create(container => container.Page(page =>
        {
            page.Size(PageSizes.Letter);
            page.Margin(36);
            page.DefaultTextStyle(t => t.FontSize(9).FontFamily("Helvetica"));

            page.Content().Column(col =>
            {
                col.Spacing(14);

                col.Item().Border(Line).Column(form =>
                {
                    form.Item().Row(top =>
                    {
                        top.RelativeItem(3).BorderRight(Line).Column(payer =>
                        {
                            Cell(payer, "PAYER'S name, street address, city or town, state or province, country, ZIP or foreign postal code, and telephone no.", c =>
                            {
                                c.Item().Text(r.PayerName).SemiBold();
                                foreach (var line in AddressLines(r.PayerAddress))
                                {
                                    c.Item().Text(line);
                                }
                                c.Item().Text(r.PayerPhone);
                            });
                        });

                        top.RelativeItem(2).Padding(5).Column(head =>
                        {
                            head.Item().AlignRight().Text(year).FontSize(20).SemiBold();
                            head.Item().AlignRight().Text("Form 1099-NEC").FontSize(12).SemiBold();
                            head.Item().AlignRight().Text("Nonemployee Compensation").FontSize(9);
                            head.Item().AlignRight().Text($"For calendar year {year}").FontSize(8);
                            head.Item().AlignRight().Text("OMB No. 1545-0116").FontSize(8);
                            head.Item().PaddingTop(6).AlignRight().Text("Copy B").FontSize(14).SemiBold();
                            head.Item().AlignRight().Text("For Recipient").FontSize(10).SemiBold();
                        });
                    });

                    form.Item().BorderTop(Line).Row(row =>
                    {
                        row.RelativeItem().BorderRight(Line).Column(c =>
                            Cell(c, "PAYER'S TIN", t => t.Item().Text(ContractorDetails.Format(r.PayerEin, ContractorKind.Business, unitedStates: true))));
                        row.RelativeItem().BorderRight(Line).Column(c =>
                            Cell(c, "RECIPIENT'S TIN", t => t.Item().Text(TruncatedTin(slip))));
                        row.RelativeItem().Column(c =>
                            Cell(c, "1a Nonemployee compensation", t => t.Item().Text(Money(slip.Compensation)).FontSize(11).SemiBold()));
                    });

                    form.Item().BorderTop(Line).Row(row =>
                    {
                        row.RelativeItem(2).BorderRight(Line).Column(c =>
                        {
                            Cell(c, "RECIPIENT'S name", t => t.Item().Text(RecipientName(slip)).SemiBold());
                            c.Item().BorderTop(Line).Column(a =>
                                Cell(a, "Street address (including apt. no.), city or town, state or province, country, and ZIP or foreign postal code", t =>
                                {
                                    foreach (var line in AddressLines(slip.Address))
                                    {
                                        t.Item().Text(line);
                                    }
                                }));
                            c.Item().BorderTop(Line).Row(acct =>
                            {
                                acct.RelativeItem(2).BorderRight(Line).Column(a =>
                                    Cell(a, "Account number (see instructions)", _ => { }));
                                acct.RelativeItem().Row(second =>
                                {
                                    second.AutoItem().Padding(5).Width(9).Height(9).Border(Line);
                                    second.RelativeItem().Padding(3).Text("2nd TIN not.").FontSize(7);
                                });
                            });
                        });

                        row.RelativeItem(2).Column(boxes =>
                        {
                            boxes.Item().Row(b =>
                            {
                                b.RelativeItem().BorderRight(Line).Column(c => Cell(c, "1b Cash tips", _ => { }));
                                b.RelativeItem().BorderRight(Line).Column(c => Cell(c, "1c TTOC", _ => { }));
                                b.RelativeItem().Column(c => Cell(c, "1d Overtime compensation", _ => { }));
                            });

                            boxes.Item().BorderTop(Line).Row(b =>
                            {
                                b.RelativeItem().BorderRight(Line).Column(c =>
                                    c.Item().Padding(5).Row(x =>
                                    {
                                        x.AutoItem().PaddingRight(4).Width(9).Height(9).Border(Line);
                                        x.RelativeItem().Text("2 Payer made direct sales totaling $5,000 or more of consumer products to recipient for resale").FontSize(7);
                                    }));
                                b.RelativeItem().Column(c => Cell(c, "3 Excess golden parachute payments", _ => { }));
                            });

                            boxes.Item().BorderTop(Line).Row(b =>
                            {
                                b.RelativeItem().BorderRight(Line).Column(c => Cell(c, "4 Federal income tax withheld", _ => { }, boldCaption: true));
                                b.RelativeItem().Column(c => Cell(c, "5 State tax withheld", _ => { }));
                            });

                            boxes.Item().BorderTop(Line).Row(b =>
                            {
                                b.RelativeItem().BorderRight(Line).Column(c => Cell(c, "6 State/Payer's state no.", _ => { }));
                                b.RelativeItem().Column(c => Cell(c, "7 State income", _ => { }));
                            });
                        });
                    });
                });

                col.Item().Text(
                        "This is important tax information and is being furnished to the IRS. If you are required to file a return, "
                        + "a negligence penalty or other sanction may be imposed on you if this income is taxable and the IRS "
                        + "determines that it has not been reported.")
                    .FontSize(8).SemiBold();

                col.Item().Text("For Privacy Act and Paperwork Reduction Act Notice, see the General Instructions for Certain Information Returns.")
                    .FontSize(7);

                col.Item().Column(ins =>
                {
                    ins.Spacing(4);
                    ins.Item().Text("Instructions for Recipient").FontSize(11).SemiBold();
                    ins.Item().Text("You received this form instead of Form W-2 because the payer did not consider you an employee and did not withhold income tax or social security and Medicare tax.").FontSize(8);
                    ins.Item().Text("Box 1a. Shows nonemployee compensation. If you are in a trade or business, report this amount on Schedule C or F (Form 1040) and figure self-employment tax on Schedule SE (Form 1040).").FontSize(8);
                    ins.Item().Text("Box 4. Shows backup withholding. Include this amount on your income tax return as tax withheld.").FontSize(8);
                    ins.Item().Text("The full instructions are on the official Form 1099-NEC at www.irs.gov/Form1099NEC.").FontSize(8);
                });
            });
        })).GeneratePdf(ms);

        return ms.ToArray();
    }

    /// <summary>The payer's private sheet: every figure IRIS asks for, with full tax numbers.</summary>
    public static byte[] RenderIrisSheet(Form1099NecReturn r)
    {
        ArgumentNullException.ThrowIfNull(r);

        QuestPDF.Settings.License = LicenseType.Community;

        using var ms = new MemoryStream();
        var year = r.TaxYear.ToString(CultureInfo.InvariantCulture);

        Document.Create(container => container.Page(page =>
        {
            page.Size(PageSizes.Letter);
            page.Margin(40);
            page.DefaultTextStyle(t => t.FontSize(10).FontFamily("Helvetica"));

            page.Header().Column(col =>
            {
                col.Item().Text($"1099-NEC figures for IRIS, {year}").FontSize(18).SemiBold().FontColor(Colors.Blue.Darken2);
                col.Item().Text("Keep this private: it shows each contractor's full tax number.")
                    .FontSize(9).FontColor(Colors.Red.Darken2);
                col.Item().PaddingVertical(8).LineHorizontal(1).LineColor(Colors.Grey.Lighten1);
            });

            page.Content().Column(col =>
            {
                col.Spacing(14);

                col.Item().Column(p =>
                {
                    p.Item().Text("PAYER").FontSize(9).SemiBold().FontColor(Colors.Grey.Darken2);
                    p.Item().PaddingTop(4).Text(r.PayerName).SemiBold();
                    p.Item().Text($"EIN: {ContractorDetails.Format(r.PayerEin, ContractorKind.Business, unitedStates: true)}");
                    foreach (var line in AddressLines(r.PayerAddress))
                    {
                        p.Item().Text(line);
                    }
                    p.Item().Text($"Phone: {r.PayerPhone}");
                });

                foreach (var slip in r.Slips)
                {
                    col.Item().ShowEntire().Column(s =>
                    {
                        var person = slip.Kind == ContractorKind.Person;
                        var address = slip.Address;

                        s.Item().LineHorizontal(0.5f).LineColor(Colors.Grey.Lighten1);
                        s.Item().PaddingTop(4).Text(slip.DisplayName).SemiBold();

                        Row(s, "TIN type", person ? "SSN" : "EIN");
                        Row(s, "TIN", string.IsNullOrWhiteSpace(slip.Tin) ? "not provided" : ContractorDetails.Format(slip.Tin, slip.Kind, unitedStates: true));

                        if (person)
                        {
                            Row(s, "First name", slip.GivenName);
                            Row(s, "Last name", slip.Surname);
                        }
                        else
                        {
                            Row(s, "Business name", slip.BusinessName);
                        }

                        Row(s, "Street", address.Street);
                        Row(s, "City", address.City);
                        Row(s, "State", address.State);
                        Row(s, "ZIP", address.ZipCode);
                        Row(s, "Country", address.Country);
                        Row(s, "Box 1a nonemployee compensation", Money(slip.Compensation), bold: true);
                    });
                }

                col.Item().Column(t =>
                {
                    t.Item().LineHorizontal(1).LineColor(Colors.Grey.Darken1);
                    Row(t, "Number of forms", r.Slips.Count.ToString(CultureInfo.InvariantCulture));
                    Row(t, "Box 1a total", Money(r.TotalCompensation), bold: true);
                });

                col.Item().Text("Paper filing needs the official red-ink Copy A from the IRS. This sheet is for typing the figures into IRIS.")
                    .FontSize(9).FontColor(Colors.Grey.Darken2);
            });
        })).GeneratePdf(ms);

        return ms.ToArray();
    }

    private static void Row(ColumnDescriptor col, string label, string value, bool bold = false) =>
        col.Item().PaddingTop(2).Row(row =>
        {
            row.ConstantItem(200).Text(label).FontSize(9).FontColor(Colors.Grey.Darken2);
            var text = row.RelativeItem().Text(value);
            if (bold)
            {
                text.SemiBold();
            }
        });

    /// <summary>A form box: a small caption on top and the value below it.</summary>
    private static void Cell(ColumnDescriptor col, string caption, Action<ColumnDescriptor> value, bool boldCaption = false)
    {
        col.Item().Padding(5).Column(c =>
        {
            var captionText = c.Item().Text(caption).FontSize(7);
            if (boldCaption)
            {
                captionText.Bold();
            }
            else
            {
                captionText.FontColor(Colors.Grey.Darken2);
            }

            c.Item().MinHeight(18).Column(value);
        });
    }

    private static string TruncatedTin(Form1099NecSlip slip) =>
        string.IsNullOrWhiteSpace(slip.Tin) ? string.Empty : ContractorDetails.Truncated(slip.Tin, slip.Kind);

    private static string RecipientName(Form1099NecSlip slip) => slip.Kind == ContractorKind.Person
        ? $"{slip.GivenName} {slip.Surname}".Trim()
        : slip.BusinessName;
}
