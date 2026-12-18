using ArgoBooks.Core.Models.Payroll.Us;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Us;

public class UsStateFormTests
{
    private static UsStateForm Form(string value) => new() { Fields = { ["field"] = value } };

    [Theory]
    [InlineData("1.5", 1.5)]
    [InlineData(" 2.25 ", 2.25)]
    [InlineData("-2", -2)]
    [InlineData("1,5", 0)]
    [InlineData("1,000", 0)]
    [InlineData("1e3", 0)]
    [InlineData("", 0)]
    [InlineData("abc", 0)]
    public void NumberReadsOnlyAnInvariantDecimal(string value, double expected)
    {
        Assert.Equal((decimal)expected, Form(value).Number("field"));
    }

    [Fact]
    public void AMissingFieldReadsAsZeroFalseOrTheFallback()
    {
        var form = new UsStateForm();

        Assert.Equal(0m, form.Number("field"));
        Assert.False(form.Toggle("field"));
        Assert.Equal("single", form.Choice("field", "single"));
    }

    [Fact]
    public void ChoiceTrimsTheKeyAndABlankChoiceTakesTheFallback()
    {
        Assert.Equal("married", Form(" married ").Choice("field", "single"));
        Assert.Equal("single", Form("  ").Choice("field", "single"));
    }

    [Theory]
    [InlineData("true", true)]
    [InlineData("True", true)]
    [InlineData("false", false)]
    [InlineData("yes", false)]
    public void ToggleIsOnOnlyForTrue(string value, bool expected)
    {
        Assert.Equal(expected, Form(value).Toggle("field"));
    }
}
