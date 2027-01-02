using System.Text;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Services.Payroll;
using ArgoBooks.Core.Services.Payroll.Us;
using Xunit;
using static ArgoBooks.Tests.Services.Payroll.Us.Efw2TestCompany;

namespace ArgoBooks.Tests.Services.Payroll.Us;

public class W2cPdfRendererTests
{
    private static CompanyData Filed()
    {
        var data = Create();
        UsFormFigures.MarkFiled(data, UsFormKind.W2, Year, null, null, UsFormFigures.W2Lines(UsFormFigures.W2s(data, Year, Efw2TestCompany.Rates)));
        return data;
    }

    [Fact]
    public void OnlyTheChangedBoxesAreFilled()
    {
        var data = Filed();
        data.PayRuns.Add(Run("PR-002", new DateTime(Year, 12, 18),
            Line("EMP-001", "Casey R Jones", 500m,
                [Tax("federal", 500m, 40m), Tax("social-security", 500m, 31m, 31m), Tax("medicare", 500m, 7.25m, 7.25m), Tax("state:OH", 500m, 15m)],
                [])));

        var boxes = W2cPdfRenderer.ChangedBoxes(Assert.Single(UsFormFigures.W2Corrections(data, Year, Efw2TestCompany.Rates)));

        // The W-2c instructions fill only the boxes being corrected, so the unchanged code D stays off.
        Assert.Equal(["1", "2", "3", "4", "5", "6", "16 OH", "17 OH"], boxes.Select(b => b.Box).ToArray());
        Assert.Equal(1900m, boxes[0].Previous);
        Assert.Equal(2400m, boxes[0].Correct);
        Assert.Equal(29m, boxes[5].Previous);
        Assert.Equal(36.25m, boxes[5].Correct);
        Assert.Equal(72m, boxes[7].Correct);
    }

    [Fact]
    public void AZeroAmountIsWrittenAsDashZeroDash()
    {
        // General Instructions for Forms W-2 and W-3 (2026): if one of the amounts is zero, enter "-0-".
        Assert.Equal("-0-", W2cPdfRenderer.AmountText(0m));

        // Any other amount is written as on the W-2 itself.
        Assert.Equal(PayrollPdf.Money(1900m), W2cPdfRenderer.AmountText(1900m));
    }

    [Fact]
    public void RendersCopiesForAnEmployeeWhoseOnlyRunWasTakenOff()
    {
        var data = Filed();
        data.PayRuns[0].Lines.RemoveAll(l => l.EmployeeId == "EMP-002");

        var correction = Assert.Single(UsFormFigures.W2Corrections(data, Year, Efw2TestCompany.Rates));
        var box1 = W2cPdfRenderer.ChangedBoxes(correction).First(b => b.Box == "1");
        byte[] bytes = W2cPdfRenderer.Render(data, [correction]);

        Assert.Equal("EMP-002", correction.Correct.Employee.Id);
        Assert.Equal(2950.50m, box1.Previous);
        Assert.Equal(0m, box1.Correct);
        Assert.StartsWith("%PDF", Encoding.ASCII.GetString(bytes, 0, 4));

        string? path = Environment.GetEnvironmentVariable("US_W2C_SAMPLE_PATH");

        if (!string.IsNullOrEmpty(path))
        {
            File.WriteAllBytes(path, bytes);
        }
    }
}
