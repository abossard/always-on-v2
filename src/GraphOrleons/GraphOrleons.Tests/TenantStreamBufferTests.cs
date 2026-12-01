using GraphOrleons.Api;

namespace GraphOrleons.Tests;

public class TenantStreamBufferTests
{
    [Test]
    public async Task SlowReaderTriggersAbortInsteadOfDroppingOldest()
    {
        var aborts = 0;
        var buffer = new TenantStreamBuffer(() => aborts++);

        for (var i = 0; i < 64; i++)
            buffer.Write(i.ToString(System.Globalization.CultureInfo.InvariantCulture));

        await Assert.That(aborts).IsEqualTo(0);
        buffer.Write("overflow");
        buffer.Write("after-overflow");

        await Assert.That(aborts).IsEqualTo(1);
        for (var i = 0; i < 64; i++)
            await Assert.That(await buffer.Reader.ReadAsync())
                .IsEqualTo(i.ToString(System.Globalization.CultureInfo.InvariantCulture));
        await Assert.That(await buffer.Reader.WaitToReadAsync()).IsFalse();
    }
}
