using Freenet.Compat;
using Freenet.Support;
using Xunit;
using static Freenet.Tests.JUnit;

namespace Freenet.Support.Tests;

public class MutableBooleanTest {

	[Fact]
	public void TestMutableBoolean() {
		
		MutableBoolean b = new MutableBoolean();
		b.value = false;
		
		assertFalse(b.value);
		
		b.value = true;
		
		assertTrue(b.value);
	}
}
