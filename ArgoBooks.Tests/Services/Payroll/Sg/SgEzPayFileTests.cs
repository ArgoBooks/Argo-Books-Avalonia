using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Sg;
using ArgoBooks.Core.Services.Payroll.Sg;
using Xunit;
using SgLeaving = ArgoBooks.Core.Models.Payroll.Sg.SgLeaving;

namespace ArgoBooks.Tests.Services.Payroll.Sg;

/// <summary>The CPF EZPay file, record by record against CPF's own sample and the December 2026 sample, and the figures for typing into EZPay Web.</summary>
public class SgEzPayFileTests
{
    private static readonly DateTime December = new(2026, 12, 1);

    private static readonly DateTime CreatedAt = new(2026, 12, 31, 17, 0, 0);

    private static readonly string[] DecemberRecords =
    [
        "F 201912345KPTE01 0120261231170000FTP.DTL",
        "F0201912345KPTE01 01202612010000014103000000000",
        "F0201912345KPTE01 01202612020000000048000000002",
        "F0201912345KPTE01 01202612030000000009000000001",
        "F0201912345KPTE01 01202612040000000004500000002",
        "F0201912345KPTE01 01202612050000000004000000001",
        "F0201912345KPTE01 01202612100000000000000000000",
        "F0201912345KPTE01 01202612110000000063000000000",
        "F1201912345KPTE01 0120261201S7812345A00000051800000009000000000900000EFARAH RAHMAN",
        "F1201912345KPTE01 0120261202S7812345A00000000260000000000000000000000 FARAH RAHMAN",
        "F1201912345KPTE01 0120261201S8023456B00000038480000005200000000520000ETAN WEI MING",
        "F1201912345KPTE01 0120261204S8023456B00000000030000000000000000000000 TAN WEI MING",
        "F1201912345KPTE01 0120261201S8834567C00000024240000003350000000320000ENURUL HUDA BINTE ISMAIL",
        "F1201912345KPTE01 0120261202S8834567C00000000220000000000000000000000 NURUL HUDA BINTE ISMAIL",
        "F1201912345KPTE01 0120261201S6612345F00000012470000002588900000240000EARJUN S/O RAMASAMY",
        "F1201912345KPTE01 0120261203S6612345F00000000090000000000000000000000 ARJUN S/O RAMASAMY",
        "F1201912345KPTE01 0120261201T0512345Z00000009600000004000000000000000ECHEN MEI LING",
        "F1201912345KPTE01 0120261204T0512345Z00000000015000000000000000000000 CHEN MEI LING",
        "F1201912345KPTE01 0120261201T0412345F00000004440000001200000000000000EDANIEL PEREIRA",
        "F1201912345KPTE01 0120261205T0412345F00000000040000000000000000000000 DANIEL PEREIRA",
        "F9201912345KPTE01 010000021000000001423150",
    ];

    [Fact]
    public void CpfsSampleIsWrittenLineForLineWithSdlCountedInTheTrailer()
    {
        List<string> records = Records(SgEzPayFile.Write(SgEzPayCpfSample.Submission()));

        string[] expected = [.. SgEzPayCpfSample.Printed[..^1], SgEzPayCpfSample.TrailerWithSdl];
        Assert.Equal(expected.Select(Padded), records);
    }

    [Fact]
    public void TheDecemberSampleIsTwentyOneRecords()
    {
        List<string> records = Records(SgEzPayFile.Write(SgEzPayFile.For(Bakehouse(), December, CreatedAt)));

        Assert.Equal(DecemberRecords.Select(Padded), records);
    }

    [Fact]
    public void TheDecemberSubmissionHoldsTheRunsFigures()
    {
        SgEzPaySubmission submission = SgEzPayFile.For(Bakehouse(), December, CreatedAt);

        Assert.Equal(("201912345K", "PTE", "01", "01"), (submission.Uen, submission.PaymentType, submission.Serial, submission.AdviceCode));
        Assert.Equal(December, submission.ContributionMonth);
        Assert.Equal(["01", "02", "03", "04", "05", "10", "11"], submission.Summaries.Select(s => s.Code));
        Assert.Equal([14_103m, 48m, 9m, 4.50m, 4m, 0m, 63m], submission.Summaries.Select(s => s.Amount));
        Assert.Equal([0, 2, 1, 2, 1, 0, 0], submission.Summaries.Select(s => s.Count));
        Assert.Equal(12, submission.Details.Count);
        SgEzPayDetail farah = submission.Details[0];
        Assert.Equal(new SgEzPayDetail("01", "S7812345A", 5_180m, 9_000m, 9_000m, 'E', "FARAH RAHMAN"), farah);
    }

