using ArgoBooks.Core.Services.Payroll.Us;
using Xunit;

namespace ArgoBooks.Tests.Services;

public class UsPayrollSampleTests
{
    [Fact]
    public void TexasHasNoStateForm()
    {
        Assert.False(UsStateForms.For("TX").HasIncomeTax);
    }
}
