using Freenet.Compat;
using Freenet.Support;
using Xunit;
using static Freenet.Tests.JUnit;

namespace Freenet.Support.Tests;

public class ListUtilsTest {

	[Fact]
	public void TestRemoveByObject() {
		List<int?> list = new List<int?>();
		for(int i = 0; i < 10; i++)
			list.Add(i);
		assertEquals(list.Count, 10);
		{
			int oldSize = list.Count;
			assertFalse(ListUtils.RemoveBySwapLast(list, (object)(oldSize+1)));
			assertEquals(list.Count, oldSize);
		}
		for(int i = 0; i < list.Count; i++)
			assertEquals(list[i], (i));
		{
			int oldSize = list.Count;
			int? oldTop = list[oldSize-1];
			assertTrue(ListUtils.RemoveBySwapLast(list, oldTop));
			assertFalse(list.Contains(oldTop));
			assertEquals(list.Count, oldSize-1);
		}
		for(int i = 0; i < list.Count; i++)
			assertEquals(list[i], (i));
		{
			int oldSize = list.Count;
			int? oldFirst = list[0];
			int? oldTop = list[oldSize-1];
			assertTrue(ListUtils.RemoveBySwapLast(list, oldFirst));
			assertFalse(list.Contains(oldFirst));
			assertEquals(list.Count, oldSize-1);
			assertEquals(list[0], oldTop);
			for(int i = 1; i < list.Count; i++)
				assertEquals(list[i], (i));
		}
	}
	[Fact]
	public void TestRemoveByIndex() {
		List<int?> list = new List<int?>();
		for(int i = 0; i < 10; i++)
			list.Add(i);
		assertEquals(list.Count, 10);
		{
			int oldSize = list.Count;
			int? oldTop = list[oldSize-1];
			assertEquals(ListUtils.RemoveBySwapLast(list, oldSize-1), oldTop);
			assertEquals(list.Count, oldSize-1);
			assertFalse(list.Contains(oldTop));
		}
		for(int i = 0; i < list.Count; i++)
			assertEquals(list[i], (i));
		{
			int oldSize = list.Count;
			int? oldFirst = list[0];
			int? oldTop = list[oldSize-1];
			assertEquals(ListUtils.RemoveBySwapLast(list, 0), oldTop);
			assertFalse(list.Contains(oldFirst));
			assertEquals(list.Count, oldSize-1);
			assertEquals(list[0], oldTop);
		}
		for(int i = 1; i < list.Count; i++)
			assertEquals(list[i], (i));
	}

	private class NotRandomAlwaysTop : JavaRandom {
		public override int NextInt(int top) {
				return top - 1;
			}
	}
	private class NotRandomAlwaysZero : JavaRandom {
		public override int NextInt(int top) {
				return 0;
			}
	}
	[Fact]
	public void TestRemoveByRandom() {
		List<int?> list = new List<int?>();
		JavaRandom rand = new JavaRandom();
		for(int i = 0; i < 10; i++)
			list.Add(i);
		ListUtils.RandomRemoveResult<int?> res;
		for(int i = 0; i < 10; i++) {
			assertEquals(list.Count, 10-i);
			int? oldTop = list[list.Count-1];
			assertNotNull(oldTop);
			res = ListUtils.RemoveRandomBySwapLast(rand, list);
			assertNotNull(res);
			assertEquals(list.Count, 10-i-1);
			assertFalse(list.Contains(res.removed));
			assertTrue(res.removed.Equals(res.moved) || list.Contains(res.moved));
		}
		assertNull(ListUtils.RemoveRandomBySwapLast(rand, list));
		assertEquals(list.Count, 0);

		for(int i = 0; i < 10; i++)
			list.Add(i);
		assertEquals(list.Count, 10);

		rand = new NotRandomAlwaysTop();
		assertEquals(rand.NextInt(1000), 999);
		assertEquals(rand.NextInt(100), 99);
		assertEquals(rand.NextInt(10), 9);
		{
			int oldSize = list.Count;
			int? oldTop = list[oldSize-1];
			res = ListUtils.RemoveRandomBySwapLast(rand, list);
			assertEquals(list.Count, oldSize-1);
			assertNotNull(res);
			assertEquals(res.moved, oldTop);
			assertEquals(res.moved, res.removed);
		}
		for(int i = 0; i < list.Count; i++)
			assertEquals(list[i], (i));

		rand = new NotRandomAlwaysZero();
		assertEquals(rand.NextInt(1000), 0);
		assertEquals(rand.NextInt(100), 0);
		assertEquals(rand.NextInt(10), 0);
		{
			int oldSize = list.Count;
			int? oldFirst = list[0];
			int? oldTop = list[oldSize-1];
			res = ListUtils.RemoveRandomBySwapLast(rand, list);
			assertEquals(list.Count, oldSize-1);
			assertNotNull(res);
			assertEquals(res.removed, oldFirst);
			assertEquals(res.moved, oldTop);
			assertEquals(list[0], oldTop);
		}
		for(int i = 1; i < list.Count; i++)
			assertEquals(list[i], (i));
	}

	[Fact]
	public void TestRemoveByRandomSimple() {
		List<int?> list = new List<int?>();
		JavaRandom rand = new JavaRandom();
		for(int i = 0; i < 10; i++)
			list.Add(i);
		int? res;
		for(int i = 0; i < 10; i++) {
			assertEquals(list.Count, 10-i);
			int? oldTop = list[list.Count-1];
			assertNotNull(oldTop);
			res = ListUtils.RemoveRandomBySwapLastSimple(rand, list);
			assertNotNull(res);
			assertEquals(list.Count, 10-i-1);
			assertFalse(list.Contains(res));
		}
		assertNull(ListUtils.RemoveRandomBySwapLastSimple(rand, list));
		assertEquals(list.Count, 0);

		for(int i = 0; i < 10; i++)
			list.Add(i);

		rand = new NotRandomAlwaysTop();
		assertEquals(rand.NextInt(1000), 999);
		assertEquals(rand.NextInt(100), 99);
		assertEquals(rand.NextInt(10), 9);

		assertEquals(list.Count, 10);
		{
			int oldSize = list.Count;
			int? oldTop = list[oldSize-1];
			res = ListUtils.RemoveRandomBySwapLastSimple(rand, list);
			assertEquals(list.Count, oldSize-1);
			assertNotNull(res);
			assertEquals(res, oldTop);
		}
		for(int i = 0; i < list.Count; i++)
			assertEquals(list[i], (i));

		rand = new NotRandomAlwaysZero();
		assertEquals(rand.NextInt(1000), 0);
		assertEquals(rand.NextInt(100), 0);
		assertEquals(rand.NextInt(10), 0);
		{
			int oldSize = list.Count;
			int? oldFirst = list[0];
			int? oldTop = list[oldSize-1];
			res = ListUtils.RemoveRandomBySwapLastSimple(rand, list);
			assertEquals(list.Count, oldSize-1);
			assertNotNull(res);
			assertEquals(res, oldFirst);
			assertEquals(list[0], oldTop);
		}
		for(int i = 1; i < list.Count; i++)
			assertEquals(list[i], (i));
	}
}
