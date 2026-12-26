using ArgoBooks.Services;
using Xunit;

namespace ArgoBooks.Tests.Services;

/// <summary>
/// Tests for the LanguageService class.
/// </summary>
public class LanguageServiceTests
{
    #region GetStringKey Tests

    [Theory]
    [InlineData("Hello World", "str_helloworld")]
    [InlineData("Test", "str_test")]
    [InlineData("", "")]
    public void GetStringKey_GeneratesExpectedKey(string input, string expected)
    {
        var result = LanguageService.GetStringKey(input);

        Assert.Equal(expected, result);
    }

    [Fact]
    public void GetStringKey_LongInput_TruncatesKeyTo50CharsOrLess()
    {
        var longInput = new string('a', 100);

        var result = LanguageService.GetStringKey(longInput);

        // Result is "str_" + up to 50 chars = max 54 chars total
        Assert.True(result.Length <= 54);
    }

    [Fact]
    public void GetStringKey_RemovesSpecialCharacters()
    {
        var result = LanguageService.GetStringKey("Hello! @World#");

        Assert.DoesNotContain("!", result);
        Assert.DoesNotContain("@", result);
        Assert.DoesNotContain("#", result);
    }

    #endregion

    #region Translate Tests

    [Fact]
    public void Translate_EnglishText_ReturnsSameForEnglish()
    {
        // When language is English, translations should return the key/original
        var result = LanguageService.Instance.Translate("Hello");

        Assert.NotNull(result);
    }

    [Fact]
    public void Translate_English_ReturnsCallersOwnSpelling()
    {
        Assert.Equal("Continue →", LanguageService.Instance.Translate("Continue →"));
        Assert.Equal("INVOICE #", LanguageService.Instance.Translate("INVOICE #"));
    }

    [Theory]
    [InlineData("Exporter", "Export", "Export...", "fr", "Exporter...")]
    [InlineData("Exporter...", "Export...", "Export", "fr", "Exporter")]
    [InlineData("Facture #", "Invoice #", "INVOICE #", "fr", "FACTURE #")]
    [InlineData("Continuer", "Continue", "Continue →", "fr", "Continuer →")]
    [InlineData("Annuler l’importation", "Cancel import", "Cancel Import?", "fr", "Annuler l’importation?")]
    [InlineData("Aucune catégorie", "No category", "(No category)", "fr", "(Aucune catégorie)")]
    [InlineData("Approuvé", "Approved", "approved", "fr", "approuvé")]
    [InlineData("Genehmigt", "Approved", "approved", "de", "Genehmigt")]
    [InlineData("Taux", "Rate", "Rate %", "fr", "Taux %")]
    public void MatchVariant_KeepsTheCallersMarksAndCapitals(string translation, string english, string text, string iso, string expected)
    {
        Assert.Equal(expected, LanguageService.MatchVariant(translation, english, text, iso));
    }

    [Fact]
    public void MatchVariant_DifferentWordsSharingACutKey_StaysInEnglish()
    {
        var english = "This year's tax is less than the total of uncollected tips, so it is left off for now.";
        var text = "This year's tax is less than the total of uncollected tips, so the quarter is corrected.";

        Assert.Equal(text, LanguageService.MatchVariant("Une autre phrase.", english, text, "fr"));
    }

    #endregion

    #region CurrentLanguage Tests

    [Fact]
    public void CurrentLanguage_DefaultIsEnglish()
    {
        Assert.Equal("English", LanguageService.Instance.CurrentLanguage);
    }

    #endregion
}
