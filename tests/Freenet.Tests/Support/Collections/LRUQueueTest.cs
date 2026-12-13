using Freenet.Compat;
using Freenet.Support;
using Xunit;
using static Freenet.Tests.JUnit;

namespace Freenet.Support.Tests;

public class LRUQueueTest {
	
	private static int sampleElemsNumber = 100;

	
	private object[] CreateSampleObjects(int size) {
		object[] sampleObjects = new object[size];
		for (int i=0; i<sampleObjects.Length;i++)
			sampleObjects[i] = new object();
		return sampleObjects;
	}
	
	
	private LRUQueue<object> CreateSampleQueue(int size) {
		LRUQueue<object> methodLRUQueue = new LRUQueue<object>();
		object[] sampleObjects = CreateSampleObjects(size);
		for (int i=0;i<sampleObjects.Length;i++)
			methodLRUQueue.Push(sampleObjects[i]);
		return methodLRUQueue;
	}
	
	
	private bool IsPresent(object[] anArray, object aElementToSearch) {
		for(int i=0; i<anArray.Length; i++)
			if (anArray[i].Equals(aElementToSearch))
				return true;
		return false;
	}
	
	
	private bool VerifyLastElemsOrder(LRUQueue<object> aLRUQueue, object nextToLast, object last ) {
		bool retVal = true;
		int size = aLRUQueue.Size();
		IEnumeration<object> methodEnum = aLRUQueue.Elements();
		int counter = 0;
		while (methodEnum.HasMoreElements()) {
			if (counter == size-2)
				retVal &= (methodEnum.NextElement()).Equals(nextToLast);
			else if (counter == size-1)
				retVal &= (methodEnum.NextElement()).Equals(last);
			else
				methodEnum.NextElement();
			counter++; }
		return retVal;
	}
	
	
	[Fact]
	public void TestPushNull() {
		LRUQueue<object> methodLRUQueue = this.CreateSampleQueue(sampleElemsNumber);
		try {
			methodLRUQueue.Push(null);
			fail("Expected Exception Error Not Thrown!"); }
		catch (ArgumentNullException anException) {
			assertNotNull(anException);	}

		try {
			methodLRUQueue.PushLeast(null);
			fail("Expected Exception Error Not Thrown!");
		} catch (ArgumentNullException anException) {
			assertNotNull(anException);
		}
	}
	
	
	[Fact]
	public void TestPushSameObjTwice() {
		LRUQueue<object> methodLRUQueue = this.CreateSampleQueue(sampleElemsNumber);
		object[] sampleObj = {new object(), new object()};
		
		methodLRUQueue.Push(sampleObj[0]);
		methodLRUQueue.Push(sampleObj[1]);
		assertEquals(sampleElemsNumber + 2, methodLRUQueue.Size());			
		assertTrue(VerifyLastElemsOrder(methodLRUQueue, sampleObj[0], sampleObj[1]));		
		
		methodLRUQueue.Push(sampleObj[0]);
		assertEquals(sampleElemsNumber + 2, methodLRUQueue.Size());			
		assertTrue(VerifyLastElemsOrder(methodLRUQueue, sampleObj[1], sampleObj[0]));		
	}

	
	[Fact]
	public void TestPushLeast() {
		LRUQueue<object> methodLRUQueue = new LRUQueue<object>();
		object[] sampleObj = { new object(), new object() };

		methodLRUQueue.Push(sampleObj[0]);
		methodLRUQueue.PushLeast(sampleObj[1]);

		assertEquals(2, methodLRUQueue.Size());
		assertTrue(VerifyLastElemsOrder(methodLRUQueue, sampleObj[1], sampleObj[0]));
		methodLRUQueue.PushLeast(sampleObj[0]);

		assertEquals(2, methodLRUQueue.Size());
		assertTrue(VerifyLastElemsOrder(methodLRUQueue, sampleObj[0], sampleObj[1]));
	}

	
	[Fact]
	public void TestPop() {
		LRUQueue<object> methodLRUQueue = new LRUQueue<object>();
		object[] sampleObjects = CreateSampleObjects(sampleElemsNumber);
		for (int i=0; i<sampleObjects.Length; i++)		
			methodLRUQueue.Push(sampleObjects[i]);
		for (int i=0; i<sampleObjects.Length; i++)		
			assertEquals(sampleObjects[i],methodLRUQueue.Pop());
		assertNull(methodLRUQueue.Pop());				
	}

	
	[Fact]
	public void TestSize() {
		object[] sampleObjects = CreateSampleObjects(sampleElemsNumber);
		LRUQueue<object> methodLRUQueue = new LRUQueue<object>();
		assertEquals(0, methodLRUQueue.Size());
		for (int i=0; i<sampleObjects.Length; i++) {
			methodLRUQueue.Push(sampleObjects[i]);
			assertEquals(i + 1, methodLRUQueue.Size());
		}
		for (int i=sampleObjects.Length-1; i>=0; i--) {
			methodLRUQueue.Pop();
			assertEquals(i, methodLRUQueue.Size());
		}
		assertEquals(0, methodLRUQueue.Size());
	}

	
	[Fact]
	public void TestRemove() {
		LRUQueue<object> methodLRUQueue = new LRUQueue<object>();
		object[] sampleObjects = CreateSampleObjects(sampleElemsNumber);
		for (int i=0;i<sampleObjects.Length;i++)
			methodLRUQueue.Push(sampleObjects[i]);
		for(int i=sampleObjects.Length-1;i>=0;i--) {
			assertTrue(methodLRUQueue.Remove(sampleObjects[i]));
			assertFalse(methodLRUQueue.Contains(sampleObjects[i])); 
			assertEquals(i, methodLRUQueue.Size());
		}
	}
	
	
	[Fact]
	public void TestRemoveNull() {
		LRUQueue<object> methodLRUQueue = CreateSampleQueue(sampleElemsNumber);
		try {
			methodLRUQueue.Remove(null);
			fail("Expected Exception Error Not Thrown!"); }
		catch (ArgumentNullException anException) {
			assertNotNull(anException);	}
	}
	
	
	[Fact]
	public void TestRemoveNotPresent() {
		LRUQueue<object> methodLRUQueue = CreateSampleQueue(sampleElemsNumber);
		assertFalse(methodLRUQueue.Remove(new object()));
	}

	
	[Fact]
	public void TestContains() {
		LRUQueue<object> methodLRUQueue = CreateSampleQueue(sampleElemsNumber);
		assertFalse(methodLRUQueue.Contains(new object()));
		object methodSampleObj = new object();
		methodLRUQueue.Push(methodSampleObj);
		assertTrue(methodLRUQueue.Contains(methodSampleObj));
	}

	
	
