using System.Text;
using System.Text.Json;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Sg;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Za;
using ArgoBooks.Core.Models.Tracking;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Core.Services.Sync;
using Xunit;

namespace ArgoBooks.Tests.Mobile.V2;

/// <summary>What must stay on the computer never reaches the phone's copy of the books, wherever it is stored.</summary>
public class SnapshotBuilderV2PrivacyTests
{
    private const string Sin = "046454286";
    private const string Ssn = "123-45-6789";
    private const string EmployeeStreet = "77 Planted Employee Lane";
    private const string EmployeeEmail = "planted.employee@example.com";
    private const string EmployeePhone = "555-0199-PLANTED";
    private const string SupplierTaxNumber = "SUPTAX-123-456-789";
    private const string SupplierGivenName = "Plantedgiven";
    private const string SupplierSurname = "Plantedsurname";
    private const string SupplierLegalName = "Planted Legal Holdings";
    private const string CustomerTaxNumber = "CUSTAX-987-654";
    private const string PayrollAccount = "123456789RP0001";
    private const string Ein = "98-7654321";
    private const string QuebecNumber = "1234567890TQ0001";
    private const string PortalKey = "portal-api-key-PLANTED";
    private const string OwnerSecret = "T3duZXJTZWNyZXRQTEFOVEVEMDAwMDAwMDAwMDAwMDA=";
    private const string ReceiptImage = "UExBTlRFRC1SRUNFSVBULUlNQUdFLUJZVEVT";
    private const string ReceiptPath = "C:/Users/planted/secret-receipt-path.jpg";
    private const string OcrSupplier = "OCR-PLANTED-SUPPLIER";
    private const string IngestedScan = "INGESTED-SCAN-PLANTED";
    private const string SouthAfricanIdNumber = "8001015009087";
    private const string SouthAfricanPassport = "M00012345";
    private const string SouthAfricanTaxNumber = "0001339050";
    private const string SouthAfricanBankAccount = "62798765432";
    private const string PayeReference = "7000123456";
    private const string SdlReference = "L000123456";
    private const string UifReference = "U000123456";
    private const string Nric = "S1234567D";
    private const string SingaporeBankAccount = "5550123456";
    private const string Uen = "201912345K";
    private const string CpfSubmissionNumber = "201912345K-PTE-01";
    private const string StatutoryCode = "STATCODE-PLANTED";
    private const string StatutoryName = "FUNDNAME-PLANTED";
    private const string StatutoryAgencyId = "fund:AGENCYID-PLANTED";
    private const string StatutoryAgencyName = "AGENCYNAME-PLANTED";
    private const decimal StatutoryWages = 123456.78m;

    private static CompanyData PlantedCompany()
    {
        var data = new CompanyData();
        data.Settings.Localization.Currency = "CAD";
        var company = data.Settings.Company;
        company.Name = "Privacy Co";
        company.Country = "Canada";
        company.ProvinceState = "ON";
        company.PayrollAccountNumber = PayrollAccount;
        company.Ein = Ein;
        company.QuebecIdentificationNumber = QuebecNumber;
        company.LogoFileName = "planted-logo.png";
        data.Settings.PaymentPortal.PersistedApiKey = PortalKey;
        data.Settings.MobileSync.SyncKeyBase64 = SnapshotV2TestSupport.SyncKey;
        data.Settings.MobileSync.OwnerSecretBase64 = OwnerSecret;

        data.Employees.Add(new Employee
        {
            Id = "EMP-1", Name = "Pat Planted", Sin = Sin, Email = EmployeeEmail, Phone = EmployeePhone,
            Address = new Address { Street = EmployeeStreet, City = "Plantville" },
            PayRate = 98765.43m, FederalClaimAmount = 15705.67m, ProvincialClaimAmount = 12399.01m,
            Us = new UsEmployee { Ssn = Ssn }
        });
        data.Suppliers.Add(new Supplier
        {
            Id = "SUP-1", Name = "Paper Co", IsContractor = true, TaxNumber = SupplierTaxNumber,
            TaxGivenName = SupplierGivenName, TaxSurname = SupplierSurname, TaxLegalName = SupplierLegalName
        });
        data.Customers.Add(new Customer { Id = "CUS-1", Name = "Acme", TaxNumber = CustomerTaxNumber });
        data.Expenses.Add(new Expense
        {
            Id = "EXP-1", Date = DateTime.Today, SupplierId = "SUP-1", OriginalCurrency = "CAD", Amount = 20m, Total = 20m,
            TotalUSD = 15m, Description = "Paper", ReceiptId = "RCT-1"
        });
        data.Receipts.Add(new Receipt
        {
            Id = "RCT-1", TransactionId = "EXP-1", TransactionType = "Expense", FileName = "paper.jpg", FileType = "image/jpeg",
            FileSize = 1234, Amount = 20m, Date = DateTime.Today, Supplier = "Paper Co", FileData = ReceiptImage,
            OriginalFilePath = ReceiptPath, OcrData = new OcrData { ExtractedSupplier = OcrSupplier }
        });
        data.IngestedScanUids.Add(IngestedScan);
        return data;
    }

