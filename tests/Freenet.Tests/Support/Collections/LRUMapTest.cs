using Freenet.Compat;
using Freenet.Support;
using Xunit;
using static Freenet.Tests.JUnit;

namespace Freenet.Support.Tests;

public class LRUMapTest {

	private static int sampleElemsNumber = 100;
	
	
	private object[][] CreateSampleKeyVal(int size) {
		object[][] sampleObjects = Jagged.New<object>(size, 2);
		for (int i=0; i<sampleObjects.Length;i++) {
			sampleObjects[i][0] = i;
			sampleObjects[i][1] = new object(); }		
		return sampleObjects;
	}
	
	
	private LRUMap<object, object> CreateSampleHashTable(int size) {
		LRUMap<object, object> methodLRUht = new LRUMap<object, object>();
		object[][] sampleObjects = CreateSampleKeyVal(size);
		for (int i=0;i<sampleObjects.Length;i++)
			methodLRUht.Push(sampleObjects[i][0],sampleObjects[i][1]);
		return methodLRUht;
	}
	
	
	private bool VerifyKeyValPresence(LRUMap<object, object> aLRUht, object aKey, object aValue) {
		if (aLRUht.ContainsKey(aKey))
			return aLRUht.Get(aKey).Equals(aValue);
		return false;
	}
	
	
	[Fact]
	public void TestPushNull() {
		LRUMap<object, object> methodLRUht = CreateSampleHashTable(sampleElemsNumber);
		try {
			methodLRUht.Push(new object(),null);}		
		catch (ArgumentNullException anException) { 
			fail("Not expected exception thrown : " + anException.Message); }
		try {
			methodLRUht.Push(null,null);
			fail("Expected Exception Error Not Thrown!"); }
		catch (ArgumentNullException anException) { assertNotNull(anException); }
		try {
			methodLRUht.Push(null,new object());
			fail("Expected Exception Error Not Thrown!"); }
		catch (ArgumentNullException anException) { assertNotNull(anException); }
		
	}
	
	
	[Fact]
	public void TestPushSameObjTwice() {
		LRUMap<object, object> methodLRUht = CreateSampleHashTable(sampleElemsNumber);
		object[][] sampleObj = {
				new object[] { sampleElemsNumber, new object() },
				new object[] { sampleElemsNumber+1, new object() } };

		methodLRUht.Push(sampleObj[0][0],sampleObj[0][1]);
		methodLRUht.Push(sampleObj[1][0],sampleObj[1][1]);
		assertTrue(VerifyKeyValPresence(methodLRUht,sampleObj[0][0],sampleObj[0][1]));		
		assertTrue(VerifyKeyValPresence(methodLRUht,sampleObj[1][0],sampleObj[1][1]));
		assertTrue(methodLRUht.Size()==sampleElemsNumber+2);				
		methodLRUht.Push(sampleObj[0][0],sampleObj[0][1]);
		assertTrue(VerifyKeyValPresence(methodLRUht,sampleObj[0][0],sampleObj[0][1]));
		assertTrue(VerifyKeyValPresence(methodLRUht,sampleObj[1][0],sampleObj[1][1]));
		assertTrue(methodLRUht.Size()==sampleElemsNumber+2);
	}
	
	
	[Fact]
	public void TestPushSameKey() {
		LRUMap<object, object> methodLRUht = CreateSampleHashTable(sampleElemsNumber);
		object[][] sampleObj = {
				new object[] { sampleElemsNumber, new object() },
				new object[] { sampleElemsNumber + 1, new object() } };
		
		methodLRUht.Push(sampleObj[0][0],sampleObj[0][1]);
		methodLRUht.Push(sampleObj[1][0],sampleObj[1][1]);
		assertTrue(VerifyKeyValPresence(methodLRUht,sampleObj[0][0],sampleObj[0][1]));		
		assertTrue(VerifyKeyValPresence(methodLRUht,sampleObj[1][0],sampleObj[1][1]));		
		assertTrue(methodLRUht.Size()==sampleElemsNumber+2);
		sampleObj[0][1] = new object();		
		methodLRUht.Push(sampleObj[0][0],sampleObj[0][1]);
		assertTrue(VerifyKeyValPresence(methodLRUht,sampleObj[0][0],sampleObj[0][1]));		
		assertTrue(VerifyKeyValPresence(methodLRUht,sampleObj[1][0],sampleObj[1][1]));
		assertTrue(methodLRUht.Size()==sampleElemsNumber+2);
	}

	
	[Fact]
	public void TestPopKey() {
		LRUMap<object, object> methodLRUht = new LRUMap<object, object>();
		object[][] sampleObjects = CreateSampleKeyVal(sampleElemsNumber);
		for (int i=0; i<sampleObjects.Length; i++)		
			methodLRUht.Push(sampleObjects[i][0],sampleObjects[i][1]);
		for (int i=0; i<sampleObjects.Length; i++)		
			assertEquals(sampleObjects[i][0],methodLRUht.PopKey());
		assertNull(methodLRUht.PopKey());
	}
	
	
	[Fact]
	public void TestPopValue() {
		LRUMap<object, object> methodLRUht = new LRUMap<object, object>();
		object[][] sampleObjects = CreateSampleKeyVal(sampleElemsNumber);
		for (int i=0; i<sampleObjects.Length; i++)
			methodLRUht.Push(sampleObjects[i][0],sampleObjects[i][1]);
		for (int i=0; i<sampleObjects.Length; i++)
			assertEquals(sampleObjects[i][1],methodLRUht.PopValue());
		assertNull(methodLRUht.PopKey());
	}
	
	
	[Fact]
	public void TestPopValueFromEmpty() {
		LRUMap<object, object> methodLRUht = new LRUMap<object, object>();
		assertNull(methodLRUht.PopValue());
	}

	
	[Fact]
	public void TestPeekValue() {
		LRUMap<object, object> methodLRUht = new LRUMap<object, object>();
		object[][] sampleObjects = CreateSampleKeyVal(sampleElemsNumber);
		for (int i=0; i<sampleObjects.Length; i++)
			methodLRUht.Push(sampleObjects[i][0],sampleObjects[i][1]);
		for (int i=0; i<sampleObjects.Length; i++) {
			assertEquals(sampleObjects[i][1],methodLRUht.PeekValue());
			methodLRUht.PopKey(); }
		assertNull(methodLRUht.PeekValue());
		methodLRUht.Push(new object(),null);
		assertNull(methodLRUht.PeekValue());
	}

	
	[Fact]
	public void TestSize() {
		LRUMap<object, object> methodLRUht = new LRUMap<object, object>();
		object[][] sampleObjects = CreateSampleKeyVal(sampleElemsNumber);
		assertTrue(methodLRUht.IsEmpty());
		for (int i=0; i<sampleObjects.Length; i++) {		
			methodLRUht.Push(sampleObjects[i][0],sampleObjects[i][1]);
			assertTrue(methodLRUht.Size()==i+1); }
		for (int i=sampleObjects.Length-1; i>=0; i--) {
			methodLRUht.PopKey(); 
			assertTrue(methodLRUht.Size()==i); }
	}

	
	[Fact]
	public void TestRemoveKey() {
		LRUMap<object, object> methodLRUht = new LRUMap<object, object>();
		object[][] sampleObjects = CreateSampleKeyVal(sampleElemsNumber);
		for (int i=0; i<sampleObjects.Length; i++)
			methodLRUht.Push(sampleObjects[i][0],sampleObjects[i][1]);
		for (int i=sampleObjects.Length-1; i>=0; i--) {
			assertTrue(methodLRUht.RemoveKey(sampleObjects[i][0]));
			assertFalse(methodLRUht.ContainsKey(sampleObjects[i][0]));
			assertTrue(methodLRUht.Size()==i); }
	}
	
	
	[Fact]
	public void TestRemoveNullKey() {
		LRUMap<object, object> methodLRUht = CreateSampleHashTable(sampleElemsNumber);
		try {
			methodLRUht.RemoveKey(null);
			fail("Expected Exception Error Not Thrown!"); }
		catch (ArgumentNullException anException) { 
			assertNotNull(anException); }
	}
	
	
	[Fact]
	public void TestRemoveNotPresent() {
		LRUMap<object, object> methodLRUht = CreateSampleHashTable(sampleElemsNumber);
		assertFalse(methodLRUht.RemoveKey(new object()));
	}

	
	[Fact]
	public void TestContainsKey() {
		LRUMap<object, object> methodLRUht = CreateSampleHashTable(sampleElemsNumber);
		assertFalse(methodLRUht.ContainsKey(new object()));
		object methodSampleObj = new object();
		methodLRUht.Push(methodSampleObj,null);
		assertTrue(methodLRUht.ContainsKey(methodSampleObj));
	}

	
	[Fact]
	public void TestGet() {
		LRUMap<object, object> methodLRUht = CreateSampleHashTable(sampleElemsNumber);
		assertNull(methodLRUht.Get(new object()));
		object methodSampleKey = new object();
		object methodSampleValue = new object();
		methodLRUht.Push(methodSampleKey,methodSampleValue);
		assertEquals(methodLRUht.Get(methodSampleKey),methodSampleValue);
	}
	
	
	[Fact]
	public void TestGetNullKey() {
		LRUMap<object, object> methodLRUht = CreateSampleHashTable(sampleElemsNumber);
		try {
			methodLRUht.Get(null);
			fail("Expected Exception Error Not Thrown!"); }
		catch (ArgumentNullException anException) { 
			assertNotNull(anException); }
	}

	
	[Fact]
	public void TestKeys() {
		LRUMap<object, object> methodLRUht = new LRUMap<object, object>();
		object[][] sampleObjects = CreateSampleKeyVal(sampleElemsNumber);
		for (int i=0; i<sampleObjects.Length; i++)
			methodLRUht.Push(sampleObjects[i][0],sampleObjects[i][1]);
		IEnumeration<object> methodEnumeration = methodLRUht.Keys();
		int j=0;
		while(methodEnumeration.HasMoreElements()) {			
			assertEquals(methodEnumeration.NextElement(),sampleObjects[j][0]);
			j++; }
	}

	
	[Fact]
	public void TestIsEmpty() {
		LRUMap<object, object> methodLRUht = new LRUMap<object, object>();
		assertTrue(methodLRUht.IsEmpty());
		methodLRUht = CreateSampleHashTable(sampleElemsNumber);
		for (int i=0; i<sampleElemsNumber;i++)
			methodLRUht.PopKey();
		assertTrue(methodLRUht.IsEmpty());
	}

}
