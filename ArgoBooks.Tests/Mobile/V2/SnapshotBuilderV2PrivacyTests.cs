using System.Text;
using System.Text.Json;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.Details;
using ArgoBooks.Core.EInvoicing.Settings;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.India;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Ie;
using ArgoBooks.Core.Models.Payroll.India;
using ArgoBooks.Core.Models.Payroll.Sg;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Za;
using ArgoBooks.Core.Models.Tracking;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Core.Services.Sync;
using ArgoBooks.Tests.EInvoicing;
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

    private const string Ppsn = "7654321QW";
    private const string PreviousPpsn = "8765432PA";
    private const string Iban = "IE64IRCE92050112345678";
    private const string Bic = "IRCEIE2DPLT";
    private const string EmployerNumber = "7766554RH";
    private const string AgentTain = "TAIN-PLANTED-55";
    private const string RpnNumber = "RPN-PLANTED-9";
    private const string AepnNumber = "AEPN-PLANTED-44";
    private const string Eircode = "H91 PL4N";
    private const string IrishEmail = "planted.irish@example.ie";
    private const string IrishMobile = "+353 87 000 9999";
    private const string LineItemId = "LINEITEM-PLANTED-17";
    private const string PreviousRpnNumber = "RPN-PLANTED-OLD-2";
    private const string EmployerReference = "EMPREF-PLANTED-8";
    private const string TracingNumber = "TRACE-PLANTED-61";
    private const string PensionProvider = "Planted Pensions Ltd";
    private const string RunReference = "RUNREF-PLANTED-5";
    private const string SubmissionId = "SUB-PLANTED-71";
    private const string MffSubmissionId = "MFF-PLANTED-3";
    private const string ErrSubmissionId = "ERR-PLANTED-12";
    private const string RevenueMessage = "Planted Revenue message";

    private static CompanyData PlantedIreland()
    {
        var data = PlantedCompany();
        data.Settings.Company.IePayroll = new IePayrollSetup
        {
            EmployerRegistrationNumber = EmployerNumber, AgentTain = AgentTain, RosCertificatePath = "C:/planted/ros-cert.p12",
            HasOccupationalScheme = true, NextEmploymentId = 4,
        };
        var rpn = new IeRpn
        {
            RpnNumber = RpnNumber, Ppsn = Ppsn, PreviousPpsn = PreviousPpsn, YearlyTaxCredits = 4251.37m, LptToDeduct = 541.23m,
            TaxRates = [new IeRateBand { Rate = 20m, YearlyCutOff = 46512.34m }], PayForIncomeTaxToDate = 13579.24m, IncomeTaxDeductedToDate = 2468.13m,
            EmploymentId = "EMPID-PLANTED-3", EmployerReference = EmployerReference, FirstName = "Aoife", FamilyName = "Planted",
        };
        var previousRpn = new IeRpn { RpnNumber = PreviousRpnNumber, Ppsn = Ppsn, YearlyTaxCredits = 3917.29m, LptToDeduct = 432.18m };
        data.Employees.Add(new Employee
        {
            Id = "EMP-4", Name = "Aoife Planted", PayRate = 61234.56m,
            Ie = new IeEmployee
            {
                FirstName = "Aoife", FamilyName = "Planted", Ppsn = Ppsn, EmploymentId = "EMPID-PLANTED-3", Iban = Iban, Bic = Bic,
                Eircode = Eircode, Email = IrishEmail, Mobile = IrishMobile, AddressLines = ["9 Planted Quay"], County = "Plantedshire",
                EmployerReference = EmployerReference, DateOfBirth = new DateTime(1991, 7, 23), JobTitle = "Planted Baker",
                PaymentMethod = IePaymentMethod.BankTransfer, ContractedHoursPerWeek = 37.5m, OvertimeRate = 23.47m, AnnualLeaveDays = 21m,
                Salaries = [new IeSalary { From = new DateTime(2027, 1, 1), Amount = 61234.56m }],
                Rpn = rpn, PreviousRpn = previousRpn,
                Pensions = [new IePension { Id = "PEN-PLANTED", Type = IePensionType.Prsa, Provider = PensionProvider, TracingNumber = TracingNumber, EmployeeKind = IeAmountKind.Fixed, EmployeeAmount = 234.56m, EmployerKind = IeAmountKind.Fixed, EmployerAmount = 345.67m }],
                Aepn = new IeAepnEntry { AepnNumber = AepnNumber, Ppsn = Ppsn, EmploymentId = "EMPID-PLANTED-3", EmployeeRate = 1.5m, EmployerRate = 1.5m },
                CompanyCar = new IeCompanyCar { OriginalMarketValue = 42987.65m, Co2GramsPerKm = 117, EmployeePaysYearly = 1357.91m },
                MedicalInsurance = new IeMedicalInsurance { YearlyPremium = 1876.54m },
                OtherBenefits = [new IeOtherBenefit { Kind = IeOtherBenefitKind.PreferentialLoan, Description = "Planted loan", YearlyValue = 2109.87m, LoanKind = IeLoanKind.Other, LoanBalance = 15432.10m, InterestPaid = 321.09m }],
                SmallBenefits = [new IeSmallBenefit { Date = new DateTime(2027, 1, 8), Description = "Planted voucher", Amount = 987.65m }],
                EarlierThisYear = [new IeEarlierThisYear { TaxYear = 2027, PayForIncomeTax = 24680.12m, IncomeTax = 3691.57m, PayForUsc = 24613.08m, Usc = 777.31m, Lpt = 88.17m, MyFutureFundGross = 1928.37m }],
                Leaving = new IeLeaving { LastDay = DateTime.Today.AddDays(60), Reason = IeLeavingReason.Resigned, UntakenLeaveDays = 3.5m, DailyRate = 271.93m },
            }
        });
        data.PayRuns.Add(new PayRun
        {
            Id = "PR-PLANTED-IE", PayDate = DateTime.Today, PeriodStart = DateTime.Today.AddDays(-27), PeriodEnd = DateTime.Today,
            Status = PayRunStatus.Approved,
            Lines =
            [
                new PayRunLine
                {
                    EmployeeId = "EMP-4",
                    Ie = new IePayLine
                    {
                        Statutory = [PlantedStatutoryLine()], CashPay = 5432.19m, PayForIncomeTax = 5769.77m, NetPay = 3642.91m,
                        Rpn = rpn, LineItemId = LineItemId, PayrollRunReference = RunReference,
                        NotionalPay = 337.58m, GrossPay = 5876.43m, PayForUsc = 5701.29m, PayForPrsi = 5650.13m, Lpt = 45.11m, UntakenLeavePay = 543.97m,
                        Items = [new IePayItemLine { Kind = IePayItemKind.Salary, Name = "Planted salary", Amount = 5103.88m }],
                        OtherPay = [new IeOtherPayItem { Kind = IeOtherPayKind.Bonus, Description = "Planted bonus", Amount = 312.48m }],
                        Tax = new IeTaxWorking { CumulativeCredits = 354.19m, PayToDate = 5769.77m, Tax = 1005.87m, TaxAtStandardRate = 1153.95m },
                        Usc = new IeUscWorking { PayToDate = 5701.29m, UscToDate = 143.27m, Usc = 143.27m, Bands = [new IeUscBandLine { Rate = 2m, Pay = 1013.67m, Amount = 20.27m }] },
                        Prsi = new IePrsiWorking { Employee = 226.01m, Employer = 624.35m, Weeks = [new IePrsiWeekLine { Subclass = "A1", Weeks = 4, Pay = 5650.13m, Employee = 226.01m, Employer = 624.35m }] },
                        Pensions = [new IePensionLine { PensionId = "PEN-PLANTED", Type = IePensionType.Prsa, Provider = PensionProvider, TracingNumber = TracingNumber, Employee = 234.56m, Employer = 345.67m, ReliefAllowed = 234.56m }],
                        MyFutureFund = new IeMffLine { AepnNumber = AepnNumber, Gross = 5432.19m, Employee = 81.48m, Employer = 81.49m },
                        Benefits = [new IeBenefitLine { Kind = IeBenefitKind.MedicalInsurance, Name = "Planted cover", Amount = 164.21m }],
                        Deductions = [new IeDeductionLine { Kind = IeOtherPayKind.Bonus, Name = "Planted deduction", Amount = 58.42m }],
                        Reported = new IeReportedDetails { Ppsn = Ppsn, EmploymentId = "EMPID-PLANTED-3", EmployerReference = EmployerReference, FirstName = "Aoife", FamilyName = "Planted" },
                    }
                },
            ]
        });
        data.IePayrollFilings = new IePayrollFilingRecords
        {
            Payments = [new PayrollPayment { Id = "PAY-PLANTED-IE", AgencyId = "ie-revenue", Amount = 2718.28m, Reference = "PAYREF-PLANTED-6" }],
            Returns = [new PayrollFiledReturn { Kind = "ie-statement", Key = "2027-01", Reference = "RETREF-PLANTED-4" }],
            RpnImports = [new IeRpnImport { FileName = "planted-rpns.xml", TaxYear = 2027, Rpns = 1, Matched = 1 }],
            AepnImports = [new IeAepnImport { FileName = "planted-aepns.csv", Entries = 1, Matched = 1 }],
            Submissions =
            [
                new IeSubmission
                {
                    RunId = "PR-PLANTED-IE", RunReference = RunReference, SubmissionId = SubmissionId, FileName = "planted-submission.json",
                    Status = IeSubmissionStatus.CompletedWithErrors, LineItemIds = [LineItemId],
                    Response = new IeSubmissionResponse
                    {
                        Tax = 2345.61m, Prsi = 850.36m, Usc = 143.27m, Lpt = 45.11m, Payslips = 1,
                        Errors = [new IeSubmissionMessage { LineItemId = LineItemId, Code = "PLANTED-CODE", Description = RevenueMessage }],
                    },
                },
            ],
            MffFiles = [new IeMffFile { RunId = "PR-PLANTED-IE", SubmissionId = MffSubmissionId, FileName = "planted-mff.csv" }],
            ErrFiles =
            [
                new IeErrFile
                {
                    SubmissionId = ErrSubmissionId, FileName = "planted-err.json",
                    Items = [new IeErrItem { LineItemId = LineItemId, EmployeeId = "EMP-4", Ppsn = Ppsn, EmploymentId = "EMPID-PLANTED-3", Category = "Planted category", Days = 3, Amount = 1212.34m }],
                },
            ],
            StatementsAccepted = [new IeStatementAccepted { Month = new DateTime(2027, 1, 1), AcceptedOn = new DateTime(2027, 2, 9) }],
        };
        return data;
    }

    private const string EmployeePan = "QZXPK9137L";
    private const string Uan = "100987654321";
    private const string EsiNumber = "3100123456000017";
    private const string BankAccount = "50100987654321";
    private const string Ifsc = "HDFC0PLANT1";
    private const string FatherOrSpouse = "Plantedfather Kumar";
    private const string EmployeeMobile = "90000 87878";
    private const string IndiaEmployeeEmail = "planted.india@example.in";
    private const string SupplierGstin = "27QZXPS7711K1ZP";
    private const string SupplierPan = "QZXPS7711K";
    private const string LowerRateCertificate = "LDC-PLANTED-7788";
    private const string IndiaCustomerPan = "QZXPC5566M";
    private const string CompanyPan = "QZXPD4821M";
    private const string CompanyTan = "PNEQ98765Z";
    private const string ResponsiblePan = "QZXPR1234T";

    private static CompanyData PlantedIndiaCompany()
    {
        var data = new CompanyData();
        data.Settings.Localization.Currency = "INR";
        var company = data.Settings.Company;
        company.Name = "Privacy India";
        company.Country = "India";
        company.ProvinceState = "MH";
        company.India = new CompanyIndia
        {
            Pan = CompanyPan, Tan = CompanyTan,
            TdsResponsible = new TdsResponsibleDetails { Name = "Plantedresponsible Rao", Designation = "Owner", Pan = ResponsiblePan }
        };
        data.Settings.MobileSync.SyncKeyBase64 = SnapshotV2TestSupport.SyncKey;

        data.Employees.Add(new Employee
        {
            Id = "EMP-1", Name = "Priya Planted", Province = "MH",
            India = new IndiaEmployee
            {
                Pan = EmployeePan, Uan = Uan, EsiNumber = EsiNumber, BankAccount = BankAccount, Ifsc = Ifsc,
                FatherOrSpouseName = FatherOrSpouse, Mobile = EmployeeMobile, Email = IndiaEmployeeEmail, DateOfBirth = new DateTime(1987, 3, 19),
                Salaries = [new IndiaSalary { From = new DateTime(2026, 4, 1), Components = [new IndiaComponentAmount { ComponentId = "basic", Amount = 87654.31m }, new IndiaComponentAmount { ComponentId = "hra", Amount = 23456.79m }] }],
                TaxYears = [new IndiaTaxYearDetails { TaxYear = "2026-27", Declarations = new IndiaTaxDeclarations { RentPerMonth = new IndiaTaxDeclaration { Amount = 31313.13m } }, EarlierEmployers = new IndiaEarlierEmployers { Salary = 414141.41m, Tds = 5151.51m } }]
            }
        });
        data.Suppliers.Add(new Supplier
        {
            Id = "SUP-1", Name = "Ganesh Interiors",
            India = new SupplierIndia
            {
                GstStatus = GstStatus.Registered, Gstin = SupplierGstin, Pan = SupplierPan, DeductTds = true, TdsPayment = TdsPayment.ContractWork,
                LowerRate = new LowerTdsCertificate { Number = LowerRateCertificate, Rate = 0.25m, UpTo = 616161.61m }
            }
        });
        data.Customers.Add(new Customer { Id = "CUS-1", Name = "Cafe Mocha", India = new CustomerIndia { GstStatus = GstStatus.Unregistered, Pan = IndiaCustomerPan } });
        data.Expenses.Add(new Expense
        {
            Id = "PUR-1", Date = DateTime.Today, SupplierId = "SUP-1", OriginalCurrency = "INR", Amount = 38000m, Total = 38000m,
            TotalUSD = 447m, Description = "Carpentry",
            Tds = new SupplierTdsDeduction { Payment = TdsPayment.ContractWork, SectionCode = "94C", Base = 38000m, Rows = [new SupplierTdsRow { Base = 38000m, Rate = 0.25m, Tds = 95m, Certificate = LowerRateCertificate }] }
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

    [Theory]
    [InlineData(Ppsn)]
    [InlineData(PreviousPpsn)]
    [InlineData(Iban)]
    [InlineData(Bic)]
    [InlineData(EmployerNumber)]
    [InlineData(AgentTain)]
    [InlineData(RpnNumber)]
    [InlineData(AepnNumber)]
    [InlineData(Eircode)]
    [InlineData(IrishEmail)]
    [InlineData(IrishMobile)]
    [InlineData(LineItemId)]
    [InlineData(PreviousRpnNumber)]
    [InlineData(EmployerReference)]
    [InlineData(TracingNumber)]
    [InlineData(PensionProvider)]
    [InlineData(RunReference)]
    [InlineData(SubmissionId)]
    [InlineData(MffSubmissionId)]
    [InlineData(ErrSubmissionId)]
    [InlineData(RevenueMessage)]
    [InlineData("PAYREF-PLANTED-6")]
    [InlineData("RETREF-PLANTED-4")]
    [InlineData("planted-rpns")]
    [InlineData("planted-aepns")]
    [InlineData("planted-submission")]
    [InlineData("planted-mff")]
    [InlineData("planted-err")]
    [InlineData("Plantedshire")]
    [InlineData("Planted Baker")]
    [InlineData("Planted loan")]
    [InlineData("Planted voucher")]
    [InlineData("Planted bonus")]
    [InlineData("Planted salary")]
    [InlineData("Planted cover")]
    [InlineData("Planted deduction")]
    [InlineData("Planted category")]
    [InlineData("1991-07-23")]
    [InlineData("EMPID-PLANTED-3")]
    [InlineData("9 Planted Quay")]
    [InlineData("ros-cert")]
    [InlineData("61234.56")]
    [InlineData("4251.37")]
    [InlineData("541.23")]
    [InlineData("46512.34")]
    [InlineData("13579.24")]
    [InlineData("2468.13")]
    [InlineData("42987.65")]
    [InlineData("5432.19")]
    [InlineData("5769.77")]
    [InlineData("3642.91")]
    [InlineData("354.19")]
    [InlineData("1005.87")]
    [InlineData("81.48")]
    [InlineData("81.49")]
    [InlineData("3917.29")]
    [InlineData("432.18")]
    [InlineData("23.47")]
    [InlineData("234.56")]
    [InlineData("345.67")]
    [InlineData("1357.91")]
    [InlineData("1876.54")]
    [InlineData("2109.87")]
    [InlineData("15432.1")]
    [InlineData("321.09")]
    [InlineData("987.65")]
    [InlineData("24680.12")]
    [InlineData("3691.57")]
    [InlineData("24613.08")]
    [InlineData("777.31")]
    [InlineData("88.17")]
    [InlineData("1928.37")]
    [InlineData("271.93")]
    [InlineData("5876.43")]
    [InlineData("5701.29")]
    [InlineData("5650.13")]
    [InlineData("45.11")]
    [InlineData("543.97")]
    [InlineData("5103.88")]
    [InlineData("312.48")]
    [InlineData("1153.95")]
    [InlineData("143.27")]
    [InlineData("1013.67")]
    [InlineData("226.01")]
    [InlineData("624.35")]
    [InlineData("164.21")]
    [InlineData("58.42")]
    [InlineData("2718.28")]
    [InlineData("2345.61")]
    [InlineData("850.36")]
    [InlineData("1212.34")]
    [InlineData(StatutoryCode)]
    [InlineData(StatutoryAgencyName)]
    [InlineData("123456.78")]
    public void Snapshot_NeverCarriesAnIrishIdentifierOrPayFigure(string value)
    {
        var json = Json(PlantedIreland());

        Assert.Contains("\"Aoife Planted\"", json);
        Assert.Contains("\"PR-PLANTED-IE\"", json);
        Assert.DoesNotContain(value, json, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData(EmployeePan)]
    [InlineData(Uan)]
    [InlineData(EsiNumber)]
    [InlineData(BankAccount)]
    [InlineData(Ifsc)]
    [InlineData(FatherOrSpouse)]
    [InlineData(EmployeeMobile)]
    [InlineData(IndiaEmployeeEmail)]
    [InlineData("1987-03-19")]
    [InlineData("87654.31")]
    [InlineData("23456.79")]
    [InlineData("31313.13")]
    [InlineData("414141.41")]
    [InlineData("5151.51")]
    [InlineData(SupplierGstin)]
    [InlineData(SupplierPan)]
    [InlineData(LowerRateCertificate)]
    [InlineData("616161.61")]
    [InlineData(IndiaCustomerPan)]
    [InlineData(CompanyPan)]
    [InlineData(CompanyTan)]
    [InlineData(ResponsiblePan)]
    [InlineData("Plantedresponsible")]
    public void IndiaSnapshot_NeverCarriesAPrivateValue(string value)
    {
        var json = Json(PlantedIndiaCompany());

        Assert.DoesNotContain(value, json, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void IndiaSnapshot_StillCarriesWhatThePhoneShows()
    {
        var json = Json(PlantedIndiaCompany());

        Assert.Contains("\"Priya Planted\"", json);
        Assert.Contains("\"Ganesh Interiors\"", json);
        Assert.Contains("\"Cafe Mocha\"", json);
    }

    private static readonly string[] EInvoicingIdentifiers =
    [
        "PL61109010140000071219812874", "PLANTEDBICXXX", "KRS-PLANTED-0000123456", "REGON-PLANTED-123456785", "planted-seller@peppol.example",
        "CUSLEGAL-PLANTED-77", "CUSNATIONAL-PLANTED-88", "planted-buyer@peppol.example", "PLNTD07", "planted@pec.example.it", "04011000-PLANTED-12"
    ];

    [Fact]
    public void Snapshot_NeverCarriesAnEInvoicingSecretOrIdentifier()
    {
        CompanyData data = PlantedCompany();
        data.Settings.EInvoicing = new EInvoicingSettings();
        IReadOnlyList<string> secrets = PlantedEInvoiceSecrets.Plant(data.Settings.EInvoicing.Credentials);
        data.Settings.Company.EInvoicing = new CompanyEInvoiceIdentity
        {
            Iban = "PL61109010140000071219812874", Bic = "PLANTEDBICXXX", LegalRegistrationId = "KRS-PLANTED-0000123456",
            NationalTaxId = "REGON-PLANTED-123456785", ElectronicAddress = "planted-seller@peppol.example", ElectronicAddressScheme = "EM"
        };
        data.Customers[0].EInvoicing = new CustomerEInvoiceDetails
        {
            LegalId = "CUSLEGAL-PLANTED-77", NationalTaxId = "CUSNATIONAL-PLANTED-88", ElectronicAddress = "planted-buyer@peppol.example",
            CodiceDestinatario = "PLNTD07", Pec = "planted@pec.example.it", BuyerReference = "04011000-PLANTED-12"
        };

        string json = Json(data);

        Assert.Contains("\"Acme\"", json);
        foreach (string value in secrets.Concat(EInvoicingIdentifiers))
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