    [Fact]
    public void RizalIsInNoRecordAsHeHasNoCpfAccount()
    {
        string file = SgEzPayFile.Write(SgEzPayFile.For(Bakehouse(), December, CreatedAt));

        Assert.DoesNotContain("G5123456T", file);
        Assert.DoesNotContain("RIZAL", file);
    }

    [Fact]
    public void EveryRecordIs150CharactersFollowedByCrlf()
    {
        string file = SgEzPayFile.Write(SgEzPayFile.For(Bakehouse(), December, CreatedAt));

        Assert.EndsWith("\r\n", file);
        Assert.Equal(21 * 152, file.Length);
        string[] records = file.Split("\r\n");
        Assert.Equal(22, records.Length);
        Assert.Equal("", records[^1]);
        Assert.All(records[..^1], r => Assert.Equal(150, r.Length));
        Assert.DoesNotContain('\n', string.Concat(records));
        Assert.All(file, c => Assert.True(c < 128));
    }

    [Fact]
    public void TheFileIsNamedByTheCpfSubmissionNumberAndMonth()
    {
        Assert.Equal("201912345KPTE01DEC2026.DTL", SgEzPayFile.FileName(SgEzPayFile.For(Bakehouse(), December, CreatedAt)));
        Assert.Equal("234567891APTE01DEC2026.DTL", SgEzPayFile.FileName(SgEzPayCpfSample.Submission()));
    }

    [Theory]
    [InlineData("Tan Ah Kow [Ali]", "TAN AH KOW ALI")]
    [InlineData("Arjun s/o Ramasamy", "ARJUN S/O RAMASAMY")]
    [InlineData("  Nurul   Huda\tbinte Ismail ", "NURUL HUDA BINTE ISMAIL")]
    [InlineData("a_b+c$d<e>f:g;h?i!j=k[l]m`n^o|p\\q\"r~s", "ABCDEFGHIJKLMNOPQRS")]
    [InlineData("José Ñúñez", "JOSE NUNEZ")]
    [InlineData("D'Cruz, Mary-Ann (Lim)", "D'CRUZ, MARY-ANN (LIM)")]
    public void NamesAreInCapitalsWithoutTheCharactersCpfForbids(string name, string cleaned)
    {
        Assert.Equal(cleaned, SgEzPayFile.CleanName(name));
    }

    [Fact]
    public void ANameIsCutTo66Characters()
    {
        string seven = string.Join(' ', Enumerable.Repeat("Abdullah", 7));

        Assert.Equal(new string('X', 66), SgEzPayFile.CleanName(new string('x', 70)));
        Assert.Equal((seven + " Abd").ToUpperInvariant(), SgEzPayFile.CleanName(seven + " Abdullah"));
        Assert.Equal((seven + " Ab").ToUpperInvariant(), SgEzPayFile.CleanName(seven + " Ab Cd"));
    }

    [Fact]
    public void ASecondDecemberSubmissionDeclaresTheMonthsWagesAndOnlyTheExtraCpf()
    {
        CompanyData data = Bakehouse();
        data.PayRuns.Add(TanBonusRun());
        MarkSubmitted(data, "01");

        SgEzPaySubmission second = SgEzPayFile.For(data, December, new DateTime(2027, 1, 5, 9, 30, 0));
        List<string> records = Records(SgEzPayFile.Write(second));

        Assert.Equal("02", second.AdviceCode);
        Assert.Equal(
            new[]
            {
                "F 201912345KPTE01 0220270105093000FTP.DTL",
                "F0201912345KPTE01 02202612010000000370000000000",
                "F0201912345KPTE01 02202612020000000000000000000",
                "F0201912345KPTE01 02202612030000000000000000000",
                "F0201912345KPTE01 02202612040000000000000000000",
                "F0201912345KPTE01 02202612050000000000000000000",
                "F0201912345KPTE01 02202612100000000000000000000",
                "F0201912345KPTE01 02202612110000000000000000000",
                "F1201912345KPTE01 0220261201S8023456B00000003700000005200000000620000ETAN WEI MING",
                "F9201912345KPTE01 020000010000000000037000",
            }.Select(Padded),
            records);
    }

