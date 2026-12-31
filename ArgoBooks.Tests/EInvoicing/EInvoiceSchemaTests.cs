using System.Text;
using ArgoBooks.Core.EInvoicing.Building;
using ArgoBooks.Core.EInvoicing.Checks;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Routes;
using ArgoBooks.Core.EInvoicing.Syntax;
using Xunit;

namespace ArgoBooks.Tests.EInvoicing;

/// <summary>The UBL and CII writers' files pass the official UBL 2.1 and CII D16B schemas in every profile.</summary>
public class EInvoiceSchemaTests
{
    public static TheoryData<string, string> Samples()
    {
        var data = new TheoryData<string, string>();
        foreach (var folder in new[] { "Cen", "Peppol", "XRechnung", "Croatia" })
            foreach (var file in EInvoiceTestData.Fixtures(folder))
                data.Add(folder, Path.GetFileName(file));
        return data;
    }

    public static TheoryData<EInvoiceProfile, bool, string> Profiles()
    {
        var data = new TheoryData<EInvoiceProfile, bool, string>();
        foreach (var profile in Enum.GetValues<EInvoiceProfile>())
            foreach (var type in new[] { EInvoiceTypeCodes.Invoice, "381", "384" })
            {
                data.Add(profile, false, type);
                if (profile is EInvoiceProfile.En16931 or EInvoiceProfile.XRechnung or EInvoiceProfile.ZugferdEn16931)
                    data.Add(profile, true, type);
            }
        return data;
    }

    [Theory]
    [MemberData(nameof(Samples))]
    public void EveryOfficialSample_PassesItsSchema(string folder, string name)
    {
        var errors = EInvoiceSchemas.Either(File.ReadAllBytes(EInvoiceTestData.Fixture(folder, name)));

        Assert.True(errors.Count == 0, string.Join(Environment.NewLine, errors));
    }

    [Theory]
    [MemberData(nameof(Samples))]
    public void EveryOfficialSample_RewrittenByArgo_PassesItsSchema(string folder, string name)
    {
        var bytes = File.ReadAllBytes(EInvoiceTestData.Fixture(folder, name));
        var document = EInvoiceModules.TryRead(bytes, name)!;
        var profile = EInvoiceProfiles.FromSpecification(document.Specification) ?? EInvoiceProfile.En16931;

        var written = EInvoiceSchemas.IsCii(bytes) ? CiiWriter.Write(document, profile) : UblWriter.Write(document, profile);

        var errors = EInvoiceSchemas.Either(written);
        Assert.True(errors.Count == 0, string.Join(Environment.NewLine, errors));
    }

    [Theory]
    [MemberData(nameof(Profiles))]
    public void ABuiltInvoice_PassesTheSchema_InEveryProfile(EInvoiceProfile profile, bool cii, string typeCode)
    {
        var document = Built(profile);
        document.TypeCode = typeCode;
        if (typeCode != EInvoiceTypeCodes.Invoice)
        {
            document.PrecedingInvoices.Add(new EInvoicePrecedingInvoice { Number = "#INV-6", IssueDate = new DateOnly(2026, 11, 2) });
            document.CorrectionReason = "Wrong quantity";
        }

        var written = cii ? CiiWriter.Write(document, profile) : UblWriter.Write(document, profile);

        var errors = cii ? EInvoiceSchemas.Cii(written) : EInvoiceSchemas.Ubl(written);
        Assert.True(errors.Count == 0, string.Join(Environment.NewLine, errors));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AFileOutOfOrder_IsCaught(bool cii)
    {
        var xml = Encoding.UTF8.GetString(cii
            ? CiiWriter.Write(EInvoiceTestData.GermanDocument(), EInvoiceProfile.XRechnung)
            : UblWriter.Write(EInvoiceTestData.GermanDocument(), EInvoiceProfile.XRechnung));
        var broken = cii
            ? xml.Replace("<ram:LineID>", "<ram:Note>x</ram:Note><ram:LineID>", StringComparison.Ordinal)
            : xml.Replace("<cbc:IssueDate>", "<cbc:Note>x</cbc:Note><cbc:IssueDate>", StringComparison.Ordinal);

        Assert.NotEmpty(EInvoiceSchemas.Either(Encoding.UTF8.GetBytes(broken)));
    }

    /// <summary>The German test invoice with what each profile's own fields need: Croatian operator and HR category names, a Romanian county.</summary>
    private static EInvoiceDocument Built(EInvoiceProfile profile)
    {
        var document = EInvoiceTestData.GermanDocument();
        if (profile == EInvoiceProfile.HrCius)
        {
            document.IssueTime = new TimeOnly(9, 30);
            document.Country.Croatia = new EInvoiceCroatiaData { OperatorOib = "12345678903", OperatorMark = "Operater1" };
            foreach (var line in document.Lines)
                line.VatCategoryName = "HR:PDV25";
        }
        if (profile == EInvoiceProfile.CiusRo)
        {
            document.Seller.Address.Subdivision = "RO-B";
            document.Buyer.Address.Subdivision = "RO-CJ";
        }
        EInvoiceCalculator.Complete(document);
        return document;
    }
}
