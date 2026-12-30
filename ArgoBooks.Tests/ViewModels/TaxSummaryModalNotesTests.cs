using ArgoBooks.Core.Enums;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

public class TaxSummaryModalNotesTests
{
    [Theory]
    [InlineData(OtherTaxReturn.CanadianCorporation, "(T2)")]
    [InlineData(OtherTaxReturn.CanadianCoOperative, "(T2)")]
    [InlineData(OtherTaxReturn.CanadianNonProfit, "T1044")]
    [InlineData(OtherTaxReturn.UsPartnership, "Form 1065")]
    [InlineData(OtherTaxReturn.UsSCorporation, "Form 1120-S")]
    [InlineData(OtherTaxReturn.UsCCorporation, "Form 1120,")]
    [InlineData(OtherTaxReturn.UsNonProfit, "Form 990")]
    [InlineData(OtherTaxReturn.IndiaFirm, "ITR-5")]
    [InlineData(OtherTaxReturn.IndiaCompany, "ITR-6")]
    [InlineData(OtherTaxReturn.IndiaNonProfit, "ITR-7")]
    public void OtherReturn_NamesItsReturnAndTheIncomeStatement(OtherTaxReturn other, string returnName)
    {
        string note = TaxSummaryModalViewModel.OtherReturnNote(other);

        Assert.Contains(returnName, note);
        Assert.Contains("Income Statement", note);
    }

    [Fact]
    public void FormNote_OnlyForPartnersAndLlcs()
    {
        Assert.Contains("their own T2125", TaxSummaryModalViewModel.FormNoteFor(TaxForm.T2125, "Partnership"));
        Assert.Contains("Form 1065", TaxSummaryModalViewModel.FormNoteFor(TaxForm.ScheduleC, "LLC"));
        Assert.Null(TaxSummaryModalViewModel.FormNoteFor(TaxForm.T2125, "Sole Proprietorship"));
        Assert.Null(TaxSummaryModalViewModel.FormNoteFor(TaxForm.ScheduleC, null));
        Assert.Null(TaxSummaryModalViewModel.FormNoteFor(TaxForm.ScheduleC, "Partnership"));
    }
}
