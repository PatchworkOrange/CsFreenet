using Freenet.Compat;
using Freenet.Support;
using Xunit;
using static Freenet.Tests.JUnit;

namespace Freenet.Support.Tests;

public class TimeSortedHashtableTest {
	[Fact]
	public void TestAddRemove() {
		TimeSortedHashtable<string> tsh = new TimeSortedHashtable<string>();

		assertFalse(tsh.ContainsValue("KEY1"));
		assertEquals(0, tsh.CountValuesAfter(0));
		assertEquals(0, tsh.Size());
		
		tsh.Push("KEY1", 100);
		assertEquals(1, tsh.CountValuesAfter(0));
		assertEquals(1, tsh.Size());
		assertEquals(1, tsh.CountValuesAfter(99));
		assertEquals(0, tsh.CountValuesAfter(100));
		assertEquals(0, tsh.CountValuesAfter(101));
		assertTrue(tsh.ContainsValue("KEY1"));

		tsh.Push("KEY2", 100);
		assertEquals(2, tsh.CountValuesAfter(0));
		assertEquals(2, tsh.Size());
		assertEquals(0, tsh.CountValuesAfter(100));
		assertEquals(0, tsh.CountValuesAfter(101));
		assertTrue(tsh.ContainsValue("KEY1"));
		assertTrue(tsh.ContainsValue("KEY2"));

		tsh.Push("KEY3", 300);
		assertEquals(3, tsh.CountValuesAfter(0));
		assertEquals(3, tsh.Size());
		assertEquals(1, tsh.CountValuesAfter(100));
		assertEquals(1, tsh.CountValuesAfter(101));
		assertTrue(tsh.ContainsValue("KEY1"));
		assertTrue(tsh.ContainsValue("KEY2"));
		assertTrue(tsh.ContainsValue("KEY3"));

		tsh.Push("KEY1", 200);
		assertEquals(3, tsh.CountValuesAfter(0));
		assertEquals(3, tsh.Size());
		assertEquals(2, tsh.CountValuesAfter(100));
		assertEquals(2, tsh.CountValuesAfter(101));
		assertTrue(tsh.ContainsValue("KEY1"));
		assertTrue(tsh.ContainsValue("KEY2"));
		assertTrue(tsh.ContainsValue("KEY3"));
		
		assertTrue(tsh.RemoveValue("KEY1"));
		assertEquals(2, tsh.CountValuesAfter(0));
		assertEquals(2, tsh.Size());
		assertEquals(1, tsh.CountValuesAfter(100));
		assertEquals(1, tsh.CountValuesAfter(101));
		assertFalse(tsh.ContainsValue("KEY1"));
		assertTrue(tsh.ContainsValue("KEY2"));
		assertTrue(tsh.ContainsValue("KEY3"));
		
		tsh.RemoveBefore(105);
		assertEquals(1, tsh.CountValuesAfter(0));
		assertEquals(1, tsh.Size());
		assertEquals(1, tsh.CountValuesAfter(100));
		assertEquals(1, tsh.CountValuesAfter(101));
		assertFalse(tsh.ContainsValue("KEY1"));
		assertFalse(tsh.ContainsValue("KEY2"));
		assertTrue(tsh.ContainsValue("KEY3"));
	}

	[Fact]
	public void TestAddRemoveTS() {
		TimeSortedHashtable<string> tsh = new TimeSortedHashtable<string>();
		
		tsh.Push("KEY1", 100);  // 100=KEY1
		tsh.Push("KEY2", 100);  // 100=KEY1, 100=KEY2
		tsh.Push("KEY3", 300);  // 100=KEY1, 100=KEY2, 300=KEY3
		tsh.Push("KEY1", 200);  // 100=KEY2, 200=KEY1, 300=KEY3
		tsh.RemoveBefore(105);  // 200=KEY1, 300=KEY3
		

		assertEquals(2, tsh.Size());
		assertEquals(2, tsh.CountValuesAfter(0));
		assertEquals(2, tsh.CountValuesAfter(100));
		assertEquals(1, tsh.CountValuesAfter(201));
		assertEquals(0, tsh.CountValuesAfter(301));
		assertTrue(tsh.ContainsValue("KEY1"));
		assertFalse(tsh.ContainsValue("KEY2"));
		assertTrue(tsh.ContainsValue("KEY3"));

		assertEquals(200, tsh.GetTime("KEY1"));
		assertEquals(-1, tsh.GetTime("KEY2"));
		assertEquals(300, tsh.GetTime("KEY3"));
	}

	[Fact]
	public void TestBeforeInclusive() {
		TimeSortedHashtable<string> tsh = new TimeSortedHashtable<string>();

		tsh.Push("KEY1", 100); // 100=KEY1
		tsh.Push("KEY2", 100); // 100=KEY1, 100=KEY2
		tsh.Push("KEY3", 300); // 100=KEY1, 100=KEY2, 300=KEY3
		tsh.RemoveBefore(100);
		
		assertEquals(1, tsh.Size());
	}

	[Fact]
	public void TestPairs() {
		TimeSortedHashtable<string> tsh = new TimeSortedHashtable<string>();

		tsh.Push("KEY1", 100); // 100=KEY1
		tsh.Push("KEY2", 100); // 100=KEY1, 100=KEY2
		tsh.Push("KEY3", 300); // 100=KEY1, 100=KEY2, 300=KEY3

		object[] p = tsh.PairsAfter(-1, new string[3]);
		assertEquals(100, (long) ((long[]) p[1])[0]);
		assertEquals("KEY1", ((string[]) p[0])[0]);
		assertEquals(100, (long) ((long[]) p[1])[1]);
		assertEquals("KEY2", ((string[]) p[0])[1]);
		assertEquals(300, (long) ((long[]) p[1])[2]);
		assertEquals("KEY3", ((string[]) p[0])[2]);

		tsh.Push("KEY1", 200); // 100=KEY2, 200=KEY1, 300=KEY3
		p = tsh.PairsAfter(-1, new string[3]);
		assertEquals(100, (long) ((long[]) p[1])[0]);
		assertEquals("KEY2", ((string[]) p[0])[0]);
		assertEquals(200, (long) ((long[]) p[1])[1]);
		assertEquals("KEY1", ((string[]) p[0])[1]);
		assertEquals(300, (long) ((long[]) p[1])[2]);
		assertEquals("KEY3", ((string[]) p[0])[2]);

		tsh.RemoveBefore(105); // 200=KEY1, 300=KEY3
		p = tsh.PairsAfter(-1, new string[2]);
		assertEquals(200, (long) ((long[]) p[1])[0]);
		assertEquals("KEY1", ((string[]) p[0])[0]);
		assertEquals(300, (long) ((long[]) p[1])[1]);
		assertEquals("KEY3", ((string[]) p[0])[1]);
	}
}
