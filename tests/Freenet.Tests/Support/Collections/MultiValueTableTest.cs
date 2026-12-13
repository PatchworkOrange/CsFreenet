using Freenet.Compat;
using Freenet.Support;
using Xunit;
using static Freenet.Tests.JUnit;

namespace Freenet.Support.Tests;

#pragma warning disable CS0618 // the deprecated methods are tested too
public class MultiValueTableTest
{
    private const int sampleKeyNumber = 100;
    private const int sampleMaxValueNumber = 3;
    private const int NON_EXISTING_KEY = -42;
    private readonly JavaRandom rnd = new(12345);

    // Insertion-ordered sample data, as the Java test's LinkedHashMap.
    private readonly List<KeyValuePair<int, List<object>>> sampleObjects = new();
    private MultiValueTable<int, object> multiValueTable;

    public MultiValueTableTest()
    {
        for (int i = 0; i < sampleKeyNumber; i++)
        {
            int n = 1 + rnd.NextInt(sampleMaxValueNumber);
            var values = new List<object>();
            for (int j = 0; j < n; j++) values.Add(new object());
            sampleObjects.Add(new KeyValuePair<int, List<object>>(i, values));
        }
        multiValueTable = new MultiValueTable<int, object>(sampleObjects.Count);
        foreach (var e in sampleObjects) multiValueTable.PutAll(e.Key, e.Value);
    }

    private static void AssertSameElements<T>(IEnumerable<T> expected, IEnumerable<T> actual) =>
        assertTrue(expected.OrderBy(x => x!.GetHashCode()).SequenceEqual(actual.OrderBy(x => x!.GetHashCode())));

    [Fact]
    public void FromThrowsExceptionWhenKeysAndValuesArrayParamsHaveDifferentSize() =>
        Assert.Throws<ArgumentException>(() => MultiValueTable<int, string>.From(new[] { 1, 2, 3 }, new[] { "one", "two" }));

    [Fact]
    public void TestFromMethodWithArrayParams()
    {
        int[] keys = { 1, 2, 3 };
        string[] values = { "one", "two", "three" };
        var table = MultiValueTable<int, string>.From(keys, values);
        assertEquals(3, table.KeySet().Count);
        for (int i = 0; i < keys.Length; i++) assertEquals(values[i], table.Get(keys[i]));
        assertArrayEquals(keys, table.KeySet().OrderBy(k => k).ToArray());
        AssertSameElements(values, table.Values());
    }

    [Fact]
    public void TestFromMethodWithVarArgParams()
    {
        var table = MultiValueTable<string, int>.From("key", 1, 2, 3);
        assertEquals(1, table.KeySet().Count);
        assertEquals("key", table.KeySet().First());
        assertTrue(new[] { 1, 2, 3 }.SequenceEqual(table.GetAllAsList("key")));
    }

    [Fact]
    public void TestPut()
    {
        var t = new MultiValueTable<int, string>();
        t.Put(1, "one");
        t.Put(1, "two");
        t.Put(3, "three");
        t.Put(4, "four");
        assertEquals(3, t.Size());
        assertEquals(2, t.CountAll(1));
        assertTrue(new[] { "one", "two" }.SequenceEqual(t.GetAllAsList(1)));
        assertTrue(new[] { "three" }.SequenceEqual(t.GetAllAsList(3)));
        assertTrue(new[] { "four" }.SequenceEqual(t.GetAllAsList(4)));
    }

    [Fact]
    public void TestPutAll()
    {
        var t = new MultiValueTable<int, string>();
        t.PutAll(1, new[] { "one", "two" });
        t.PutAll(2, new[] { "three", "four" });
        t.PutAll(2, new[] { "five", "six" });
        t.PutAll(3, Array.Empty<string>());
        assertTrue(new[] { "one", "two" }.SequenceEqual(t.GetAllAsList(1)));
        assertTrue(new[] { "three", "four", "five", "six" }.SequenceEqual(t.GetAllAsList(2)));
        assertEquals(0, t.GetAllAsList(3).Count);
    }

    [Fact]
    public void GetFirstReturnsNullForNonExistingKey() => assertNull(new MultiValueTable<int, object>().GetFirst(NON_EXISTING_KEY));

    [Fact]
    public void TestGetFirstAndGet()
    {
        foreach (var e in sampleObjects)
        {
            assertSame(e.Value[0], multiValueTable.GetFirst(e.Key));
            assertSame(e.Value[0], multiValueTable.Get(e.Key));
        }
    }

