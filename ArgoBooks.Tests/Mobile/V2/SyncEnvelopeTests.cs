using System.Buffers.Binary;
using System.Text;
using ArgoBooks.Core.Services.Sync;
using ArgoBooks.Shared.Sync;
using Xunit;

namespace ArgoBooks.Tests.Mobile.V2;

public class SyncEnvelopeTests
{
    private const string Company = "company-one";
    private static readonly string Key = SnapshotV2TestSupport.SyncKey;
    private static readonly string OtherKey = Convert.ToBase64String(Enumerable.Range(101, 32).Select(i => (byte)i).ToArray());
    private static readonly byte[] Payload = Encoding.UTF8.GetBytes("""{"hello":"phone","amount":12.5}""");

    private static string SealSnapshot(byte[] payload, bool gzip = false, string id = "lineage:7", string company = Company, string key = "") =>
        SyncEnvelope.Seal(payload, key.Length == 0 ? Key : key, new EnvelopeHeader(EnvelopeKinds.Snapshot, id, company, gzip));

    private static EnvelopeException Refused(string text, string key, EnvelopeExpectation expect) =>
        Assert.Throws<EnvelopeException>(() => SyncEnvelope.Open(text, key, expect));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Open_ReturnsWhatWasSealed(bool gzip)
    {
        var text = SealSnapshot(Payload, gzip);

        Assert.True(SyncEnvelope.IsV2(text));
        Assert.Equal(Payload, SyncEnvelope.Open(text, Key, new EnvelopeExpectation(EnvelopeKinds.Snapshot, Company, "lineage:7")));
        Assert.Equal(Payload, SyncEnvelope.Open(text, Key, new EnvelopeExpectation(EnvelopeKinds.Snapshot, Company)));
    }

    [Fact]
    public void PeekHeader_ReadsTheHeaderWithoutTheKey()
    {
        var text = SyncEnvelope.Seal(Payload, Key, new EnvelopeHeader(EnvelopeKinds.Op, "op-1", Company, Gzip: true));

        Assert.Equal(new EnvelopeHeader(EnvelopeKinds.Op, "op-1", Company, true), SyncEnvelope.PeekHeader(text));
        Assert.Null(SyncEnvelope.PeekHeader(SyncCrypto.Encrypt(Payload, Key)));
        Assert.Null(SyncEnvelope.PeekHeader("v2.%%%"));
    }

    [Fact]
    public void Seal_UsesAFreshNonceEachTime()
    {
        Assert.NotEqual(SealSnapshot(Payload), SealSnapshot(Payload));
    }