    [Fact]
    public void EachRunOfTheMonthWaitsForTheOneBeforeToBeSubmitted()
    {
        CompanyData data = Bakehouse();
        data.PayRuns.Add(TanBonusRun());

        Assert.True(SgEzPayFile.NeedsSubmission(data, December));
        SgEzPaySubmission first = SgEzPayFile.For(data, December, CreatedAt);
        Assert.Equal("01", first.AdviceCode);
        Assert.Equal(14_103m, first.Summaries[0].Amount);

        MarkSubmitted(data, "01");
        Assert.True(SgEzPayFile.NeedsSubmission(data, December));
        Assert.Equal(370m, SgEzPayFile.For(data, December, CreatedAt).Summaries[0].Amount);

        MarkSubmitted(data, "02");
        Assert.False(SgEzPayFile.NeedsSubmission(data, December));
        SgEzPaySubmission none = SgEzPayFile.For(data, December, CreatedAt);
        Assert.Equal("03", none.AdviceCode);
        Assert.Empty(none.Details);
        Assert.All(none.Summaries, s => Assert.Equal(0m, s.Amount));
    }

    [Fact]
    public void AVoidedRunAndItsReversalAreLeftOut()
    {
        CompanyData data = Bakehouse();
        PayRun voided = TanBonusRun();
        voided.Id = "dec-void";
        voided.Status = PayRunStatus.Void;
        PayRun reversal = TanBonusRun();
        reversal.Id = "dec-reversal";
        reversal.VoidsPayRunId = "dec-void";
        data.PayRuns.Add(voided);
        data.PayRuns.Add(reversal);

        List<string> records = Records(SgEzPayFile.Write(SgEzPayFile.For(data, December, CreatedAt)));

        Assert.Equal(DecemberRecords.Select(Padded), records);
        MarkSubmitted(data, "01");
        Assert.False(SgEzPayFile.NeedsSubmission(data, December));
    }

    [Fact]
    public void ADraftRunAndAnotherMonthAreLeftOut()
    {
        CompanyData data = Bakehouse();
        PayRun draft = TanBonusRun();
        draft.Status = PayRunStatus.Draft;
        draft.ApprovedAt = null;
        data.PayRuns.Add(draft);

        Assert.Equal(DecemberRecords.Select(Padded), Records(SgEzPayFile.Write(SgEzPayFile.For(data, December, CreatedAt))));
        Assert.False(SgEzPayFile.NeedsSubmission(data, new DateTime(2026, 11, 1)));
    }

    [Fact]
    public void TheEmploymentStatusSaysWhoJoinedOrLeftInTheMonth()
    {
        CompanyData data = Bakehouse();
        data.Employees.Single(e => e.Id == "tan").StartDate = new DateTime(2026, 12, 7);
        data.Employees.Single(e => e.Id == "nurul").EndDate = new DateTime(2026, 12, 31);
        Employee arjun = data.Employees.Single(e => e.Id == "arjun");
        arjun.StartDate = new DateTime(2026, 12, 1);
        arjun.Sg!.Leaving = new SgLeaving { LastDay = new DateTime(2026, 12, 18), Reason = SgLeavingReason.ContractEnded };

        SgEzPaySubmission submission = SgEzPayFile.For(data, December, CreatedAt);

        Assert.Equal(['E', 'N', 'L', 'O', 'E', 'E'], submission.Details.Where(d => d.Code == "01").Select(d => d.Status!.Value));
        Assert.All(submission.Details.Where(d => d.Code != "01"), d => Assert.Null(d.Status));
    }

    [Fact]
    public void AnEmployeeWithTwoFundsHasARecordForEachAfterTheirCpf()
    {
        CompanyData data = Bakehouse();
        PayRunLine chen = data.PayRuns[0].Lines.Single(l => l.EmployeeId == "chen");
        chen.Sg!.Statutory.Insert(1, Statutory(SgStatutoryCodes.Mbmf, SgAgencies.Cpf, 15m, 0m));

        SgEzPaySubmission submission = SgEzPayFile.For(data, December, CreatedAt);

        Assert.Equal(["01", "02", "04"], submission.Details.Where(d => d.AccountNumber == "T0512345Z").Select(d => d.Code));
        Assert.Equal((63m, 3), (submission.Summaries[1].Amount, submission.Summaries[1].Count));
        SgTypedFigures typed = SgEzPayTypedFigures.For(data, December);
        Assert.Equal(7, typed.Rows.Count);
        Assert.Equal(new SgTypedFiguresRow("T0512345Z", "CHEN MEI LING", 4_000m, 0m, "MBMF", 15m, 960m), typed.Rows[4]);
        Assert.Equal(new SgTypedFiguresRow("T0512345Z", "CHEN MEI LING", 0m, 0m, "CDAC", 1.50m, 0m), typed.Rows[5]);
    }

