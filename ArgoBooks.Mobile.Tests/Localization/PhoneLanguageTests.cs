using System.Globalization;
using ArgoBooks.Mobile.Tests.UI;
using ArgoBooks.Mobile.UI.Formatting;
using ArgoBooks.Mobile.UI.Localization;
using ArgoBooks.Shared.Localization;
using ArgoBooks.Shared.Mobile.V2;
using ArgoBooks.Shared.Sync.V2;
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

    [Theory]
    [InlineData("fa")]
    [InlineData("th")]
    public void DatesKeepTheWesternCalendarInEveryLanguage(string isoCode)
    {
        try
        {
            PhoneLanguage.Use(isoCode);
            Assert.IsType<GregorianCalendar>(PhoneLanguage.Culture.DateTimeFormat.Calendar);
            Assert.Contains("2026", DateText.Month(new DateOnly(2026, 12, 21)));
            Assert.Equal(PhoneLanguage.Culture.DateTimeFormat.GetMonthName(12), DateText.Month(new DateOnly(2026, 12, 21)).Replace("2026", string.Empty).Trim());
        }
        finally
        {
            PhoneLanguage.Use("en");
        }
    }

    [Fact]
    public void UsualPaymentMethodsAreTranslatedWhenTheBooksNameNone()
    {
        try
        {
            PhoneLanguage.Use("fr");
            Assert.Equal("Virement bancaire", ArgoBooks.Mobile.UI.Features.Transactions.TransactionEntries.LabelFor(new Dictionary<string, string>(), "BankTransfer"));
        }
        finally
        {
            PhoneLanguage.Use("en");
        }
    }

    [Fact]
    public void PersianWordsKeepTheirHalvesInOrder()
    {
        try
        {
            PhoneLanguage.Use("fa");
            Assert.Equal("\u0627\u0631\u0633\u0627\u0644 \u0634\u062f\u0647", "Sent".Translate());
        }
        finally
        {
            PhoneLanguage.Use("en");
        }
    }

    [Fact]
    public void PendingStatusWordsFollowTheLanguage()
    {
        var item = new PendingItem { Id = "op-1", CompanyUid = "co-1", Kind = PhoneOpKinds.ExpenseAdd, State = PendingState.Booked };
        try
        {
            SharedText.Translator = PhoneLanguage.Translate;
            PhoneLanguage.Use("fr");
            Assert.Equal("Ajouté à vos comptes", item.StatusLabel);
        }
        finally
        {
            PhoneLanguage.Use("en");
            SharedText.Translator = text => text;
        }
        Assert.Equal("Added to your books", item.StatusLabel);
    }

    [Fact]
    public void WagesArriveInThePhonesLanguage()
    {
        var json = "{\"id\":\"EXP-1\",\"kind\":\"Expense\",\"date\":\"2026-12-18\",\"description\":\"Wages\",\"isWages\":true}"u8.ToArray();
        try
        {
            SharedText.Translator = text => text == "Wages" ? "Salaires" : text;
            Assert.Equal("Salaires", ArgoBooks.Shared.Sync.SyncJson.Deserialize<SnapTransaction>(json).Description);
        }
        finally
        {
            SharedText.Translator = text => text;
        }
    }
}
