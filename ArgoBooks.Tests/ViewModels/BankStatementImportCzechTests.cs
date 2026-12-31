using System.Reflection;
using ArgoBooks.Core.Models.BankMatching;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Services.Czech;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>The import's banner names the Czech bank, format and account a statement was read as, and the bank's names fill the supplier and customer boxes.</summary>
public class BankStatementImportCzechTests : ModalViewModelTestBase
{
    private static readonly MethodInfo PopulateRows =
        typeof(BankStatementImportModalViewModel).GetMethod("PopulateRows", BindingFlags.NonPublic | BindingFlags.Instance)!;

    [Theory]
    [InlineData(CzechStatementFormat.Camt053, "0800", "19-2000145399/0800", "Česká spořitelna statement (camt.053 XML), account 19-2000145399/0800")]
    [InlineData(CzechStatementFormat.FioCsv, "2010", "2001234588/2010", "Fio banka statement (CSV), account 2001234588/2010")]
    [InlineData(CzechStatementFormat.Gpc, "3030", "1234567805/3030", "Air Bank statement (ABO), account 1234567805/3030")]
    [InlineData(CzechStatementFormat.Gpc, "0300", "123456702/0300", "ČSOB statement (GPC), account 123456702/0300")]
    [InlineData(CzechStatementFormat.Gpc, null, "500005-2267180257", "Bank statement (GPC), account 500005-2267180257")]
    [InlineData(CzechStatementFormat.FioCsv, "2010", null, "Fio banka statement (CSV)")]
    public void TheBanner_NamesTheBankTheFormatAndTheAccount(CzechStatementFormat format, string? bank, string? account, string expected)
    {
        Assert.Equal(expected, BankStatementImportModalViewModel.Banner(new CzechStatement(format, bank, account, [])));
    }

    private static BankStatementLine Line(decimal amount, string description, string? counterpartyName) => new()
    {
        Id = Guid.NewGuid().ToString("N"),
        Date = new DateTime(2027, 11, 2),
        Amount = amount,
        Description = description,
        CounterpartyName = counterpartyName
    };

    [Fact]
    public void TheNameTheBankGivesTheOtherAccount_FillsTheSupplierOrCustomerBox()
    {
        Company.Customers.Add(new Customer { Id = "CUS-001", Name = "Kavárna U Mostu" });
        var vm = new BankStatementImportModalViewModel();

        PopulateRows.Invoke(vm, [new List<BankStatementLine>
        {
            Line(12_500m, "Taneční studio Rytmus z.s. Faktura 2027039", "Taneční studio Rytmus z.s."),
            Line(-3_450m, "Vinařství Horák", "Vinařství Horák"),
            Line(4_200m, "Kavárna U Mostu Faktura 2027040", "Kavárna U Mostu"),
            Line(-120m, "Platba kartou", null)
        }]);

        Assert.Equal("Taneční studio Rytmus z.s.", vm.Rows[0].NewCounterpartyName);
        Assert.Equal("Vinařství Horák", vm.Rows[1].NewCounterpartyName);
        Assert.Equal("CUS-001", vm.Rows[2].ResolvedCounterpartyId);
        Assert.False(vm.Rows[3].HasCounterparty);
    }
}
