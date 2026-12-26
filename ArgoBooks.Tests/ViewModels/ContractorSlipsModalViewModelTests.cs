using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>The contractor slips window's wording follows the tax year chosen in it.</summary>
public class ContractorSlipsModalViewModelTests : ModalViewModelTestBase
{
    [Theory]
    [InlineData(2025, "$600.00")]
    [InlineData(2026, "$2,000.00")]
    [InlineData(2027, "$2,100.00")]
    public void TheUsHeading_NamesTheChosenYearsThreshold(int year, string threshold)
    {
        var vm = new ContractorSlipsModalViewModel { SelectedYear = year };

        Assert.Contains($"paid {threshold} or more", vm.UsHeading);
    }
}
