using Freenet.Compat;
using Freenet.Support;
using Xunit;
using static Freenet.Tests.JUnit;

namespace Freenet.Support.Tests;

public class SparseBitmapTest {
	[Fact]
	public void TestAdd() {
		SparseBitmap s = new SparseBitmap();

		s.Add(0, 1);
		assertTrue("Didn't contain 0->1 after adding range 0->1", s.Contains(0, 1));
		assertFalse("Contained 2 after adding range 0->1", s.Contains(2, 2));

		s.Add(3,3);
		assertFalse(s.Contains(2, 2));
		assertTrue(s.Contains(3, 3));
		assertFalse(s.Contains(4, 4));

		s.Add(0, 5);
		assertTrue(s.Contains(0, 5));

		s.Add(10, 15);
		assertTrue(s.Contains(0, 5));
		assertTrue(s.Contains(10, 15));

		try {
			s.Add(5, 0);
			fail("Didn't throw when adding range 5->0");
		} catch (ArgumentException e) {}

		assertTrue(s.Contains(0, 5));
		assertTrue(s.Contains(10, 15));
	}

	[Fact]
	public void TestClear() {
		SparseBitmap s = new SparseBitmap();
		s.Add(0, 2);
		assertTrue(s.Contains(1, 1));
		s.Clear();
		assertFalse(s.Contains(1, 1));
	}

	[Fact]
	public void TestRemove() {
		SparseBitmap s = new SparseBitmap();

		s.Add(0,4);
		s.Add(10, 14);
		assertTrue(s.Contains(0, 4));
		assertFalse(s.Contains(5, 9));
		assertTrue(s.Contains(10, 14));
		s.Remove(10, 11);
		assertTrue(s.Contains(0, 4));
		assertFalse(s.Contains(5, 11));
		assertTrue(s.Contains(12, 14));
		s.Remove(4, 4);
		assertTrue(s.Contains(0, 3));
		assertFalse(s.Contains(4, 11));
		assertTrue(s.Contains(12, 14));
		s.Remove(4,11);
		assertTrue(s.Contains(0, 3));
		assertFalse(s.Contains(4, 11));
		assertTrue(s.Contains(12, 14));
		s.Remove(3,12);
		assertTrue(s.Contains(0, 2));
		assertFalse(s.Contains(3, 12));
		assertTrue(s.Contains(13, 14));
	}

	[Fact]
	public void TestNotOverlapping() {
		for (int a = 0; a <= 20; a++) {
			for (int b = a; b <= 20; b++) {
				SparseBitmap s = new SparseBitmap();
				s.Add(-10, -1);
				s.Add(3, 10);
				s.Add(12, 12);
				s.Add(14, 16);
				s.Add(17, 17);
				s.Add(19, 22);

				assertEquals(6, s.NotOverlapping(-10, 22));
				int notOverlapping = s.NotOverlapping(a, b);
				int width = b - a + 1;
				int overlapping = width - notOverlapping;
				assertTrue((notOverlapping == 0) == s.Contains(a, b));
				s.Remove(a, b);
				assertFalse(s.Contains(a, b));
				assertEquals(width, s.NotOverlapping(a, b));
				assertEquals(6 + overlapping, s.NotOverlapping(-10, 22));
				s.Remove(a, b);
				assertFalse(s.Contains(a, b));
				assertEquals(width, s.NotOverlapping(a, b));
				assertEquals(6 + overlapping, s.NotOverlapping(-10, 22));
				s.Add(a, b);
				assertTrue(s.Contains(a, b));
				assertEquals(0, s.NotOverlapping(a, b));
				assertEquals(6 - notOverlapping, s.NotOverlapping(-10, 22));
				s.Add(a, b);
				assertTrue(s.Contains(a, b));
				assertEquals(0, s.NotOverlapping(a, b));
				assertEquals(6 - notOverlapping, s.NotOverlapping(-10, 22));
			}
		}
	}

	[Fact]
	public void TestContainsThrowsOnBadRange() {
		SparseBitmap s = new SparseBitmap();
		try {
			s.Contains(2, 1);
			fail();
		} catch (ArgumentException e) {
		}
	}

	[Fact]
	public void TestCombineBackwards() {
		SparseBitmap s = new SparseBitmap();
		s.Add(5, 10);
		s.Add(0, 5);

		var it = new JavaIterator<int[]>(s);
		assertTrue(it.HasNext());
		int[] range = it.Next();
		assertEquals(0, range[0]);
		assertEquals(10, range[1]);
		assertFalse(it.HasNext());
	}

	[Fact]
	public void TestCombineMiddle() {
		SparseBitmap s = new SparseBitmap();
		s.Add(10, 15);
		s.Add(0, 5);
		s.Add(5, 10);

		var it = new JavaIterator<int[]>(s);
		assertTrue(it.HasNext());
		int[] range = it.Next();
		assertEquals(0, range[0]);
		assertEquals(15, range[1]);
		assertFalse(it.HasNext());
	}

	[Fact]
	public void TestCombineAdjacent() {
		SparseBitmap s = new SparseBitmap();
		s.Add(10, 14);
		s.Add(0, 4);
		s.Add(5, 9);

		var it = new JavaIterator<int[]>(s);
		assertTrue(it.HasNext());
		int[] range = it.Next();
		assertEquals(0, range[0]);
		assertEquals(14, range[1]);
		assertFalse(it.HasNext());
	}

	[Fact]
	public void TestIteratorDoubleRemove() {
		SparseBitmap s = new SparseBitmap();
		s.Add(1, 2);
		s.Remove(0, 3);
	}
}
