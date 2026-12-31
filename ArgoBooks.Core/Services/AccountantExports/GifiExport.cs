using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Reports;

namespace ArgoBooks.Core.Services.AccountantExports;

/// <summary>A financial year's accounts and the GIFI statement made from them.</summary>
public sealed record GifiYear(DateTime Start, DateTime End, IReadOnlyList<BookAccount> Accounts, GifiStatement Statement);

/// <summary>Builds the GIFI statement for a Canadian corporation's financial year, in Canadian dollars as RC4088 asks.</summary>
public static class GifiExport
{
    public const string Currency = "CAD";

    /// <summary>The year ending in <paramref name="yearEnding"/>, or null while an exchange rate a figure needs is missing.</summary>
    public static GifiYear? Build(CompanyData data, int yearEnding, IReadOnlyDictionary<string, string>? chosen)
    {
        var (start, end) = FinancialYear.For(data).Ending(yearEnding);
        var accounts = new AccountingReportDataService(data, new ReportFilters { StartDate = start, EndDate = end }).BookAccountsIn(Currency);
        return accounts == null ? null : new GifiYear(start, end, accounts, GifiStatement.Build(accounts, chosen));
    }

    public static GifiCompany CompanyOf(CompanyData data)
    {
        var company = data.Settings.Company;
        return new GifiCompany(company.Name, company.Address ?? "", company.City ?? "", company.ProvinceState ?? "", company.PostalCode ?? "", "");
    }
}