    [Fact]
    public void Gzip_ShrinksARepetitivePayload()
    {
        var repetitive = Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat("""{"description":"Office supplies","amount":12.50},""", 2000)));

        var plain = SealSnapshot(repetitive);
        var zipped = SealSnapshot(repetitive, gzip: true);

        Assert.True(zipped.Length * 10 < plain.Length, $"gzip {zipped.Length} vs plain {plain.Length}");
        Assert.Equal(repetitive, SyncEnvelope.Open(zipped, Key, new EnvelopeExpectation(EnvelopeKinds.Snapshot, Company)));
    }

    [Fact]
    public void Open_RefusesAChangedCiphertext()
    {
        var bytes = Body(SealSnapshot(Payload));
        bytes[^20] ^= 0x01;

        Assert.Equal(EnvelopeException.Tampered, Refused(SyncEnvelope.Prefix + Convert.ToBase64String(bytes), Key,
            new EnvelopeExpectation(EnvelopeKinds.Snapshot, Company)).Code);
    }

    [Fact]
    public void Open_RefusesAChangedHeader()
    {
        var bytes = Body(SealSnapshot(Payload, id: "lineage:7"));
        var headerLength = BinaryPrimitives.ReadUInt16BigEndian(bytes);
        var header = Encoding.UTF8.GetString(bytes, 2, headerLength);
        Assert.Contains("\"lineage:7\"", header);
        Encoding.UTF8.GetBytes(header.Replace("\"lineage:7\"", "\"lineage:8\"")).CopyTo(bytes, 2);

        var changed = SyncEnvelope.Prefix + Convert.ToBase64String(bytes);
        Assert.Equal("lineage:8", SyncEnvelope.PeekHeader(changed)!.Id);
        Assert.Equal(EnvelopeException.Tampered, Refused(changed, Key, new EnvelopeExpectation(EnvelopeKinds.Snapshot, Company)).Code);
    }

    [Fact]
    public void Open_RefusesAnotherKind()
    {
        var text = SyncEnvelope.Seal(Payload, Key, new EnvelopeHeader(EnvelopeKinds.Op, "lineage:7", Company, false));

        Assert.Equal(EnvelopeException.WrongKind, Refused(text, Key, new EnvelopeExpectation(EnvelopeKinds.Snapshot, Company)).Code);
    }

    [Fact]
    public void Open_RefusesAnotherCompany()
    {
        var text = SealSnapshot(Payload, company: "company-two");

        Assert.Equal(EnvelopeException.WrongCompany, Refused(text, Key, new EnvelopeExpectation(EnvelopeKinds.Snapshot, Company)).Code);
    }

    [Fact]
    public void Open_RefusesAnotherId()
    {
        var text = SealSnapshot(Payload, id: "lineage:7");

        Assert.Equal(EnvelopeException.WrongId, Refused(text, Key, new EnvelopeExpectation(EnvelopeKinds.Snapshot, Company, "lineage:6")).Code);
    }

    [Fact]
    public void Open_RefusesAnotherKeyBeforeDecrypting()
    {
        var text = SealSnapshot(Payload);

        Assert.NotEqual(SyncEnvelope.KeyId(Key), SyncEnvelope.KeyId(OtherKey));
        Assert.Equal(EnvelopeException.KeyMismatch, Refused(text, OtherKey, new EnvelopeExpectation(EnvelopeKinds.Snapshot, Company)).Code);
    }

    [Fact]
    public void Open_ReadsAVersionOnePayload()
    {
        var v1 = SyncCrypto.Encrypt(Payload, Key);

        Assert.False(SyncEnvelope.IsV2(v1));
        Assert.Equal(Payload, SyncEnvelope.Open(v1, Key, new EnvelopeExpectation(EnvelopeKinds.Snapshot, Company, "lineage:7")));
    }

    [Fact]
    public void Open_RefusesAVersionOnePayloadUnderAnotherKey()
    {
        var v1 = SyncCrypto.Encrypt(Payload, Key);

        Assert.Equal(EnvelopeException.Tampered, Refused(v1, OtherKey, new EnvelopeExpectation(EnvelopeKinds.Snapshot, Company)).Code);
    }

    [Theory]
    [InlineData("not base64 at all!")]
    [InlineData("AAAA")]
    [InlineData("v2.%%%")]
    [InlineData("v2.AA==")]
    [InlineData("v2.AP8=")]
    public void Open_CallsUnreadableTextMalformed(string text)
    {
        Assert.Equal(EnvelopeException.Malformed, Refused(text, Key, new EnvelopeExpectation(EnvelopeKinds.Snapshot, Company)).Code);
    }

    [Fact]
    public void Open_CallsAnUnknownCompressionMalformed()
    {
        var bytes = Body(SealSnapshot(Payload, gzip: true));
        var headerLength = BinaryPrimitives.ReadUInt16BigEndian(bytes);
        var header = Encoding.UTF8.GetString(bytes, 2, headerLength);
        Encoding.UTF8.GetBytes(header.Replace("\"z\":\"gzip\"", "\"z\":\"zstd\"")).CopyTo(bytes, 2);

        Assert.Equal(EnvelopeException.Malformed, Refused(SyncEnvelope.Prefix + Convert.ToBase64String(bytes), Key,
            new EnvelopeExpectation(EnvelopeKinds.Snapshot, Company)).Code);
    }

    [Theory]
    [InlineData("AAECAwQFBgcICQoLDA0ODxAREhMUFRYXGBkaGxwdHg==")]
    [InlineData("not a key")]
    public void Seal_RefusesAKeyThatIsNot32Bytes(string key)
    {
        Assert.Throws<ArgumentException>(() => SealSnapshot(Payload, key: key));
        Assert.Throws<ArgumentException>(() => SyncEnvelope.Open(SealSnapshot(Payload), key, new EnvelopeExpectation(EnvelopeKinds.Snapshot, Company)));
    }

    private static byte[] Body(string text) => Convert.FromBase64String(text[SyncEnvelope.Prefix.Length..]);
}
