using Freenet.Client.Events;
using Freenet.Compat;
using Freenet.Support.IO;
using Xunit;
using static Freenet.Tests.JUnit;

namespace Freenet.Client.Tests;

public class FetchContextTest
{
    [Fact]
    public void testPersistence()
    {
        FetchContext context = HighLevelSimpleClientImpl.MakeDefaultFetchContext(long.MaxValue, long.MaxValue, new ArrayBucketFactory(), new SimpleEventProducer());
        var bucket = new ArrayBucket();
        try
        {
            using (var dos = new DataOutputStream(bucket.GetOutputStream()))
            {
                context.WriteTo(dos);
            }
            assertNotEquals(0L, bucket.Size());
            FetchContext ctx;
            using (var dis = new DataInputStream(bucket.GetInputStream()))
            {
                ctx = new FetchContext(dis);
            }
            assertEquals(ctx, context);
            assertEquals(ctx.GetHashCode(), context.GetHashCode());
        }
        finally
        {
            bucket.Free();
        }
    }

    [Fact]
    public void MasksAndOldFormat()
    {
        FetchContext context = HighLevelSimpleClientImpl.MakeDefaultFetchContext(1000, 2000, null, new SimpleEventProducer());
        context.allowedMIMETypes = new HashSet<string> { "text/plain", "image/png" };
        var block = new FetchContext(context, FetchContext.SPLITFILE_DEFAULT_BLOCK_MASK);
        assertEquals(1, block.maxRecursionLevel);
        assertFalse(block.allowSplitfiles);
        assertNotSame(context.eventProducer, block.eventProducer);
        assertThrows<ArgumentException>(() => new FetchContext(context, 99));
        assertThrows<ArgumentException>(() => context.SetCooldownRetries(4));
        assertThrows<ArgumentException>(() => context.SetCooldownTime(1000));

        // A stream written before schemeHostAndPort existed still parses.
        var ms = new MemoryStream();
        using (var dos = new DataOutputStream(ms, true)) context.WriteTo(dos);
        byte[] full = ms.ToArray();
        byte[] old = full.AsSpan(0, full.Length - 2).ToArray(); // drop the empty UTF string
        var parsed = new FetchContext(new DataInputStream(new MemoryStream(old)));
        assertEquals(context, parsed);
        assertNull(parsed.GetSchemeHostAndPort());
    }
}