    [Fact]
    public void LateInterestGoesBetweenEcfAndCommunityChestAndIntoTheTrailer()
    {
        SgEzPaySubmission sample = SgEzPayCpfSample.Submission();
        SgEzPaySubmission withInterest = sample with { Summaries = [.. sample.Summaries, new SgEzPaySummary("07", 28m, 0)] };

        List<string> records = Records(SgEzPayFile.Write(withInterest));

        Assert.Equal(18, records.Count);
        Assert.Equal(Padded("F0234567891APTE01 04202612070000000028000000000"), records[6]);
        Assert.Equal(Padded("F0234567891APTE01 04202612100000000000000000000"), records[7]);
        Assert.Equal(Padded("F9234567891APTE01 040000018000000000525650"), records[^1]);
    }

    [Fact]
    public void TheWriterChecksIdShapeOnly()
    {
        Assert.Empty(SgEzPayFile.Problems(SgEzPayCpfSample.Submission()));

        CompanyData data = Bakehouse();
        data.Employees.Single(e => e.Id == "tan").Sg!.IdNumber = "S123";
        SgEzPaySubmission submission = SgEzPayFile.For(data, December, CreatedAt);

        Assert.Equal([new SgEzPayProblem("account", "TAN WEI MING")], SgEzPayFile.Problems(submission));
        Assert.Throws<ArgumentException>(() => SgEzPayFile.Write(submission));
    }

    [Fact]
    public void TheWriterRefusesNegativeAmounts()
    {
        SgEzPaySubmission sample = SgEzPayCpfSample.Submission();
        SgEzPaySubmission negative = sample with
        {
            Summaries = [.. sample.Summaries.Select(s => s.Code == "11" ? s with { Amount = -1m } : s)],
            Details = [.. sample.Details.Select((d, i) => i == 0 ? d with { Ow = -3_000m } : d)],
        };

        Assert.Equal([new SgEzPayProblem("negative", "11"), new SgEzPayProblem("negative", "MICKEY TAN AH TAN")], SgEzPayFile.Problems(negative));
        Assert.Throws<ArgumentException>(() => SgEzPayFile.Write(negative));
    }

    [Fact]
    public void TheWriterRefusesAMissingCpfSubmissionNumber()
    {
        CompanyData data = Bakehouse();
        data.Settings.Company.SgPayroll = null;

        SgEzPaySubmission submission = SgEzPayFile.For(data, December, CreatedAt);

        Assert.Equal([new SgEzPayProblem("csn", "")], SgEzPayFile.Problems(submission));
        Assert.Throws<ArgumentException>(() => SgEzPayFile.Write(submission));
    }

    [Fact]
    public void TypedFiguresForDecemberListEachCitizenAndPermanentResident()
    {
        SgTypedFigures typed = SgEzPayTypedFigures.For(Bakehouse(), December);

        Assert.Equal(6, typed.Rows.Count);
        Assert.Equal(new SgTypedFiguresRow("S7812345A", "FARAH RAHMAN", 9_000.00m, 9_000.00m, "MBMF", 26.00m, 5_180m), typed.Rows[0]);
        Assert.Equal(["MBMF", "CDAC", "MBMF", "SINDA", "CDAC", "ECF"], typed.Rows.Select(r => r.Fund));
        Assert.Equal([5_180m, 3_848m, 2_424m, 1_247m, 960m, 444m], typed.Rows.Select(r => r.Cpf));
        Assert.Equal(5.55m, typed.ForeignSdl);
        Assert.Equal(0m, typed.CommunityChest);
        Assert.DoesNotContain(typed.Rows, r => r.AccountNumber == "G5123456T");
    }

