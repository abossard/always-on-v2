using GraphOrleons.Api;

namespace GraphOrleons.Tests;

public class GrainKeyCodecTests
{
    [Test]
    [Arguments("ward", "component")]
    [Arguments("ward", "west:component")]
    [Arguments("ward:west", "component")]
    [Arguments("ward:east", "component:model")]
    [Arguments(":租户:😀", "组件:😀")]
    [Arguments(":", "")]
    public async Task KeysRoundTrip(string tenant, string child)
    {
        var key = GrainKeyCodec.Encode(tenant, child);
        var decoded = GrainKeyCodec.Decode(key);

        await Assert.That(decoded.Tenant).IsEqualTo(tenant);
        await Assert.That(decoded.Child).IsEqualTo(child);
    }

    [Test]
    public async Task EncodedKeysDoNotCollideWithLegacyKeysOrEachOther()
    {
        var legacy = GrainKeyCodec.Encode("ward", "west:component");
        var west = GrainKeyCodec.Encode("ward:west", "component");
        var east = GrainKeyCodec.Encode("ward:east", "component");
        var otherChild = GrainKeyCodec.Encode("ward:west", "component:other");

        await Assert.That(legacy).IsEqualTo("ward:west:component");
        await Assert.That(west).DoesNotContain(":");
        await Assert.That(west).IsNotEqualTo(legacy);
        await Assert.That(west).IsNotEqualTo(east);
        await Assert.That(west).IsNotEqualTo(otherChild);
    }
}
