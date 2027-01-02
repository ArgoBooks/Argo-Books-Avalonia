using ArgoBooks.Core.Services.Franchise;
using Xunit;
using static ArgoBooks.Tests.Services.Franchise.FranchiseTestKit;

namespace ArgoBooks.Tests.Services.Franchise;

/// <summary>The locked template and report files that travel between head office and its locations.</summary>
public class FranchiseFilesTests
{
    [Fact]
    public void Template_OpensAsHeadOfficeMadeIt()
    {
        var handOut = HandOut(Kensington());

        var opened = FranchiseFiles.OpenTemplate(FranchiseFiles.SealTemplate(handOut));

        Assert.Equal(TemplateId, opened.Template.Id);
        Assert.Equal(112, opened.Location.Number);
        Assert.Equal(handOut.Location.ReportKey, opened.Location.ReportKey);
        Assert.Equal(9, opened.Template.Accounts.Count);
        Assert.Equal(3, opened.Template.Fees.Count);
    }

    [Fact]
    public void Template_ChangedAfterItWasMade_IsRefused()
    {
        var file = FranchiseFiles.SealTemplate(HandOut(Kensington()));
        file[^20] ^= 0x5A;

        Assert.Throws<FranchiseFileException>(() => FranchiseFiles.OpenTemplate(file));
    }

    [Fact]
    public void Template_DoesNotShowTheReportKeyOrHeadOffice()
    {
        var handOut = HandOut(Kensington());
        var text = System.Text.Encoding.UTF8.GetString(FranchiseFiles.SealTemplate(handOut));

        Assert.DoesNotContain(handOut.Location.ReportKey, text);
        Assert.DoesNotContain("Kestrel Franchising", text);
    }

    [Fact]
    public void Report_OpensWithTheLocationsKey_AndSaysWhoseItIs()
    {
        var location = Kensington();
        var report = Report(location, January, 48172.70m, 186.40m);
        report.Note = "Catering was up.";

        var file = FranchiseFiles.SealReport(report, location.ReportKey);
        var header = FranchiseFiles.PeekReport(file);
        var opened = FranchiseFiles.OpenReport(file, location.ReportKey);

        Assert.Equal(new FranchiseFileHeader(TemplateId, 112, January), header);
        Assert.Equal(4188.36m, opened.Total);
        Assert.Equal("Catering was up.", opened.Note);
    }

    [Fact]
    public void Report_LockedWithAnotherLocationsKey_IsRefused()
    {
        var report = Report(Kensington(), January, 48172.70m, 186.40m);
        var file = FranchiseFiles.SealReport(report, Kensington().ReportKey);

        var error = Assert.Throws<FranchiseFileException>(() => FranchiseFiles.OpenReport(file, QueenWest().ReportKey));
        Assert.Contains("location's key", error.Message);
    }

    [Fact]
    public void TheWrongKindOfFile_IsRefused()
    {
        var template = FranchiseFiles.SealTemplate(HandOut(Kensington()));
        var report = FranchiseFiles.SealReport(Report(Kensington(), January, 1000m, 0m), Kensington().ReportKey);

        Assert.Throws<FranchiseFileException>(() => FranchiseFiles.PeekReport(template));
        Assert.Throws<FranchiseFileException>(() => FranchiseFiles.OpenTemplate(report));
        Assert.Throws<FranchiseFileException>(() => FranchiseFiles.OpenTemplate("not a franchise file"u8.ToArray()));
    }

    [Fact]
    public void AHeaderLengthPastTheEnd_IsRefused()
    {
        var file = FranchiseFiles.SealTemplate(HandOut(Kensington()));
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(9, 4), int.MaxValue);

        Assert.Throws<FranchiseFileException>(() => FranchiseFiles.OpenTemplate(file));
    }

    [Fact]
    public void FileNames_SayTheLocationAndMonth()
    {
        Assert.Equal("report-112-2027-01.argoreport", FranchiseFiles.ReportFileName(Report(Kensington(), January, 1000m, 0m)));
        Assert.EndsWith(".argotemplate", FranchiseFiles.TemplateFileName(Template(), Kensington()));
    }
}
