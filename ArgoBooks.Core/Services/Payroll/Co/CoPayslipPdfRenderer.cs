using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.Colombian;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Co;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace ArgoBooks.Core.Services.Payroll.Co;

/// <summary>Renders a Colombian comprobante de nómina to a PDF on letter paper, in Spanish: what was earned, what came off, the net pay, and what the employer paid and set aside.</summary>
public static class CoPayslipPdfRenderer
{
    private static readonly NumberFormatInfo Spanish = new() { NumberGroupSeparator = ".", NumberDecimalSeparator = "," };

    public static readonly string[] Months = ["enero", "febrero", "marzo", "abril", "mayo", "junio", "julio", "agosto", "septiembre", "octubre", "noviembre", "diciembre"];

    private sealed record Row(string Concept, string Quantity, decimal Amount);

    /// <summary>One employee's comprobante for the run, which is what gets handed to them.</summary>
    public static byte[] Render(CompanyData data, PayRun run, PayRunLine line)
    {
        QuestPdfSetup.Apply();
        Employee? employee = data.Employees.FirstOrDefault(e => e.Id == line.EmployeeId);
        CoPayLine co = line.Co ?? new CoPayLine();
        using var ms = new MemoryStream();
        Document.Create(container => container.Page(page => Compose(page, data, run, line, employee, co))).GeneratePdf(ms);
        return ms.ToArray();
    }

