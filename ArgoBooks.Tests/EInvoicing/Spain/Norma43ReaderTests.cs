using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Spain;
using Xunit;

namespace ArgoBooks.Tests.EInvoicing.Spain;

/// <summary>Norma 43 files Bank Matching can't take are refused with a reason the import window can show.</summary>
public sealed class Norma43ReaderTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "argo-n43-" + Guid.NewGuid().ToString("N"));

    public Norma43ReaderTests() => Directory.CreateDirectory(_folder);

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private static string Header(string account) =>
        ("11" + "2100" + "0418" + "02" + account + "261201" + "261231" + "2" + "00000000100000" + "978" + "3" + "TOSTADORES DEL RASTRO SL".PadRight(26)).PadRight(80);

    private static string Movement(string amount) =>
        ("22" + "    " + "0418" + "261202" + "261202" + "02" + "099" + "2" + amount + "0000000000" + "F2026-0021".PadRight(12)).PadRight(80);

    private static string Footer(string account) =>
        ("33" + "2100" + "0418" + "02" + account + "00000" + "00000000000000" + "00001" + "00000000500000" + "2" + "00000000600000" + "978").PadRight(80);

    private string Write(params string[] records)
    {
        var path = Path.Combine(_folder, "extracto.n43");
        File.WriteAllText(path, string.Join("\r\n", records) + "\r\n");
        return path;
    }

    [Fact]
    public void AGarbledFigure_IsAnUnreadableStatement()
    {
        var path = Write(Header("00051332"), Movement("00000ABC000000"), Footer("00051332"));

        var refused = Assert.Throws<Norma43FileException>(() => Norma43Reader.Read(path));

        Assert.IsAssignableFrom<UnreadableStatementFileException>(refused);
        Assert.Equal(("extracto.n43", 0), (refused.FileName, refused.Accounts.Count));
        Assert.IsType<FormatException>(refused.InnerException);
    }

    [Fact]
    public void AFileWithTwoAccounts_IsRefused_NamingBoth()
    {
        var path = Write(Header("00051332"), Movement("00000000500000"), Footer("00051332"),
            Header("00077801"), Movement("00000000500000"), Footer("00077801"));

        var refused = Assert.Throws<Norma43FileException>(() => Norma43Reader.Read(path));

        Assert.Equal(["2100 0418 0200051332", "2100 0418 0200077801"], refused.Accounts);
    }

    [Fact]
    public void OneAccount_IsRead()
    {
        var path = Write(Header("00051332"), Movement("00000000500000"), Footer("00051332"));

        var statement = Assert.Single(Norma43Reader.Read(path));

        Assert.Equal(("2100 0418 0200051332", 5000m, 1000m, 6000m), (statement.AccountText, statement.Lines.Single().Amount, statement.OpeningBalance, statement.ClosingBalance));
    }
}
