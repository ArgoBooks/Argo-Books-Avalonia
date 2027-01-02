namespace ArgoBooks.NonprofitScreens;

/// <summary>A country with no rules of its own: the plain receipt and the statement by fund, for Stichting Buurtkeuken De Pijp in Amsterdam.</summary>
internal static class NetherlandsScreens
{
    public static void Register(ScreenList list)
    {
        list.AddDocument("28-netherlands-plain-receipt", "Netherlands: plain donation receipt for a year of monthly gifts and a Christmas gift, with no tax wording",
            d => PackScreens.SaveReceiptAsync(d, SampleAmsterdam.Organization, r => r.Donor.Id == SampleAmsterdam.MonthlyDonor.Id));
        list.AddDocument("29-netherlands-statement", "Netherlands: Statement of Income and Expenses by Fund for 2026, as the report prints",
            d => PackScreens.SaveStatementAsync(d, SampleAmsterdam.Organization));
    }
}