    private static void Compose(PageDescriptor page, CompanyData data, PayRun run, PayRunLine line, Employee? employee, CoPayLine co)
    {
        var company = data.Settings.Company;
        var dian = data.Settings.EInvoicing?.Colombia;
        var setup = company.CoPayroll ?? new CoPayrollSetup();
        CoPayrollRates rates = CoPayrollRates.Of(run);
        CoEmployee? person = employee?.Co;
        CoNominaDocument? nomina = data.CoPayrollFilings?.Documents
            .Where(d => d.EmployeeId == line.EmployeeId && d.Month.Year == run.PeriodStart.Year && d.Month.Month == run.PeriodStart.Month
                        && d.Status == CoNominaStatus.Accepted)
            .MaxBy(d => d.IssuedAt);

        page.Size(PageSizes.Letter);
        page.Margin(40);
        page.DefaultTextStyle(t => t.FontSize(10).FontFamily("Helvetica"));

        page.Header().Column(col =>
        {
            col.Item().Row(row =>
            {
                row.RelativeItem().Column(left =>
                {
                    left.Item().Text(dian?.LegalName ?? company.Name).FontSize(16).SemiBold();
                    left.Item().Text("NIT " + DianIds.Format(dian?.Nit));
                    left.Item().Text($"{company.Address}, {company.City}");
                });
                row.ConstantItem(220).AlignRight().Column(right =>
                {
                    right.Item().AlignRight().Text("COMPROBANTE DE NÓMINA").FontSize(16).SemiBold().FontColor(Colors.Blue.Darken2);
                    right.Item().AlignRight().Text(Month(run.PeriodStart)).FontSize(12).FontColor(Colors.Grey.Darken2);
                });
            });
            col.Item().PaddingVertical(10).LineHorizontal(1).LineColor(Colors.Grey.Lighten1);
        });

        page.Content().PaddingVertical(6).Column(col =>
        {
            col.Spacing(14);
            col.Item().Table(table =>
            {
                table.ColumnsDefinition(c =>
                {
                    c.ConstantColumn(110);
                    c.RelativeColumn();
                    c.ConstantColumn(110);
                    c.RelativeColumn();
                });
                void Field(string label, string value, bool bold = false)
                {
                    table.Cell().PaddingVertical(2).Text(label).FontColor(Colors.Grey.Darken1);
                    var text = table.Cell().PaddingVertical(2).Text(value);
                    if (bold)
                        text.SemiBold();
                }

                Field("Empleado", line.EmployeeName, bold: true);
                Field(CoEmployee.DocumentName(person?.DocumentType), DianIds.FormatId(person?.DocumentNumber));
                Field("Cargo", person?.JobTitle ?? string.Empty);
                Field("Salario básico", Money(person?.MonthlySalary ?? 0m));
                Field("Periodo", $"{Date(run.PeriodStart)} al {Date(run.PeriodEnd)}");
                Field("Días liquidados", co.Days.ToString(CultureInfo.InvariantCulture));
                Field("Fecha de pago", Date(run.PayDate));
                Field("Pagado por", person is { AccountNumber.Length: > 4 }
                    ? $"Transferencia, {person.Bank} {person.AccountType.ToLowerInvariant()} ****{person.AccountNumber[^4..]}"
                    : "Transferencia");
                Field("EPS", person?.Eps ?? string.Empty);
                Field("Fondo de pensiones", person?.PensionFund ?? string.Empty);
                Field("ARL", $"{setup.Arl}, clase {Roman(person?.RiskClass ?? 1)}");
                Field("Fondo de cesantías", person?.CesantiasFund ?? string.Empty);
            });

            var earned = new List<Row> { new($"Sueldo básico", $"{co.Days} días", co.Salary) };
            if (co.NightPay != 0)
                earned.Add(new("Recargo nocturno (35 %)", Hours(co.NightHours), co.NightPay));
            if (co.HolidayPay != 0)
                earned.Add(new($"Recargo dominical y festivo ({Percent(rates.HolidaySurcharge(run.PayDate))})", Hours(co.HolidayHours), co.HolidayPay));
            if (co.OvertimePay != 0)
                earned.Add(new("Horas extra diurnas (125 %)", Hours(co.OvertimeHours), co.OvertimePay));
            if (co.TransportAllowance != 0)
                earned.Add(new("Auxilio de transporte", $"{co.Days} días", co.TransportAllowance));
            if (co.NonSalaryPay != 0)
                earned.Add(new($"{co.NonSalaryName ?? "Pago"} (no salarial)", string.Empty, co.NonSalaryPay));
            if (co.CesantiasInterestPaid != 0)
            {
                (decimal cesantias, int days) = employee == null ? (0m, 0) : CoPayrollService.CesantiasFor(data, employee, run.PayDate.Year - 1);
                earned.Add(new($"Intereses sobre cesantías {run.PayDate.Year - 1} (12 % de {Money(cesantias)})", $"{days} días", co.CesantiasInterestPaid));
            }
            if (co.PrimaPaid != 0)
                earned.Add(new("Prima de servicios", string.Empty, co.PrimaPaid));

            var deducted = new List<Row>
            {
                new($"Salud ({Percent(co.HealthRate)})", string.Empty, co.Health),
                new("Pensión (4 %)", string.Empty, co.Pension),
            };
            if (co.Solidarity != 0)
                deducted.Add(new("Fondo de solidaridad pensional", string.Empty, co.Solidarity));
            if (co.Withholding != 0)
                deducted.Add(new("Retención en la fuente", string.Empty, co.Withholding));

            col.Item().Column(rows =>
            {
                Section(rows, "DEVENGADOS");
                foreach (Row row in earned)
                    Line(rows, row);
                Total(rows, "Total devengado", co.Earned);
                Section(rows, "DEDUCCIONES");
                foreach (Row row in deducted)
                    Line(rows, row);
                Total(rows, "Total deducciones", co.Deductions);
            });

            col.Item().Background(Colors.Grey.Lighten4).Padding(12).Row(r =>
            {
                r.RelativeItem().AlignMiddle().Text("NETO A PAGAR").FontSize(12).SemiBold();
                r.ConstantItem(180).AlignRight().Text(Money(co.Net)).FontSize(14).SemiBold();
            });

            col.Item().Column(employer =>
            {
                employer.Item().LineHorizontal(1).LineColor(Colors.Grey.Lighten2);
                employer.Item().PaddingTop(4).Text("APORTES DEL EMPLEADOR").SemiBold();
                var parts = new List<string>
                {
                    $"Salud {Money(co.EmployerHealth - co.HealthRounding)}",
                    $"Pensión {Money(co.EmployerPension - co.PensionRounding)}",
                    $"ARL {Money(co.Arl)}",
                    $"Caja de compensación {Money(co.Caja)}",
                };
                if (co.Icbf != 0)
                    parts.Add($"ICBF {Money(co.Icbf)}");
                if (co.Sena != 0)
                    parts.Add($"SENA {Money(co.Sena)}");
                if (co.HealthRounding + co.PensionRounding != 0)
                    parts.Add($"Ajuste al centenar (PILA) {Money(co.HealthRounding + co.PensionRounding)}");
                employer.Item().PaddingTop(4).Text(string.Join(" · ", parts)).FontColor(Colors.Grey.Darken2);
                employer.Item().PaddingTop(2).Text($"Ingreso base de cotización {Money(co.Ibc)}").FontColor(Colors.Grey.Darken2);
                if (setup.Exempt1141 && co.Ibc <= 3m * rates.MinimumWage)
                    employer.Item().PaddingTop(2).Text("Exonerado de salud, SENA e ICBF (artículo 114-1 del Estatuto Tributario).").FontSize(9).FontColor(Colors.Grey.Darken1);
            });

            col.Item().Column(saved =>
            {
                saved.Item().LineHorizontal(1).LineColor(Colors.Grey.Lighten2);
                saved.Item().PaddingTop(4).Text("PRESTACIONES SOCIALES DEL MES").SemiBold();
                saved.Item().PaddingTop(4).Text(string.Join(" · ",
                    $"Prima {Money(co.PrimaProvision)}",
                    $"Cesantías {Money(co.CesantiasProvision)}",
                    $"Intereses sobre cesantías {Money(co.InterestProvision)}",
                    $"Vacaciones {Money(co.VacationProvision)}")).FontColor(Colors.Grey.Darken2);
                saved.Item().PaddingTop(2).Text("La empresa las apropia cada mes y las paga en las fechas que fija la ley.").FontSize(9).FontColor(Colors.Grey.Darken1);
            });

            if (nomina != null)
            {
                col.Item().Column(ne =>
                {
                    ne.Item().LineHorizontal(1).LineColor(Colors.Grey.Lighten2);
                    ne.Item().PaddingTop(4).Text($"NÓMINA ELECTRÓNICA {nomina.Number}").SemiBold();
                    ne.Item().PaddingTop(4).Text("CUNE " + nomina.Cune).FontSize(8).FontColor(Colors.Grey.Darken2);
                    if (nomina.AcceptedAt is { } accepted)
                        ne.Item().PaddingTop(2).Text($"Validada por la DIAN el {Date(accepted.DateTime)}").FontSize(9).FontColor(Colors.Grey.Darken1);
                });
            }
        });

        page.Footer().AlignCenter().Text($"Comprobante de pago de salario y prestaciones. Valores en pesos colombianos. Tarifas {run.PayDate.Year}.")
            .FontSize(8).FontColor(Colors.Grey.Darken1);
    }

