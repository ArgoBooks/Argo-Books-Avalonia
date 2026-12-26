using System.Globalization;
using ArgoBooks.Mobile.Tests.UI;
using ArgoBooks.Mobile.UI.Formatting;
using ArgoBooks.Mobile.UI.Localization;
using Xunit;

namespace ArgoBooks.Mobile.Tests.Localization;

[Collection(PhoneUi.Name)]
[FreshPhoneUi]
public class PhoneLanguageTests
{
    [Fact]
    public void ShipsEnglishFirstAndTheDesktopLanguages()
    {
        Assert.Equal("en", PhoneLanguage.Available[0]);
        Assert.Contains("fr", PhoneLanguage.Available);
        Assert.Contains("zh-Hant", PhoneLanguage.Available);
    }

    [Fact]
    public void ReusesTheDesktopTranslationsAndKeepsEnglishForTheRest()
    {
        try
        {
            PhoneLanguage.Use("fr");
            Assert.Equal("Annuler", "Cancel".Translate());
            Assert.Equal("ce mois-ci", "this month".Translate());
            Assert.Equal("Nothing here yet {0}", "Nothing here yet {0}".Translate());
        }
        finally
        {
            PhoneLanguage.Use("en");
        }
    }

    [Theory]
    [InlineData("fr-CA", "fr")]
    [InlineData("zh-TW", "zh-Hant")]
    [InlineData("zh-CN", "zh-Hans")]
    [InlineData("nb-NO", "no")]
    [InlineData("pt-BR", "pt")]
    [InlineData("en-GB", "en")]
    public void FollowsThePhonesLanguage(string culture, string expected)
    {
        Assert.Equal(expected, PhoneLanguage.FromCulture(CultureInfo.GetCultureInfo(culture)));
    }

    [Fact]
    public void PluralsFillTheCountAndAnyMoreValues()
    {
        Assert.Equal("1 trip in 2026", StringExtensions.Plural(1, "1 trip in {1}", "{0} trips in {1}", "2026"));
        Assert.Equal("1,200 trips in 2026", StringExtensions.Plural(1200, "1 trip in {1}", "{0} trips in {1}", "2026"));
    }

    [Fact]
    public void DatesUseTheLanguagesMonthNames()
    {
        try
        {
            PhoneLanguage.Use("fr");
            Assert.Equal("décembre 2026", DateText.Month(new DateOnly(2026, 12, 21)));
        }
        finally
        {
            PhoneLanguage.Use("en");
        }
        Assert.Equal("December 2026", DateText.Month(new DateOnly(2026, 12, 21)));
    }
}