    [Fact]
    public void TypedFiguresForASecondSubmissionMatchItsFile()
    {
        CompanyData data = Bakehouse();
        data.PayRuns.Add(TanBonusRun());
        MarkSubmitted(data, "01");

        SgTypedFigures typed = SgEzPayTypedFigures.For(data, December);

        Assert.Equal(new SgTypedFiguresRow("S8023456B", "TAN WEI MING", 5_200m, 6_200m, null, 0m, 370m), Assert.Single(typed.Rows));
        Assert.Equal(0m, typed.ForeignSdl);
    }

    private static string Padded(string record) => record.PadRight(150);

    private static List<string> Records(string file)
    {
        Assert.EndsWith("\r\n", file);
        return [.. file[..^2].Split("\r\n")];
    }

    private static void MarkSubmitted(CompanyData data, string adviceCode)
    {
        data.SgPayrollFilings ??= new SgPayrollFilingRecords();
        data.SgPayrollFilings.Returns.Add(new PayrollFiledReturn { Kind = SgFilingKinds.EzPay, Key = $"2026-12|{adviceCode}", FiledOn = new DateTime(2027, 1, 4) });
    }

    // Kampong Glam Bakehouse after its December 2026 run, with the statutory lines of design 3.3.
    private static CompanyData Bakehouse()
    {
        var data = new CompanyData();
        data.Settings.Company.Country = "Singapore";
        data.Settings.Company.SgPayroll = new SgPayrollSetup { Uen = "201912345K", CpfSubmissionNumber = "201912345KPTE01" };
        data.Employees.AddRange(
        [
            Person("farah", "Farah Rahman", "S7812345A", SgCitizenship.Citizen, new DateTime(2015, 1, 5)),
            Person("tan", "Tan Wei Ming", "S8023456B", SgCitizenship.Citizen, new DateTime(2016, 4, 1)),
            Person("nurul", "Nurul Huda binte Ismail", "S8834567C", SgCitizenship.Citizen, new DateTime(2019, 6, 3)),
            Person("arjun", "Arjun s/o Ramasamy", "S6612345F", SgCitizenship.Citizen, new DateTime(2020, 2, 3)),
            Person("chen", "Chen Mei Ling", "T0512345Z", SgCitizenship.PermanentResident, new DateTime(2026, 7, 1)),
            Person("daniel", "Daniel Pereira", "T0412345F", SgCitizenship.Citizen, new DateTime(2023, 9, 1)),
            Person("rizal", "Rizal bin Hamzah", "G5123456T", SgCitizenship.Foreigner, new DateTime(2025, 3, 3)),
        ]);
        data.PayRuns.Add(new PayRun
        {
            Id = "dec",
            PayDate = new DateTime(2026, 12, 31),
            PeriodStart = December,
            PeriodEnd = new DateTime(2026, 12, 31),
            Status = PayRunStatus.Approved,
            RateEditionId = "SG-2026",
            CreatedAt = new DateTime(2026, 12, 30, 9, 0, 0),
            ApprovedAt = new DateTime(2026, 12, 31, 10, 0, 0),
            Lines =
            [
                Line("farah", "Farah Rahman", 18_000m, 15_174m, 9_000m, 9_000m,
                    Statutory(SgStatutoryCodes.Cpf, SgAgencies.Cpf, 2_800m, 2_380m),
                    Statutory(SgStatutoryCodes.Mbmf, SgAgencies.Cpf, 26m, 0m),
                    Statutory(SgStatutoryCodes.Sdl, SgAgencies.Cpf, 0m, 11.25m),
                    Statutory(SgStatutoryCodes.SdlRounding, SgAgencies.Cpf, 0m, -0.55m)),
                Line("tan", "Tan Wei Ming", 10_400m, 8_317m, 5_200m, 5_200m,
                    Statutory(SgStatutoryCodes.Cpf, SgAgencies.Cpf, 2_080m, 1_768m),
                    Statutory(SgStatutoryCodes.Cdac, SgAgencies.Cpf, 3m, 0m),
                    Statutory(SgStatutoryCodes.Sdl, SgAgencies.Cpf, 0m, 11.25m)),
                Line("nurul", "Nurul Huda binte Ismail", 6_550m, 5_218m, 3_350m, 3_200m,
                    Statutory(SgStatutoryCodes.Cpf, SgAgencies.Cpf, 1_310m, 1_114m),
                    Statutory(SgStatutoryCodes.Mbmf, SgAgencies.Cpf, 22m, 0m),
                    Statutory(SgStatutoryCodes.Sdl, SgAgencies.Cpf, 0m, 11.25m)),
                Line("arjun", "Arjun s/o Ramasamy", 4_988.90m, 4_356.90m, 2_588.90m, 2_400m,
                    Statutory(SgStatutoryCodes.Cpf, SgAgencies.Cpf, 623m, 624m),
                    Statutory(SgStatutoryCodes.Sinda, SgAgencies.Cpf, 9m, 0m),
                    Statutory(SgStatutoryCodes.Sdl, SgAgencies.Cpf, 0m, 11.25m)),
                Line("chen", "Chen Mei Ling", 4_000m, 3_398.50m, 4_000m, 0m,
                    Statutory(SgStatutoryCodes.Cpf, SgAgencies.Cpf, 600m, 360m),
                    Statutory(SgStatutoryCodes.Cdac, SgAgencies.Cpf, 1.50m, 0m),
                    Statutory(SgStatutoryCodes.Sdl, SgAgencies.Cpf, 0m, 10m)),
                Line("daniel", "Daniel Pereira", 1_200m, 956m, 1_200m, 0m,
                    Statutory(SgStatutoryCodes.Cpf, SgAgencies.Cpf, 240m, 204m),
                    Statutory(SgStatutoryCodes.Ecf, SgAgencies.Cpf, 4m, 0m),
                    Statutory(SgStatutoryCodes.Sdl, SgAgencies.Cpf, 0m, 3m)),
                Line("rizal", "Rizal bin Hamzah", 2_221.66m, 2_215.16m, 2_221.66m, 0m,
                    Statutory(SgStatutoryCodes.Mbmf, SgAgencies.Muis, 6.50m, 0m),
                    Statutory(SgStatutoryCodes.Sdl, SgAgencies.Cpf, 0m, 5.55m)),
            ],
        });
        return data;
    }

