using Freenet.Compat;
using Freenet.Support;
using Xunit;
using static Freenet.Tests.JUnit;

namespace Freenet.Support.Tests;

public class SentTimeCacheTest {
    private static int CACHE_SIZE = 32;

    
    [Fact]
    public void TestMaxSize() {
        SentTimeCache c = NewCache();
        FillWithSequence(c);
        c.Sent(CACHE_SIZE + 1);
        assertEquals(c.Size(), CACHE_SIZE);
    }

    
    [Fact]
    public void TestQueryAndRemove() {
        SentTimeCache c = NewCache();
        FillWithSequence(c);
        for (int n = 1; n <= CACHE_SIZE; n++) {
            long t = c.QueryAndRemove(n);
            assertEquals(t, n);
            assertEquals(c.Size(), CACHE_SIZE - n);
        }
    }

    
    [Fact]
    public void TestFifo() {
        SentTimeCache c = NewCache();
        FillWithSequence(c);
        for (int n = 1; n <= CACHE_SIZE; n++) {
            c.Report(n + CACHE_SIZE, n + CACHE_SIZE);
            long t = c.QueryAndRemove(n);
            assertTrue(t < 0);
            assertEquals(c.Size(), CACHE_SIZE);
        }
        for (int n = 1; n <= CACHE_SIZE; n++) {
            long t = c.QueryAndRemove(n + CACHE_SIZE);
            assertEquals(t, n + CACHE_SIZE);
        }
    }

    
    private SentTimeCache NewCache() {
        SentTimeCache c = new SentTimeCache(CACHE_SIZE);
        assertEquals(c.Size(), 0);
        return c;
    }

    
    private void FillWithSequence(SentTimeCache c) {
        for (int n = 1; n <= CACHE_SIZE; n++) {
            c.Report(n, n);
        }
        assertEquals(c.Size(), CACHE_SIZE);
    }
}
