using QuestPDF.Infrastructure;

namespace ArgoBooks.Core.Services;

/// <summary>The QuestPDF settings every PDF the app makes is drawn with.</summary>
public static class QuestPdfSetup
{
    public static void Apply()
    {
        QuestPDF.Settings.License = LicenseType.Community;
        // A font or character the computer lacks is swapped for another rather than stopping a pay stub or slip from being made.
        QuestPDF.Settings.UseSystemFonts = true;
        QuestPDF.Settings.ThrowOnMissingFontFamilies = false;
        QuestPDF.Settings.ThrowOnMissingTextGlyphs = false;
    }
}
