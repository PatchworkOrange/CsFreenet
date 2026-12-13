using Freenet.Compat;
using Freenet.Support;
using Xunit;
using static Freenet.Tests.JUnit;

namespace Freenet.Support.Tests;

public class DoublyLinkedListImplTest {
	private sealed class T : DoublyLinkedListImpl<T>.Item {
		internal int value;
		internal bool isClone;

		internal T(int v) {
			value = v;
		}

		public T Clone() {
			T c = new T(value);
			c.isClone = true;
			return c;
		}

		public override string ToString() => isClone ? "[" + value + "]" : "(" + value + ")";

		internal void AssertV(int v) => assertEquals(v, value);

		public override bool Equals(object? o) => o is T t && t.value == value && t.isClone == isClone;

		public override int GetHashCode() => value;
	}

	[Fact]
	public void TestForwardPushPop() {
		DoublyLinkedListImpl<T> list = new DoublyLinkedListImpl<T>();
		list.Push(new T(0));
		list.Push(new T(1));
		list.Push(new T(2));
		list.Push(new T(3));

		assertFalse("isEmpty()", list.IsEmpty());
		list.Pop().AssertV(3);
		assertFalse("isEmpty()", list.IsEmpty());
		list.Pop().AssertV(2);
		assertFalse("isEmpty()", list.IsEmpty());
		list.Push(new T(4));
		list.Push(new T(5));

		list.Pop().AssertV(5);
		assertFalse("isEmpty()", list.IsEmpty());
		list.Pop().AssertV(4);
		assertFalse("isEmpty()", list.IsEmpty());
		list.Pop().AssertV(1);
		assertFalse("isEmpty()", list.IsEmpty());
		list.Pop().AssertV(0);

		assertTrue("isEmpty()", list.IsEmpty());
		assertNull("pop()", list.Pop());
	}

	[Fact]
	public void TestForwardShiftUnshift() {
		DoublyLinkedListImpl<T> list = new DoublyLinkedListImpl<T>();
		list.Unshift(new T(0));
		list.Unshift(new T(1));
		list.Unshift(new T(2));
		list.Unshift(new T(3));

		assertFalse("isEmpty()", list.IsEmpty());
		list.Shift().AssertV(3);
		assertFalse("isEmpty()", list.IsEmpty());
		list.Shift().AssertV(2);
		assertFalse("isEmpty()", list.IsEmpty());
		list.Unshift(new T(4));
		list.Unshift(new T(5));

		list.Shift().AssertV(5);
		assertFalse("isEmpty()", list.IsEmpty());
		list.Shift().AssertV(4);
		assertFalse("isEmpty()", list.IsEmpty());
		list.Shift().AssertV(1);
		assertFalse("isEmpty()", list.IsEmpty());
		list.Shift().AssertV(0);

		assertTrue("isEmpty()", list.IsEmpty());
		assertNull("shift()", list.Shift());
	}

	[Fact]
	public void TestClearSize() {
		DoublyLinkedListImpl<T> list = new DoublyLinkedListImpl<T>();
		list.Unshift(new T(0));
		list.Unshift(new T(1));
		list.Unshift(new T(2));
		list.Unshift(new T(3));

		assertEquals("size()", 4, list.Size());
		assertFalse("isEmpty()", list.IsEmpty());
		list.Shift().AssertV(3);
		assertEquals("size()", 3, list.Size());
		assertFalse("isEmpty()", list.IsEmpty());
		list.Shift().AssertV(2);
		assertEquals("size()", 2, list.Size());
		assertFalse("isEmpty()", list.IsEmpty());

		list.Clear();

		assertEquals("size()", 0, list.Size());
		assertTrue("isEmpty()", list.IsEmpty());
		list.Unshift(new T(4));
		list.Unshift(new T(5));
		assertEquals("size()", 2, list.Size());
		assertFalse("isEmpty()", list.IsEmpty());

		list.Shift().AssertV(5);
		list.Shift().AssertV(4);

		assertEquals("size()", 0, list.Size());
		assertTrue("isEmpty()", list.IsEmpty());
	}

