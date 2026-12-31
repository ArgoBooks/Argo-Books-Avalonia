using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using ArgoBooks.Core.EInvoicing.Checks;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Routes;
using ArgoBooks.Core.EInvoicing.Syntax;
using Xunit;

namespace ArgoBooks.Tests.EInvoicing;

/// <summary>UBL and CII written and read back: official samples survive a round trip, and the same document always gives the same bytes.</summary>
public class EInvoiceSyntaxTests
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new PlainDecimal() }
    };

    /// <summary>Writes 100.00 and 100 alike, since a sample's trailing zeros are not part of its meaning.</summary>
    private sealed class PlainDecimal : JsonConverter<decimal>
    {
        public override decimal Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => reader.GetDecimal();

        public override void Write(Utf8JsonWriter writer, decimal value, JsonSerializerOptions options) =>
            writer.WriteNumberValue(value / 1.0000000000000000000000000000m);
    }

    /// <summary>The document as JSON, without where it came from, so two readings of the same content compare equal.</summary>
    private static string Model(EInvoiceDocument d)
    {
        var source = d.Source;
        var specification = d.Specification;
        d.Source = null;
        // A specification no profile knows, such as ZUGFeRD 1, is written as plain EN 16931.
        if (EInvoiceProfiles.FromSpecification(specification) == null)
            d.Specification = "";
        try
        {
            return JsonSerializer.Serialize(d, Json);
        }
        finally
        {
            d.Source = source;
            d.Specification = specification;
        }
    }

    public static TheoryData<string, string> Samples()
    {
        var data = new TheoryData<string, string>();
        foreach (var folder in new[] { "Cen", "Peppol", "XRechnung", "Croatia" })
            foreach (var file in EInvoiceTestData.Fixtures(folder))
                data.Add(folder, Path.GetFileName(file));
        return data;
    }

    private static (EInvoiceDocument Document, bool Cii) Read(string folder, string name)
    {
        var bytes = File.ReadAllBytes(EInvoiceTestData.Fixture(folder, name));
        var document = EInvoiceModules.TryRead(bytes, name) ?? throw new InvalidOperationException(name + " was not read.");
        return (document, document.Source!.Format == EInvoiceSourceFormat.Cii);
    }

    private static byte[] Write(EInvoiceDocument d, bool cii)
    {
        var profile = EInvoiceProfiles.FromSpecification(d.Specification) ?? EInvoiceProfile.En16931;
        return cii ? CiiWriter.Write(d, profile) : UblWriter.Write(d, profile);
    }

    private static EInvoiceDocument ReadBack(byte[] bytes, bool cii) => cii ? new CiiReader().Read(bytes) : new UblReader().Read(bytes);

    [Theory]
    [MemberData(nameof(Samples))]
    public void ASample_SurvivesWritingAndReadingBack(string folder, string name)
    {
        var (original, cii) = Read(folder, name);

        var again = ReadBack(Write(original, cii), cii);

        Assert.Equal(Model(original), Model(again));
    }

    [Theory]
    [MemberData(nameof(Samples))]
    public void WritingTwice_GivesTheSameBytes(string folder, string name)
    {
        var (original, cii) = Read(folder, name);
        var first = Write(original, cii);

        var second = Write(ReadBack(first, cii), cii);

        Assert.Equal(Encoding.UTF8.GetString(first), Encoding.UTF8.GetString(second));
    }

    [Fact]
    public void TheReaders_AreRegistered_AndKnowTheirFormat()
    {
        var ubl = File.ReadAllBytes(EInvoiceTestData.Fixture("Cen", "ubl-tc434-example1.xml"));
        var cii = File.ReadAllBytes(EInvoiceTestData.Fixture("Cen", "CII_example1.xml"));

        Assert.Equal(EInvoiceSourceFormat.Ubl, EInvoiceModules.TryRead(ubl, null)!.Source!.Format);
        Assert.Equal(EInvoiceSourceFormat.Cii, EInvoiceModules.TryRead(cii, null)!.Source!.Format);
        Assert.Null(EInvoiceModules.TryRead(Encoding.UTF8.GetBytes("<note/>"), null));
    }

    [Fact]
    public void ACreditNote_IsWrittenAsACreditNote_WithItsDueDateOnThePayment()
    {
        var d = EInvoiceTestData.GermanDocument();
        d.TypeCode = "381";

        var xml = Encoding.UTF8.GetString(UblWriter.Write(d, EInvoiceProfile.En16931));

        Assert.Contains("<CreditNote xmlns=\"urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2\"", xml);
        Assert.Contains("<cbc:CreditNoteTypeCode>381</cbc:CreditNoteTypeCode>", xml);
        Assert.Contains("<cbc:PaymentDueDate>2026-12-31</cbc:PaymentDueDate>", xml);
        Assert.Equal(d.DueDate, new UblReader().Read(Encoding.UTF8.GetBytes(xml)).DueDate);
    }

    [Fact]
    public void TheCorrectionReason_TravelsAsAnAcdNote()
    {
        var d = EInvoiceTestData.GermanDocument();
        d.CorrectionReason = "Wrong price";

        foreach (var cii in new[] { false, true })
        {
            var back = ReadBack(cii ? CiiWriter.Write(d, EInvoiceProfile.En16931) : UblWriter.Write(d, EInvoiceProfile.En16931), cii);
            Assert.Equal("Wrong price", back.CorrectionReason);
            Assert.DoesNotContain(back.Notes, n => n.SubjectCode == "ACD");
        }
    }

    [Fact]
    public void AnExemptCroatianInvoice_CarriesHrfisk20Data()
    {
        var d = EInvoiceTestData.GermanDocument();
        d.Lines[1].VatCategory = "E";
        d.Lines[1].VatRate = 0;
        d.Lines[1].VatCategoryName = "HR:E";
        d.AllowancesCharges.Clear();
        d.VatBreakdown = [new EInvoiceVatBreakdown { Category = "E", Rate = 0, ExemptionReason = "Oslobođeno PDV čl. 39" }];
        Core.EInvoicing.Building.EInvoiceCalculator.Complete(d);
        d.Country.Croatia = new EInvoiceCroatiaData { OperatorOib = "12345678903", OperatorMark = "Operater1" };
        d.IssueTime = new TimeOnly(9, 30);

        var xml = Encoding.UTF8.GetString(UblWriter.Write(d, EInvoiceProfile.HrCius));

        Assert.Contains("<hrextac:HRFISK20Data>", xml);
        Assert.Contains("<cbc:IssueTime>09:30:00</cbc:IssueTime>", xml);
        Assert.Contains("<cbc:Name>HR:E</cbc:Name>", xml);
        Assert.Contains("<cbc:TaxExemptionReason>Oslobođeno PDV čl. 39</cbc:TaxExemptionReason>", xml);
        var back = new UblReader().Read(Encoding.UTF8.GetBytes(xml));
        Assert.Equal(("12345678903", "Operater1"), (back.Country.Croatia!.OperatorOib, back.Country.Croatia.OperatorMark));
    }

    [Theory]
    [InlineData("xrechnung-ubl.xml", false)]
    [InlineData("xrechnung-cii.xml", true)]
    public void TheBuiltInvoice_IsWrittenByteForByte(string name, bool cii)
    {
        var bytes = cii ? CiiWriter.Write(EInvoiceTestData.GermanDocument(), EInvoiceProfile.XRechnung) : UblWriter.Write(EInvoiceTestData.GermanDocument(), EInvoiceProfile.XRechnung);
        var actual = Encoding.UTF8.GetString(bytes);
        var path = EInvoiceTestData.Fixture("Golden", name);
        var expected = File.Exists(path) ? File.ReadAllText(path, Encoding.UTF8).Replace("\r\n", "\n", StringComparison.Ordinal) : null;

        if (expected != actual)
        {
            var written = Path.Combine(AppContext.BaseDirectory, "golden-actual", name);
            Directory.CreateDirectory(Path.GetDirectoryName(written)!);
            File.WriteAllBytes(written, bytes);
        }

        Assert.Equal(expected, actual);
    }
}
