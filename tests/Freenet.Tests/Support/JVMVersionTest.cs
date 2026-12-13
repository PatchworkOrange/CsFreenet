using Freenet.Compat;
using Freenet.Support;
using Xunit;
using static Freenet.Tests.JUnit;

namespace Freenet.Support.Tests;

public class JVMVersionTest {

	[Fact]
	public void TestTooOldWarning() {
		assertTrue(JVMVersion.IsEOL("1.6.0_32"));
		assertTrue(JVMVersion.IsEOL("1.6"));
		assertTrue(JVMVersion.IsEOL("1.5"));
		assertTrue(JVMVersion.IsEOL("1.7.0_65"));
		assertTrue(JVMVersion.IsEOL("1.7"));
		assertTrue(JVMVersion.IsEOL("1.8.0_9"));
		assertTrue(JVMVersion.IsEOL("9-ea"));
		assertTrue(JVMVersion.IsEOL("10"));
		assertTrue(JVMVersion.IsEOL("16"));
		assertTrue(JVMVersion.IsEOL("16.999"));
	}

	[Fact]
	public void TestTooOldUpdaterBefore17() {
		assertTrue(JVMVersion.NeedsLegacyUpdaterJava8("1.6.0_32"));
		assertTrue(JVMVersion.NeedsLegacyUpdaterJava8("1.6"));
		assertTrue(JVMVersion.NeedsLegacyUpdaterJava8("1.5"));
		assertTrue(JVMVersion.NeedsLegacyUpdaterJava8("1.7.0_65"));
		assertTrue(JVMVersion.NeedsLegacyUpdaterJava8("1.7"));
		assertTrue(JVMVersion.NeedsLegacyUpdaterJava8("1.8"));
		assertTrue(JVMVersion.NeedsLegacyUpdaterJava8("9"));
		assertTrue(JVMVersion.NeedsLegacyUpdaterJava8("16"));
		assertFalse(JVMVersion.NeedsLegacyUpdaterJava8("17"));
		assertFalse(JVMVersion.NeedsLegacyUpdaterJava8(null));
	}

	[Fact]
	public void TestTooOldUpdater() {
		assertTrue(JVMVersion.NeedsLegacyUpdater("1.6.0_32"));
		assertTrue(JVMVersion.NeedsLegacyUpdater("1.6"));
		assertTrue(JVMVersion.NeedsLegacyUpdater("1.5"));
		assertTrue(JVMVersion.NeedsLegacyUpdater("1.7.0_65"));
		assertTrue(JVMVersion.NeedsLegacyUpdater("1.7"));
	}

	[Fact]
	public void TestRecentEnoughWarning() {
		assertFalse(JVMVersion.IsEOL("17"));
		assertFalse(JVMVersion.IsEOL("21"));
		assertFalse(JVMVersion.IsEOL("25"));
		assertFalse(JVMVersion.IsEOL("26"));
	}

	[Fact]
	public void TestRecentEnoughUpdater() {
		assertFalse(JVMVersion.NeedsLegacyUpdater("1.8.0_9"));
		assertFalse(JVMVersion.NeedsLegacyUpdater("9-ea"));
		assertFalse(JVMVersion.NeedsLegacyUpdater("10"));
		assertFalse(JVMVersion.NeedsLegacyUpdater("16"));
	}

	[Fact]
	public void TestRelative() {
		
		assertTrue(JVMVersion.CompareVersion(JVMVersion.UPDATER_THRESHOLD, JVMVersion.EOL_THRESHOLD) <= 0);
	}

	[Fact]
	public void TestNull() {
		assertFalse(JVMVersion.IsEOL(null));
		assertFalse(JVMVersion.NeedsLegacyUpdater(null));
	}

	[Fact]
	public void TestCompare() {
	    string[] orderedVersions = new string[] {
	        "bogus", // Bogus versions are treated as 0.0.0_0
	        "1.5",
	        "1.6.0",
	        "1.6.0_32",
	        "1.7",
	        "1.7.0_59",
	        "1.7.0_65",
	        "1.7.1",
	        "1.7.1_1",
	        "1.7.1_09",
	        "1.7.1_65-rc4",
	        "1.7.2-ea",
	        "1.7.3_0",
	        "1.8-beta",
	        "9-ea",
	        "9.0.1.0",
	        "9.0.1.1.0.1-ea",
	        "9.2",
	        "10",
	        "10.0.2"
	    };
	    for (int i = 0; i < orderedVersions.Length; i++) {
	        string v1 = orderedVersions[i];
	        for (int j = 0; j < orderedVersions.Length; j++) {
	            string v2 = orderedVersions[j];
	            int expected = Math.Sign(i.CompareTo(j));
	            int actual = Math.Sign(JVMVersion.CompareVersion(v1, v2));
	            assertEquals(v1 + " <> " + v2, expected, actual);
	        }
	    }
	}
}
