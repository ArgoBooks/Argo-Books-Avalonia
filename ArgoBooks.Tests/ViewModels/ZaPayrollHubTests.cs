using ArgoBooks.Core.Data;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.DueDates;
using ArgoBooks.Core.Services.Payroll.Za;
using ArgoBooks.Tests.Services.Payroll.Za;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>The South African hub joins its windows to each other and opens the right one for each Due dates row, on the sample bakery.</summary>
[Collection("ModalViewModels")]
public class ZaPayrollHubTests : ModalViewModelTestBase
{
    private readonly CompanyData _bakery = ZaSampleYear.Build(new DateTime(2027, 1, 4));
    private readonly ZaPayrollHubViewModel _hub;

    public ZaPayrollHubTests()
    {
        App.SetCompanyManagerForTesting(CompanyManager.CreateForTesting(_bakery));
        _hub = new ZaPayrollHubViewModel();
    }

    private static DueDateRow Row(string id) => new(
        [new DueDateItem { Id = id, Date = new DateTime(2027, 1, 7), Kind = DueDateKind.Payroll, What = new DueText("Row"), For = new DueText("Row") }],
        new DateTime(2027, 1, 4));

    [Fact]
    public void TheFilingsWindowOpensTheEmp201UifAndEmp501Windows()
    {
        _hub.FilingsModal.OpenEmp201!(new DateTime(2026, 12, 1));
        _hub.FilingsModal.OpenUifDeclaration!(new DateTime(2026, 12, 1));
        _hub.FilingsModal.OpenEmp501!(2027, ZaEmp501.Annual);

        Assert.True(_hub.Emp201Modal.IsOpen);
        Assert.True(_hub.UifDeclarationModal.IsOpen);
        Assert.True(_hub.Emp501Modal.IsOpen);
        Assert.Equal(2027, _hub.Emp501Modal.TaxYear);
        Assert.Equal(ZaEmp501.Annual, _hub.Emp501Modal.Period);
    }

    [Fact]
    public void EachFilingsRowOpensTheWindowForItsKind()
    {
        _hub.OpenFiling(Row("payroll-za:emp201:2026-12:EXP-1"));
        Assert.True(_hub.Emp201Modal.IsOpen);

        _hub.OpenFiling(Row("payroll-za:uif:2026-12"));
        Assert.True(_hub.UifDeclarationModal.IsOpen);

        _hub.OpenFiling(Row("payroll-za:emp501:interim-2027"));
        Assert.Equal((2027, ZaEmp501.Interim), (_hub.Emp501Modal.TaxYear, _hub.Emp501Modal.Period));

        _hub.OpenFiling(Row("payroll-za:emp501:annual-2027"));
        Assert.Equal((2027, ZaEmp501.Annual), (_hub.Emp501Modal.TaxYear, _hub.Emp501Modal.Period));

        _hub.OpenFiling(Row("payroll-za:irp5:2027"));
        Assert.True(_hub.FilingsModal.IsReconciliationTab);
        Assert.Equal("2026/27", _hub.FilingsModal.TaxYear);

        _hub.OpenFiling(Row("payroll-za:coida:2026"));
        Assert.True(_hub.FilingsModal.IsCoidaTab);
        Assert.Equal("2025/26", _hub.FilingsModal.TaxYear);

        var ayesha = ZaSampleYear.Find(_bakery, "Ayesha");
        _hub.OpenFiling(Row("payroll-za:leaver:" + ayesha.Id));
        Assert.True(_hub.FinalPayModal.IsOpen);
        Assert.Same(ayesha, _hub.FinalPayModal.Employee);
    }

    [Fact]
    public void AFundRowNamesItsFundAndMonth()
    {
        Assert.Equal(("fund:fund-1", (DateTime?)new DateTime(2026, 12, 1)), ZaPayrollHubViewModel.PaymentOf("payroll-za:fund:fund-1:2026-12"));
        Assert.Equal(("fund:fund-1", (DateTime?)new DateTime(2026, 12, 1)), ZaPayrollHubViewModel.PaymentOf("payroll-za:fund:fund-1:2026-12:EXP-9"));
        Assert.Equal(((string?)null, (DateTime?)null), ZaPayrollHubViewModel.PaymentOf("payroll:pf:2026-12"));
    }
}
