using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Nonprofit;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Nonprofit;
using Xunit;

namespace ArgoBooks.Tests.Services.Nonprofit;

/// <summary>A nonprofit's funds, transfers, receipts, Gift Aid records and setup, and the kept receipt copies, survive a save and a reopen.</summary>
public class NonprofitPersistenceTests : IDisposable
{
    private readonly string _file = Path.Combine(Path.GetTempPath(), $"argo-nonprofit-{Guid.NewGuid():N}.argo");
    private readonly List<string> _temps = [];

    private static FileService Service() => new(new CompressionService(), new FooterService(), new EncryptionService());

    private async Task<string> Open(FileService service)
    {
        var temp = await service.OpenCompanyAsync(_file);
        _temps.Add(temp);
        return temp;
    }

    [Fact]
    public async Task NonprofitBooksAndKeptReceipts_SurviveASaveAndReopen()
    {
        var service = Service();
        await service.CreateCompanyAsync(_file, "Lakeview Harvest Food Bank");
        var temp = await Open(service);
        CompanyData data = await service.LoadCompanyDataAsync(temp);

        data.Settings.Company.BusinessType = CompanyInfo.Charity;
        data.Settings.Company.Nonprofit = new NonprofitSetup
        {
            RegistrationNumber = "123456789 RR 0001", ReceiptPrefix = "2026-", NextReceiptNumber = 143, MinimumToReceipt = 20m,
            SignatureFileName = "nonprofit-signature.png", EmailSubject = "Your receipt", EmailMessage = "Thank you.",
            Functions = [new ExpenseFunctionSplit { CategoryId = "CAT-001", ProgramPercent = 70, ManagementPercent = 20, FundraisingPercent = 10 }]
        };
        data.Nonprofit = new NonprofitBooks
        {
            Funds = [new Fund { Id = "FND-001", Name = "General fund", Kind = FundKind.Unrestricted }],
            Transfers = [new FundTransfer { Date = new DateTime(2026, 11, 30), FromFundId = "FND-002", ToFundId = "FND-001", Amount = 2_000m, Reason = "Purpose met" }],
            Receipts =
            [
                new DonationReceipt
                {
                    Number = "2026-0142", DonorId = "CUS-001", GiftYear = 2026, RevenueIds = ["REV-2026-00001"], EligibleAmount = 500m,
                    CancelledOn = new DateTime(2027, 2, 1), SentOn = new DateTime(2027, 1, 15)
                },
                new DonationReceipt { Number = "2026-0143", DonorId = "CUS-001", GiftYear = 2026, ReplacesNumber = "2026-0142" }
            ],
            GiftAidDeclarations = [new GiftAidDeclaration { DonorId = "CUS-002", MadeOn = new DateTime(2026, 5, 1), IsOral = true, ConfirmationSentOn = new DateTime(2026, 5, 2) }],
            GiftAidClaims = [new GiftAidClaim { MadeOn = new DateTime(2027, 1, 15), RevenueIds = ["REV-2026-00002"], Donations = 100m }]
        };
        Directory.CreateDirectory(Path.Combine(temp, NonprofitIssuing.Folder));
        await File.WriteAllBytesAsync(Path.Combine(temp, NonprofitIssuing.Folder, NonprofitIssuing.StoredName("2026-0142")), [1, 2, 3]);

        await service.SaveCompanyDataAsync(temp, data);
        await service.SaveCompanyAsync(_file, temp);

        var reopened = Service();
        var reopenedTemp = await Open(reopened);
        var loaded = await reopened.LoadCompanyDataAsync(reopenedTemp);

        var setup = loaded.Settings.Company.Nonprofit!;
        Assert.Equal(("2026-", 143, 20m, "nonprofit-signature.png"), (setup.ReceiptPrefix, setup.NextReceiptNumber, setup.MinimumToReceipt, setup.SignatureFileName));
        Assert.Equal(20m, Assert.Single(setup.Functions).ManagementPercent);
        var books = loaded.Nonprofit!;
        Assert.Equal(2_000m, Assert.Single(books.Transfers).Amount);
        Assert.Equal(new DateTime(2027, 2, 1), books.Receipts[0].CancelledOn);
        Assert.Equal("2026-0142", books.Receipts[1].ReplacesNumber);
        Assert.Equal(new DateTime(2026, 5, 2), Assert.Single(books.GiftAidDeclarations).ConfirmationSentOn);
        Assert.Equal(["REV-2026-00002"], Assert.Single(books.GiftAidClaims).RevenueIds);
        Assert.Equal(new byte[] { 1, 2, 3 }, await File.ReadAllBytesAsync(Path.Combine(reopenedTemp, NonprofitIssuing.Folder, "2026-0142.pdf")));
    }

    public void Dispose()
    {
        foreach (var temp in _temps)
        {
            try { if (Directory.Exists(temp)) Directory.Delete(temp, recursive: true); }
            catch (IOException) { }
        }
        if (File.Exists(_file))
            File.Delete(_file);
        GC.SuppressFinalize(this);
    }
}