    // Design 10.1's second December run: Tan's extra 1,000 bonus, CPF 370 (200 + 170), CDAC and SDL already at their amounts for the month.
    private static PayRun TanBonusRun() => new()
    {
        Id = "dec-2",
        PayDate = new DateTime(2026, 12, 31),
        PeriodStart = December,
        PeriodEnd = new DateTime(2026, 12, 31),
        Status = PayRunStatus.Approved,
        RateEditionId = "SG-2026",
        CreatedAt = new DateTime(2027, 1, 4, 9, 0, 0),
        ApprovedAt = new DateTime(2027, 1, 4, 11, 0, 0),
        Lines =
        [
            Line("tan", "Tan Wei Ming", 1_000m, 800m, 0m, 1_000m,
                Statutory(SgStatutoryCodes.Cpf, SgAgencies.Cpf, 200m, 170m),
                Statutory(SgStatutoryCodes.Sdl, SgAgencies.Cpf, 0m, 0m)),
        ],
    };

    private static Employee Person(string id, string name, string idNumber, SgCitizenship citizenship, DateTime started) => new()
    {
        Id = id,
        Name = name,
        StartDate = started,
        Sg = new SgEmployee { IdNumber = idNumber, Citizenship = citizenship, Pass = citizenship == SgCitizenship.Foreigner ? SgPass.WorkPermit : SgPass.None },
    };

    private static PayRunLine Line(string employeeId, string name, decimal gross, decimal net, decimal ow, decimal aw, params PayrollStatutoryLine[] statutory) => new()
    {
        EmployeeId = employeeId,
        EmployeeName = name,
        GrossPay = gross,
        NetPay = net,
        Sg = new SgPayLine
        {
            WageMonth = December,
            Ow = ow,
            Aw = aw,
            CpfTotal = statutory.Where(s => s.Code == SgStatutoryCodes.Cpf).Sum(s => s.Employee + s.Employer),
            CpfEmployee = statutory.Where(s => s.Code == SgStatutoryCodes.Cpf).Sum(s => s.Employee),
            Statutory = [.. statutory],
        },
    };

    private static PayrollStatutoryLine Statutory(string code, string agency, decimal employee, decimal employer) => new()
    {
        Code = code,
        Name = code.ToUpperInvariant(),
        AgencyId = agency,
        AgencyName = SgAgencies.Name(agency),
        Employee = employee,
        Employer = employer,
    };
}