    private static CompanyData PlantedSouthAfricaAndSingapore()
    {
        var data = PlantedCompany();
        data.Settings.Company.ZaPayroll = new ZaPayrollSetup { PayeReference = PayeReference, SdlReference = SdlReference, UifReference = UifReference };
        data.Settings.Company.SgPayroll = new SgPayrollSetup { Uen = Uen, CpfSubmissionNumber = CpfSubmissionNumber };
        data.Employees.Add(new Employee
        {
            Id = "EMP-2", Name = "Thandi Planted", PayRate = 456789.12m,
            Za = new ZaEmployee
            {
                IdNumber = SouthAfricanIdNumber, PassportNumber = SouthAfricanPassport, IncomeTaxNumber = SouthAfricanTaxNumber,
                BankAccountNumber = SouthAfricanBankAccount
            }
        });
        data.Employees.Add(new Employee
        {
            Id = "EMP-3", Name = "Wei Planted", PayRate = 87654.21m,
            Sg = new SgEmployee { IdNumber = Nric, BankAccountNumber = SingaporeBankAccount }
        });
        data.PayRuns.Add(new PayRun
        {
            Id = "PR-PLANTED", PayDate = DateTime.Today, PeriodStart = DateTime.Today.AddDays(-13), PeriodEnd = DateTime.Today,
            Status = PayRunStatus.Approved,
            Lines =
            [
                new PayRunLine { EmployeeId = "EMP-2", Za = new ZaPayLine { Statutory = [PlantedStatutoryLine()] } },
                new PayRunLine { EmployeeId = "EMP-3", Sg = new SgPayLine { Statutory = [PlantedStatutoryLine()] } },
            ]
        });
        return data;
    }

    private static PayrollStatutoryLine PlantedStatutoryLine() => new()
    {
        Code = StatutoryCode, Name = StatutoryName, AgencyId = StatutoryAgencyId, AgencyName = StatutoryAgencyName,
        Employee = 11m, Employer = 22m, Wages = StatutoryWages
    };

    private static string Json(CompanyData data) =>
        Encoding.UTF8.GetString(SnapshotBuilderV2.Serialize(SnapshotBuilderV2.Build(data, SnapshotV2TestSupport.Context(SalesTaxRulesService.BuiltInOnly()))));

