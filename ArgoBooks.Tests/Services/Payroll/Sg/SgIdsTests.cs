using ArgoBooks.Core.Models.Payroll.Sg;
using ArgoBooks.Core.Services.Payroll.Sg;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Sg;

/// <summary>NRIC and FIN shapes and check letters, UEN, CPF Submission Number and postal code shapes, and masking, as design 3.1, P4 and 10.1 give them.</summary>
public class SgIdsTests
{
    [Theory]
    [InlineData("S1234567D", SgIdType.Nric)]
    [InlineData("T1234567J", SgIdType.Nric)]
    [InlineData("F1234567N", SgIdType.Fin)]
    [InlineData("G1234567X", SgIdType.Fin)]
    public void Check_letter_matches_for_S_T_F_and_G(string id, SgIdType type)
    {
        Assert.Equal(new SgIdCheck(type, true, true), SgIds.Check(id));
    }

    [Fact]
    public void Wrong_check_letter_is_caught()
    {
        Assert.Equal(new SgIdCheck(SgIdType.Nric, true, false), SgIds.Check("S1234567A"));
    }

    [Fact]
    public void M_fin_is_checked_for_shape_only()
    {
        Assert.Equal(new SgIdCheck(SgIdType.Fin, true, null), SgIds.Check("M1234567K"));
    }

    // The sample company's staff in design 3.1.
    [Theory]
    [InlineData("S7812345A", SgIdType.Nric)]
    [InlineData("S8023456B", SgIdType.Nric)]
    [InlineData("S8834567C", SgIdType.Nric)]
    [InlineData("S6612345F", SgIdType.Nric)]
    [InlineData("T0512345Z", SgIdType.Nric)]
    [InlineData("T0412345F", SgIdType.Nric)]
    [InlineData("G5123456T", SgIdType.Fin)]
    public void Sample_company_ids_are_valid(string id, SgIdType type)
    {
        Assert.Equal(new SgIdCheck(type, true, true), SgIds.Check(id));
    }

    [Theory]
    [InlineData("S123456D", SgIdType.Nric)]
    [InlineData("T12345678", SgIdType.Nric)]
    [InlineData("S1234567", SgIdType.Nric)]
    [InlineData("F1234567", SgIdType.Fin)]
    [InlineData("G12345A7X", SgIdType.Fin)]
    public void A_wrong_shape_keeps_its_type_so_the_window_can_say_what_it_should_look_like(string id, SgIdType type)
    {
        Assert.Equal(new SgIdCheck(type, false, null), SgIds.Check(id));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("X1234567D")]
    [InlineData("12345")]
    public void Not_an_nric_or_fin_has_no_type(string? id)
    {
        Assert.Equal(new SgIdCheck(null, false, null), SgIds.Check(id));
    }

    [Fact]
    public void Twelve_digits_is_a_malaysian_ic()
    {
        Assert.Equal(new SgIdCheck(SgIdType.MalaysianIc, true, null), SgIds.Check("950505145678"));
    }

    [Fact]
    public void Case_and_surrounding_spaces_do_not_matter()
    {
        Assert.Equal(new SgIdCheck(SgIdType.Nric, true, true), SgIds.Check(" s1234567d "));
        Assert.Equal("S1234567D", SgIds.Normalize(" s1234567d "));
    }

    [Theory]
    [InlineData("201912345K", true)]
    [InlineData("53312345D", true)]
    [InlineData("T16GB0003C", true)]
    [InlineData("20191234", false)]
    [InlineData("201912345", false)]
    [InlineData("2019123456K", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Uen_is_9_or_10_letters_and_digits_ending_in_a_letter(string? uen, bool valid)
    {
        Assert.Equal(valid, SgIds.IsUen(uen));
    }

    [Theory]
    [InlineData("201912345KPTE01", true)]
    [InlineData("234567891APTE01", true)]
    [InlineData("53312345DPTE01", true)]
    [InlineData("201912345K", false)]
    [InlineData("201912345KPTE1", false)]
    [InlineData("201912345KPT01", false)]
    [InlineData("20191234PTE01", false)]
    [InlineData(null, false)]
    public void Csn_is_a_uen_a_payment_type_and_two_digits(string? csn, bool valid)
    {
        Assert.Equal(valid, SgIds.IsCsn(csn));
    }

    [Theory]
    [InlineData("199463", true)]
    [InlineData("310123", true)]
    [InlineData("000000", false)]
    [InlineData("999999", false)]
    [InlineData("19946", false)]
    [InlineData("1994631", false)]
    [InlineData("19946A", false)]
    [InlineData(null, false)]
    public void Postal_code_is_6_digits_not_all_zeros_or_nines(string? code, bool valid)
    {
        Assert.Equal(valid, SgIds.IsPostalCode(code));
    }

    [Theory]
    [InlineData("S8834567C", "S****567C")]
    [InlineData("T0512345Z", "T****345Z")]
    [InlineData("G5123456T", "G****456T")]
    [InlineData("", "")]
    public void Mask_shows_the_last_three_digits_and_the_letter(string id, string masked)
    {
        Assert.Equal(masked, SgIds.Mask(id));
    }

    [Theory]
    [InlineData("S8834567C", true)]
    [InlineData("T0512345Z", true)]
    [InlineData("S1234567A", true)]
    [InlineData("G5123456T", false)]
    [InlineData("F1234567N", false)]
    [InlineData("M1234567K", false)]
    [InlineData("S123456D", false)]
    [InlineData(null, false)]
    public void Only_an_S_or_T_nric_has_a_cpf_account(string? id, bool hasAccount)
    {
        Assert.Equal(hasAccount, SgIds.HasCpfAccount(id));
    }
}
