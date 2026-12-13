using Freenet.Compat;
using Freenet.Support;
using Xunit;
using static Freenet.Tests.JUnit;

namespace Freenet.Support.Tests;

public class SortedIntSetTest {
    private static int[] SORTED_UNIQUE = new int[] {
         1, 2,  4, 5, 6, 7, 8, 9, 10,  12, 13, 14, 15 
    };
    private static int[] NOT_IN_SET = new int[] {
        0, 3, 11, 16
    };
    
    private JavaRandom r = new JavaRandom(0);

    [Fact]
    public void TestPush() {
        int[] shuffled = Shuffle(SORTED_UNIQUE);
        SortedIntSet s = new SortedIntSet();
        for (int i = 0; i < shuffled.Length; i++) {
            assertTrue(s.Push(shuffled[i]));
            int[] sortedPrefix = Java.ArraysCopyOf(shuffled, i + 1);
            Array.Sort(sortedPrefix);
            assertTrue(Java.ArraysEquals(s.ToIntArray(), sortedPrefix));
            assertFalse(s.Push(shuffled[i]));
            assertTrue(Java.ArraysEquals(s.ToIntArray(), sortedPrefix));
        }
    }

    [Fact]
    public void TestAdd() {
        int[] shuffled = Shuffle(SORTED_UNIQUE);
        SortedIntSet s = new SortedIntSet();
        for (int i = 0; i < shuffled.Length; i++) {
            s.Add(shuffled[i]);
            int[] sortedPrefix = Java.ArraysCopyOf(shuffled, i + 1);
            Array.Sort(sortedPrefix);
            assertTrue(Java.ArraysEquals(s.ToIntArray(), sortedPrefix));
            try {
                s.Add(shuffled[i]);
                fail("add() returned despite element already added");
            } catch (ArgumentException e) {
            }
            assertTrue(Java.ArraysEquals(s.ToIntArray(), sortedPrefix));
        }
    }

    [Fact]
    public void TestRemove() {
        int[] shuffled = Shuffle(SORTED_UNIQUE);
        SortedIntSet s = new SortedIntSet(SORTED_UNIQUE);
        for (int i = shuffled.Length - 1; i >= 0; i--) {
            assertTrue(s.Remove(shuffled[i]));
            int[] sortedPrefix = Java.ArraysCopyOf(shuffled, i);
            Array.Sort(sortedPrefix);
            assertTrue(Java.ArraysEquals(s.ToIntArray(), sortedPrefix));
            assertFalse(s.Remove(shuffled[i]));
            foreach (int x in NOT_IN_SET) {
                assertFalse(s.Remove(x));
            }
            assertTrue(Java.ArraysEquals(s.ToIntArray(), sortedPrefix));
        }
    }

    [Fact]
    public void TestContains() {
        int[] shuffled = Shuffle(SORTED_UNIQUE);
        SortedIntSet s = new SortedIntSet();
        foreach (int x in shuffled) {
            assertFalse(s.Contains(x));
            s.Add(x);
            assertTrue(s.Contains(x));
        }
        shuffled = Shuffle(SORTED_UNIQUE);
        foreach (int x in shuffled) {
            assertTrue(s.Contains(x));
            s.Remove(x);
            assertFalse(s.Contains(x));
        }
    }

    private int[] Shuffle(int[] data) {
        int[] result = Java.ArraysCopyOf(data, data.Length);
        for (int i = 0; i < result.Length; i++) {
            int j = r.NextInt(result.Length - i);
            int t = result[i];
            result[i] = result[j];
            result[j] = t;
        }
        return result;
    }
}
