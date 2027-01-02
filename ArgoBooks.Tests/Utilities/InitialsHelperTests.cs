using ArgoBooks.Helpers;
using Xunit;

namespace ArgoBooks.Tests.Utilities;

/// <summary>
/// Tests for the InitialsHelper class.
/// </summary>
public class InitialsHelperTests
{
    [Theory]
    [InlineData("John Doe", "JD")]
    [InlineData("John Michael Doe", "JD")]
    [InlineData("John", "JO")]
    [InlineData("J", "J")]
    [InlineData("john doe", "JD")]
    public void From_Name_ReturnsInitials(string name, string expected)
    {
        Assert.Equal(expected, InitialsHelper.From(name));
    }

    [Theory]
    [InlineData("Kampong Glam Bakehouse Pte. Ltd.", "KB")]
    [InlineData("Karoo Bakery (Pty) Ltd", "KB")]
    [InlineData("Acme Widgets, Inc.", "AW")]
    [InlineData("Northwind Traders LLC", "NT")]
    [InlineData("Müller Bau GmbH", "MB")]
    [InlineData("Société Générale S.A.", "SG")]
    [InlineData("Tata Consultancy Services Private Limited", "TS")]
    [InlineData("Pennine Foods PLC", "PF")]
    [InlineData("Acme Ltd", "AC")]
    [InlineData("Ltd Edition Records", "LR")]
    [InlineData("Pty Ltd", "PT")]
    [InlineData("Smith Sons & Co", "SS")]
    public void From_CompanyName_LeavesOutTheLegalFormAtTheEnd(string name, string expected)
    {
        Assert.Equal(expected, InitialsHelper.From(name));
    }

    [Theory]
    [InlineData("Smith & Co", "SC")]
    [InlineData("John & Mary Smith", "JS")]
    [InlineData("O'Brien Ltd", "OB")]
    [InlineData("123 Plumbing", "PL")]
    [InlineData("&", "&")]
    public void From_Name_TakesLettersOnly(string name, string expected)
    {
        Assert.Equal(expected, InitialsHelper.From(name));
    }

    [Theory]
    [InlineData("Mary", "Co", "MC")]
    [InlineData("Ana", "Sa", "AS")]
    [InlineData("Lena", "Ag", "LA")]
    public void From_PersonWhoseSurnameIsAlsoALegalForm_KeepsTheSurname(string firstName, string lastName, string expected)
    {
        Assert.Equal(expected, InitialsHelper.From(firstName, lastName));
    }
}