	[Fact]
	public void TestShiftN() {
		DoublyLinkedListImpl<T> list = new DoublyLinkedListImpl<T>();

		for (int i = 0; i < 5; i++) {
			list.Push(new T(i));
		}

		IDoublyLinkedList<T> list2 = list.Shift(2);
		assertEquals("list2.Size()", 2, list2.Size());
		list2.Shift().AssertV(0);
		list2.Shift().AssertV(1);
		assertTrue("list2.IsEmpty()", list2.IsEmpty());

		assertEquals("list.Size()", 3, list.Size());
		list.Shift().AssertV(2);

		list2 = list.Shift(20);
		assertTrue("list.IsEmpty()", list.IsEmpty());
		list2.Shift().AssertV(3);
		list2.Shift().AssertV(4);
		assertTrue("list2.IsEmpty()", list2.IsEmpty());

		list2 = list.Shift(20);
		assertTrue("list2.IsEmpty()", list2.IsEmpty());
	}

	[Fact]
	public void TestPopN() {
		DoublyLinkedListImpl<T> list = new DoublyLinkedListImpl<T>();

		for (int i = 0; i < 5; i++) {
			list.Unshift(new T(i));
		}

		IDoublyLinkedList<T> list2 = list.Pop(2);
		assertEquals("list2.Size()", 2, list2.Size());
		list2.Pop().AssertV(0);
		list2.Pop().AssertV(1);
		assertTrue("list2.IsEmpty()", list2.IsEmpty());

		assertEquals("list.Size()", 3, list.Size());
		list.Pop().AssertV(2);

		list2 = list.Pop(20);
		assertTrue("list.IsEmpty()", list.IsEmpty());
		list2.Pop().AssertV(3);
		list2.Pop().AssertV(4);
		assertTrue("list2.IsEmpty()", list2.IsEmpty());

		list2 = list.Pop(20);
		assertTrue("list2.IsEmpty()", list2.IsEmpty());
	}

	[Fact]
	public void TestHeadTail() {
		DoublyLinkedListImpl<T> list = new DoublyLinkedListImpl<T>();

		assertNull("head() == null", list.Head());
		assertNull("tail() == null", list.Tail());

		T[] array = new T[5];
		for (int i = 0; i < 5; i++) {
			array[i] = new T(i);
			list.Push(array[i]);
		}

		assertTrue("head() == 0", array[0] == list.Head());
		assertTrue("tail() == 4", array[4] == list.Tail());

		list.Shift();
		assertTrue("head() == 1", array[1] == list.Head());
		assertTrue("tail() == 4", array[4] == list.Tail());

		list.Pop();
		assertTrue("head() == 1", array[1] == list.Head());
		assertTrue("tail() == 3", array[3] == list.Tail());

		list.Clear();

		assertNull("head() == null", list.Head());
		assertNull("tail() == null", list.Tail());
	}

	[Fact]
	public void TestIternator() {
		DoublyLinkedListImpl<T> list = new DoublyLinkedListImpl<T>();
		T[] array = new T[5];

		for (int i = 0; i < 5; i++) {
			array[i] = new T(i);
			list.Push(array[i]);
		}
		T h = list.Head();
		for (int i = 0; i < 5; i++) {
			assertEquals("manual iternate, forward", array[i], h);
			assertEquals("hasNext()", i != 4, list.HasNext(h));
			assertEquals("hasPrev()", i != 0, list.HasPrev(h));

			h.AssertV(i);

			h = list.Next(h);
		}
		assertEquals("h==null", null, h);
		T t = list.Tail();
		for (int i = 4; i >= 0; i--) {
			assertEquals("manual iternate, reverse", array[i], t);
			assertEquals("hasNext()", i != 4, list.HasNext(t));
			assertEquals("hasPrev()", i != 0, list.HasPrev(t));

			t.AssertV(i);

			t = list.Prev(t);
		}
		assertNull("t==null", t);

		IEnumeration<T> e = list.Elements();
		for (int i = 0; i < 5; i++) {
			assertTrue("hasMoreElements()", e.HasMoreElements());

			T n = e.NextElement();
			n.AssertV(i);

			assertEquals("hasMoreElements()", i != 4, e.HasMoreElements());
		}
		try {
			e.NextElement();
			fail("NoSuchElementException");
		} catch (InvalidOperationException) {
		}
	}