    private static void Section(ColumnDescriptor rows, string title)
    {
        rows.Item().PaddingTop(6).LineHorizontal(1).LineColor(Colors.Grey.Lighten2);
        rows.Item().PaddingTop(4).Row(r =>
        {
            r.RelativeItem().Text(title).SemiBold();
            r.ConstantItem(90).AlignRight().Text("Cantidad").FontColor(Colors.Grey.Darken1);
            r.ConstantItem(120).AlignRight().Text("Valor").FontColor(Colors.Grey.Darken1);
        });
    }

    private static void Line(ColumnDescriptor rows, Row row) => rows.Item().PaddingTop(2).Row(r =>
    {
        r.RelativeItem().PaddingLeft(12).Text(row.Concept).FontColor(Colors.Grey.Darken3);
        r.ConstantItem(90).AlignRight().Text(row.Quantity).FontColor(Colors.Grey.Darken3);
        r.ConstantItem(120).AlignRight().Text(Money(row.Amount)).FontColor(Colors.Grey.Darken3);
    });

    private static void Total(ColumnDescriptor rows, string label, decimal amount) => rows.Item().PaddingTop(4).Row(r =>
    {
        r.RelativeItem().PaddingLeft(12).Text(label).SemiBold();
        r.ConstantItem(120).AlignRight().Text(Money(amount)).SemiBold();
    });

    public static string Money(decimal value) => "$ " + value.ToString("#,0", Spanish);

    private static string Hours(decimal hours) => hours.ToString("0.##", Spanish) + " h";

    private static string Percent(decimal rate) => (rate * 100m).ToString("0.##", Spanish) + " %";

    private static string Date(DateTime date) => date.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);

    private static string Month(DateTime date)
    {
        string name = Months[date.Month - 1];
        return char.ToUpperInvariant(name[0]) + name[1..] + " de " + date.Year.ToString(CultureInfo.InvariantCulture);
    }

    private static string Roman(int riskClass) => riskClass switch { 1 => "I", 2 => "II", 3 => "III", 4 => "IV", _ => "V" };
}