    [Fact]
    public void TestContainsKey()
    {
        assertFalse(multiValueTable.ContainsKey(NON_EXISTING_KEY));
        foreach (var e in sampleObjects) assertTrue(multiValueTable.ContainsKey(e.Key));
    }

    [Fact]
    public void TestContainsElement()
    {
        assertFalse(multiValueTable.ContainsElement(NON_EXISTING_KEY, new object()));
        foreach (var e in sampleObjects)
            foreach (object element in e.Value)
                assertTrue(multiValueTable.ContainsElement(e.Key, element));
    }

    [Fact]
    public void GetAllMethodReturnsEmptyEnumerationForNonExistentKey()
    {
        var elements = multiValueTable.GetAll(NON_EXISTING_KEY);
        assertNotNull(elements);
        assertFalse(elements.HasMoreElements());
    }

    private static int Count<T>(IEnumeration<T> e)
    {
        int c = 0;
        while (e.HasMoreElements())
        {
            e.NextElement();
            c++;
        }
        return c;
    }

    [Fact]
    public void GetAllMethodReturnsImmutableEnumeration()
    {
        var t = new MultiValueTable<int, object>();
        t.PutAll(1, new object[] { "one", "two" });
        var enumeration = t.GetAll(1);
        t.Put(1, "three");
        assertEquals(2, Count(enumeration));
    }

    [Fact]
    public void TestGetAll()
    {
        foreach (var e in sampleObjects)
        {
            var actual = multiValueTable.GetAll(e.Key);
            foreach (object element in e.Value)
            {
                assertTrue(actual.HasMoreElements());
                assertSame(element, actual.NextElement());
            }
            assertFalse(actual.HasMoreElements());
        }
    }

    [Fact]
    public void TestGetAllAsListAndIterateAll()
    {
        foreach (var e in sampleObjects)
        {
            assertTrue(e.Value.SequenceEqual(multiValueTable.GetAllAsList(e.Key)));
            assertTrue(e.Value.SequenceEqual(multiValueTable.IterateAll(e.Key)));
            assertEquals(e.Value.Count, multiValueTable.CountAll(e.Key));
            assertArrayEquals(e.Value.ToArray(), multiValueTable.GetArray(e.Key)!);
            assertTrue(e.Value.SequenceEqual((List<object>)multiValueTable.GetSync(e.Key)!));
        }
        assertEquals(0, multiValueTable.CountAll(NON_EXISTING_KEY));
        assertNull(new MultiValueTable<int, object>().GetArray(1));
        assertNull(new MultiValueTable<string, object>().GetSync("notExistingKey"));
    }

    [Fact]
    public void GetAllAsListMethodReturnsImmutableCollection()
    {
        var t = new MultiValueTable<int, object>();
        t.PutAll(1, new object[] { "one", "two" });
        var list = t.GetAllAsList(1);
        t.Put(1, "three");
        assertEquals(2, list.Count);
        Assert.Throws<NotSupportedException>(() => ((IList<object>)list).Add("four"));
        assertEquals(3, t.GetAllAsList(1).Count);
    }

    [Fact]
    public void TestRemove()
    {
        multiValueTable.Remove(NON_EXISTING_KEY);
        foreach (var e in sampleObjects) multiValueTable.Remove(e.Key);
        assertTrue(multiValueTable.IsEmpty());
    }

    [Fact]
    public void TestIsEmptyAndClear()
    {
        assertTrue(new MultiValueTable<int, object>().IsEmpty());
        assertFalse(multiValueTable.IsEmpty());
        multiValueTable.Clear();
        assertTrue(multiValueTable.IsEmpty());
        var t = new MultiValueTable<int, string>();
        t.Put(1, "one");
        t.Clear();
        assertNull(t.GetFirst(1));
    }

    [Fact]
    public void RemoveElementEdgeCases()
    {
        var t = new MultiValueTable<int, string>();
        t.Put(1, "one");
        assertFalse(t.RemoveElement(NON_EXISTING_KEY, "one"));
        assertFalse(t.RemoveElement(1, "two"));
        assertEquals("one", t.GetFirst(1));
        assertFalse(new MultiValueTable<int, string>().RemoveElement(1, "one"));
    }

    [Fact]
    public void TestRemoveElement()
    {
        foreach (var e in sampleObjects)
            foreach (object element in e.Value)
                assertTrue(multiValueTable.RemoveElement(e.Key, element));
        assertTrue(multiValueTable.IsEmpty());
    }

    [Fact]
    public void RemoveElementRemovesOnlyFirstElement()
    {
        var t = new MultiValueTable<int, string>();
        t.PutAll(1, new[] { "one", "two", "two", "two", "three" });
        assertTrue(t.RemoveElement(1, "two"));
        assertTrue(new[] { "one", "two", "two", "three" }.SequenceEqual(t.Values()));
    }

