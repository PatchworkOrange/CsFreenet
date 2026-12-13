using Freenet.Compat;
using Freenet.Support;
using Xunit;
using static Freenet.Tests.JUnit;

namespace Freenet.Support.Tests;

public class RandomArrayIteratorTest {
    private static int NUM_ELEMENTS = 100;

    private RandomArrayIterator<int> iter;

    public RandomArrayIteratorTest() {
        int[] objects = new int[NUM_ELEMENTS];
        for (int i = 0; i < NUM_ELEMENTS; i++) {
            objects[i] = i;
        }
        iter = new RandomArrayIterator<int>(objects);
    }

    
    [Fact]
    public void TestReset() {
        TestDefaultOrder();
        iter.Reset(null);
        TestDefaultOrder();
        iter.Reset(new JavaRandom(0));
        int[] order = new int[NUM_ELEMENTS];
        for (int i = NUM_ELEMENTS; iter.HasNext(); i--) {
            int next = iter.Next();
            assertEquals(order[next], 0);
            order[next] = i;
        }
        bool defaultOrder = true;
        for (int i = 0; i < NUM_ELEMENTS; i++) {
            if (NUM_ELEMENTS - i != order[i]) {
                defaultOrder = false;
                break;
            }
        }
        assertFalse(defaultOrder);
        iter.Reset(null);
        for (int i = NUM_ELEMENTS; iter.HasNext(); i--) {
            int next = iter.Next();
            assertEquals(order[next], i);
        }
    }

    
    [Fact]
    public void TestDefaultOrder() {
        for (int i = 0; i < NUM_ELEMENTS; i++) {
            assertTrue(iter.HasNext());
            assertEquals((int)iter.Next(), i);
        }
        assertFalse(iter.HasNext());
    }

    
    [Fact]
    public void TestNoSuchElement() {
        TestDefaultOrder();
        assertFalse(iter.HasNext());
        try {
            iter.Next();
            fail();
        } catch(InvalidOperationException expected) {
            assertFalse(iter.HasNext());
        }
    }

    
    [Fact]
    public void TestReadonly() {
        for (int i = 0; i < NUM_ELEMENTS; i++) {
            iter.Next();
            try {
                iter.Remove();
                fail();
            } catch (NotSupportedException expected) {
            }
        }
        iter.Reset(null);
        TestDefaultOrder();
    }
}