	[Fact]
	public void TestElements() {
		object[] sampleObjects = CreateSampleObjects(sampleElemsNumber);
		LRUQueue<object> methodLRUQueue = new LRUQueue<object>();
		for (int i=0; i<sampleObjects.Length; i++)
			methodLRUQueue.Push(sampleObjects[i]);
		IEnumeration<object> methodEnumeration = methodLRUQueue.Elements();
		int j=0;
		while(methodEnumeration.HasMoreElements()) {			
			assertEquals(sampleObjects[j], methodEnumeration.NextElement());
			j++;
		}
	}

	
	[Fact]
	public void TestToArray() {
		LRUQueue<object> methodLRUQueue = new LRUQueue<object>();
		object[] sampleObjects = CreateSampleObjects(sampleElemsNumber);
		for (int i=0; i<sampleObjects.Length; i++)
			methodLRUQueue.Push(sampleObjects[i]);
		
		object[] resultingArray = methodLRUQueue.ToArray();
		
		assertEquals(sampleObjects.Length, resultingArray.Length);		
		for(int i=0;i<sampleObjects.Length;i++)
			assertTrue(IsPresent(resultingArray, sampleObjects[i]));
	}

	
	[Fact]
	public void TestToArray2() {
		LRUQueue<object> methodLRUQueue = new LRUQueue<object>();
		object[] sampleObjects = CreateSampleObjects(sampleElemsNumber);
		for (int i = 0; i < sampleObjects.Length; i++)
			methodLRUQueue.Push(sampleObjects[i]);
		
		object[] resultingArray = new object[sampleObjects.Length];
		methodLRUQueue.ToArray(resultingArray);

		assertEquals(sampleObjects.Length, resultingArray.Length);		
		for (int i = 0; i < sampleObjects.Length; i++)
			assertTrue(IsPresent(resultingArray, sampleObjects[i]));
	}

	
	[Fact]
	public void TestToArrayOrdered() {
		LRUQueue<object> methodLRUQueue = new LRUQueue<object>();
		object[] sampleObjects = CreateSampleObjects(sampleElemsNumber);
		for (int i = 0; i < sampleObjects.Length; i++)
			methodLRUQueue.Push(sampleObjects[i]);

		object[] resultingArray = methodLRUQueue.ToArrayOrdered();

		assertEquals(sampleObjects.Length, resultingArray.Length);		
		for (int i = 0; i < sampleObjects.Length; i++)
			assertEquals(sampleObjects[i], resultingArray[i]);
	}

	
	[Fact]
	public void TestToArrayOrdered2() {
		LRUQueue<object> methodLRUQueue = new LRUQueue<object>();
		object[] sampleObjects = CreateSampleObjects(sampleElemsNumber);
		for (int i = 0; i < sampleObjects.Length; i++)
			methodLRUQueue.Push(sampleObjects[i]);

		object[] resultingArray = new object[sampleObjects.Length];
		methodLRUQueue.ToArrayOrdered(resultingArray);
		
		assertEquals(resultingArray.Length, sampleObjects.Length);
		for (int i = 0; i < sampleObjects.Length; i++)
			assertEquals(sampleObjects[i], resultingArray[i]);
	}
	
	
	
	[Fact]
	public void TestToArrayEmptyQueue() {
		LRUQueue<object> methodLRUQueue = new LRUQueue<object>();
		assertEquals(0, methodLRUQueue.ToArray().Length);
	}

	
	[Fact]
	public void TestIsEmpty() {
		LRUQueue<object> methodLRUQueue = new LRUQueue<object>();
		assertTrue(methodLRUQueue.IsEmpty());
		methodLRUQueue = CreateSampleQueue(sampleElemsNumber);
		assertFalse(methodLRUQueue.IsEmpty());
		for(int i=0;i<sampleElemsNumber;i++)		
			methodLRUQueue.Pop();
		assertTrue(methodLRUQueue.IsEmpty());
	}
}