    [Fact]
    public void RemoveElementDoesNotAffectPreviouslyReturnedValues()
    {
        var initial = new[] { "one", "two", "three" };
        var t = new MultiValueTable<int, string>();
        t.PutAll(1, initial);
        var values = t.GetAllAsList(1);
        t.RemoveElement(1, "two");
        assertTrue(initial.SequenceEqual(values));
    }

    [Fact]
    public void KeysAndKeySet()
    {
        var t = new MultiValueTable<int, string>();
        assertFalse(t.Keys().HasMoreElements());
        assertEquals(0, t.KeySet().Count);
        t.Put(1, "one");
        t.Put(2, "two");
        var enumeration = t.Keys();
        var keys = t.KeySet();
        t.Put(3, "three");
        assertEquals(2, Count(enumeration));
        assertEquals(2, keys.Count);
        assertEquals(3, t.KeySet().Count);
    }

    [Fact]
    public void TestKeys()
    {
        var expected = sampleObjects.Select(e => e.Key).ToHashSet();
        var keys = multiValueTable.Keys();
        while (keys.HasMoreElements()) assertTrue(expected.Remove(keys.NextElement()));
        assertEquals(0, expected.Count);
        assertTrue(sampleObjects.Select(e => e.Key).ToHashSet().SetEquals(multiValueTable.KeySet()));
    }

    [Fact]
    public void TestElementsAndValues()
    {
        var expected = new HashSet<object>(sampleObjects.SelectMany(e => e.Value), ReferenceEqualityComparer.Instance);
        var elements = multiValueTable.Elements();
        while (elements.HasMoreElements()) assertTrue(expected.Remove(elements.NextElement()));
        assertEquals(0, expected.Count);
        AssertSameElements(sampleObjects.SelectMany(e => e.Value), multiValueTable.Values());
    }

    [Fact]
    public void ElementsAndValuesAreSnapshots()
    {
        var t = new MultiValueTable<int, object>();
        t.PutAll(1, new object[] { "one", "two" });
        var enumeration = t.Elements();
        var values = t.Values();
        t.Put(3, "three");
        assertEquals(2, Count(enumeration));
        assertEquals(2, values.Count);
        Assert.Throws<NotSupportedException>(() => ((IList<object>)values).RemoveAt(1));
        assertEquals(3, t.Values().Count);
    }

    [Fact]
    public void TestEntrySet()
    {
        var keys = new HashSet<int>();
        foreach (var entry in multiValueTable.EntrySet())
        {
            var sample = sampleObjects.Single(e => e.Key == entry.Key);
            keys.Add(entry.Key);
            assertTrue(sample.Value.SequenceEqual(entry.Value));
        }
        assertEquals(sampleKeyNumber, keys.Count);
    }

    [Fact]
    public void EntrySetIsASnapshot()
    {
        var t = new MultiValueTable<int, object>();
        t.PutAll(1, new object[] { "one", "two" });
        t.PutAll(2, new object[] { "three", "four" });
        var entries = t.EntrySet();
        t.Put(3, "three");
        assertEquals(2, entries.Count);
        foreach (var entry in entries) Assert.Throws<NotSupportedException>(() => ((IList<object>)entry.Value).RemoveAt(0));
        assertEquals(3, t.EntrySet().Count);
        assertEquals(5, t.Values().Count);
    }

    [Fact]
    public void TestDifferentKeysSameElement()
    {
        var t = new MultiValueTable<object, object>();
        for (int i = 0; i < 2; i++) t.Put(new object(), "sampleValue");
        assertEquals(2, t.KeySet().Count);
        assertEquals(2, t.KeySet().Sum(k => t.CountAll(k)));
    }

    [Fact]
    public void InvokeToString()
    {
        var t = new MultiValueTable<int, string>();
        t.Put(1, "one");
        t.Put(2, "two");
        t.PutAll(3, new[] { "three", "tres" });
        string str = t.ToString();
        foreach (string token in new[] { "1", "one", "2", "two", "3", "three", "tres" }) assertTrue(str.Contains(token));
    }

    [Fact]
    public void ConcurrentPutsAreNotLost()
    {
        var t = new MultiValueTable<int, int>();
        Parallel.For(0, 8, w =>
        {
            for (int i = 0; i < 1000; i++) t.Put(i % 10, w * 1000 + i);
        });
        assertEquals(8000, t.Values().Count);
    }
}