	[Fact]
	public void TestRandomRemovePush() {
		DoublyLinkedListImpl<T> list = new DoublyLinkedListImpl<T>();
		T[] array = new T[5];

		for (int i = 0; i < 5; i++) {
			array[i] = new T(i);
			list.Push(array[i]);
		}

		assertTrue(list.Remove(array[3]) == array[3]);
		list.Push(array[3]);
		assertNull(list.Remove(new T(-1)));
		assertNull(list.Remove(new T(2)));

		list.Shift().AssertV(0);
		list.Shift().AssertV(1);
		list.Shift().AssertV(2);
		list.Shift().AssertV(4);
		list.Shift().AssertV(3);

		assertNull(list.Remove(new T(-1)));
	}

	[Fact]
	public void TestRandomShiftPush() {
		DoublyLinkedListImpl<T> list = new DoublyLinkedListImpl<T>();
		list.Push(new T(0));
		list.Push(new T(1));
		list.Unshift(new T(2));
		list.Push(new T(3));
		list.Unshift(new T(4));
		list.Unshift(new T(5));

		list.Shift().AssertV(5);
		list.Pop().AssertV(3);
		list.Pop().AssertV(1);
		list.Pop().AssertV(0);
		list.Shift().AssertV(4);
		list.Shift().AssertV(2);
	}

	[Fact]
	public void TestRandomInsert() {
		DoublyLinkedListImpl<T> list = new DoublyLinkedListImpl<T>();
		T[] array = new T[5];

		for (int i = 0; i < 5; i++) {
			array[i] = new T(i);
			list.Push(array[i]);
		}

		list.InsertPrev(array[0], new T(100));
		list.InsertPrev(array[2], new T(102));
		list.InsertNext(array[4], new T(104));
		list.InsertNext(array[4], new T(105));

		IDoublyLinkedList<T> list2 = new DoublyLinkedListImpl<T>();
		T l2 = new T(9999);
		list2.Push(l2);
		try {
			list2.InsertNext(l2, l2);
			fail("PromiscuousItemException");
		} catch (PromiscuousItemException) {
		}
		try {
			list2.InsertNext(l2, l2);
			fail("PromiscuousItemException");
		} catch (PromiscuousItemException) {
		}
		try {
			list2.InsertPrev(array[3], new T(8888));
			fail("PromiscuousItemException");
		} catch (PromiscuousItemException) {
		}
		try {
			list2.InsertNext(array[3], new T(8888));
			fail("PromiscuousItemException");
		} catch (PromiscuousItemException) {
		}

		try {
			list2.InsertPrev(l2, array[3]);
			fail("PromiscuousItemException");
		} catch (PromiscuousItemException) {
		}
		try {
			list2.InsertNext(l2, array[3]);
			fail("PromiscuousItemException");
		} catch (PromiscuousItemException) {
		}

		T l3 = new T(9999);
		list2.Push(l3);
		try {
			l3.SetPrev(null); // corrupt it
			list2.InsertPrev(l3, new T(8888));
			fail("VirginItemException");
		} catch (VirginItemException) {
		}
		try {
			l2.SetNext(null); // corrupt it
			list2.InsertNext(l2, new T(8888));
			fail("VirginItemException");
		} catch (VirginItemException) {
		}

		list.Shift().AssertV(100);
		list.Shift().AssertV(0);
		list.Shift().AssertV(1);
		list.Shift().AssertV(102);
		list.Shift().AssertV(2);
		list.Shift().AssertV(3);
		list.Shift().AssertV(4);
		list.Shift().AssertV(105);
		list.Shift().AssertV(104);

	}
}