    [Theory]
    [InlineData(Sin)]
    [InlineData(Ssn)]
    [InlineData(EmployeeStreet)]
    [InlineData("Plantville")]
    [InlineData(EmployeeEmail)]
    [InlineData(EmployeePhone)]
    [InlineData("98765.43")]
    [InlineData("15705.67")]
    [InlineData("12399.01")]
    [InlineData(SupplierTaxNumber)]
    [InlineData(SupplierGivenName)]
    [InlineData(SupplierSurname)]
    [InlineData(SupplierLegalName)]
    [InlineData(CustomerTaxNumber)]
    [InlineData(PayrollAccount)]
    [InlineData(Ein)]
    [InlineData(QuebecNumber)]
    [InlineData(PortalKey)]
    [InlineData(OwnerSecret)]
    [InlineData(ReceiptImage)]
    [InlineData(ReceiptPath)]
    [InlineData(OcrSupplier)]
    [InlineData(IngestedScan)]
    [InlineData("planted-logo.png")]
    public void Snapshot_NeverCarriesAPrivateValue(string value)
    {
        var json = Json(PlantedCompany());

        Assert.DoesNotContain(value, json, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData(SouthAfricanIdNumber)]
    [InlineData(SouthAfricanPassport)]
    [InlineData(SouthAfricanTaxNumber)]
    [InlineData(SouthAfricanBankAccount)]
    [InlineData("456789.12")]
    [InlineData(PayeReference)]
    [InlineData(SdlReference)]
    [InlineData(UifReference)]
    [InlineData(Nric)]
    [InlineData(SingaporeBankAccount)]
    [InlineData("87654.21")]
    [InlineData(Uen)]
    [InlineData(CpfSubmissionNumber)]
    [InlineData(StatutoryCode)]
    [InlineData(StatutoryName)]
    [InlineData(StatutoryAgencyId)]
    [InlineData(StatutoryAgencyName)]
    [InlineData("123456.78")]
    public void Snapshot_NeverCarriesASouthAfricanOrSingaporeIdentifierOrSalary(string value)
    {
        var json = Json(PlantedSouthAfricaAndSingapore());

        Assert.Contains("\"Thandi Planted\"", json);
        Assert.Contains("\"Wei Planted\"", json);
        Assert.Contains("\"PR-PLANTED\"", json);
        Assert.DoesNotContain(value, json, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Snapshot_NeverCarriesTheSyncKey()
    {
        Assert.DoesNotContain(SnapshotV2TestSupport.SyncKey, Json(PlantedCompany()), StringComparison.Ordinal);
    }

    [Fact]
    public void Snapshot_StillCarriesWhatThePhoneShows()
    {
        var json = Json(PlantedCompany());

        Assert.Contains("\"Pat Planted\"", json);
        Assert.Contains("\"Paper Co\"", json);
        Assert.Contains("\"Acme\"", json);
        Assert.Contains("\"paper.jpg\"", json);
    }

    [Fact]
    public void Employees_CarryOnlyTheirName_PayTypeAndStatus()
    {
        using var doc = JsonDocument.Parse(Json(PlantedCompany()));

        var employee = Assert.Single(doc.RootElement.GetProperty("lists").GetProperty("employees").EnumerateArray());
        Assert.Equal(new[] { "id", "name", "role", "status" }, employee.EnumerateObject().Select(p => p.Name).Order());
        Assert.Equal(("EMP-1", "Pat Planted", "Salaried", "Active"),
            (employee.GetProperty("id").GetString(), employee.GetProperty("name").GetString(),
                employee.GetProperty("role").GetString(), employee.GetProperty("status").GetString()));
    }

    [Fact]
    public void Receipts_CarryTheirDetailsButNotTheImageOrItsText()
    {
        using var doc = JsonDocument.Parse(Json(PlantedCompany()));

        var receipt = Assert.Single(doc.RootElement.GetProperty("lists").GetProperty("receipts").EnumerateArray());
        var names = receipt.EnumerateObject().Select(p => p.Name).ToList();
        Assert.DoesNotContain("fileData", names);
        Assert.DoesNotContain("originalFilePath", names);
        Assert.DoesNotContain("ocrData", names);
        Assert.Equal("paper.jpg", receipt.GetProperty("fileName").GetString());
    }
}
