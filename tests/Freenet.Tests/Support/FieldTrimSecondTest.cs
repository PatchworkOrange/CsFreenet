using System.Numerics;
using System.Text;
using Freenet.Compat;
using Freenet.Node;
using Freenet.Tests;
using Freenet.Support;
using Xunit;
using static Freenet.Tests.JUnit;

namespace Freenet.Support.Tests;

/**
 * Tests parsing of bandwidth limits optionally specified with some indicator of "(bits) per second."
 */
public class FieldTrimSecondTest {

	/**
	 * Bandwidth limit input with and without various "per second" specifiers and SI / IEC units.
	 */
	private static string[] input = new string[] { "50 KiB/s", "1.5 MiB/sec", "128 kbps", "20 KiB", "5800" };

	/**
	 * Correct result in bytes matched by index with input.
	 */
	private static int[] output = new int[] { 50 * 1024, 3 * 1024 * 1024 / 2, (128 / 8) * 1000, 20 * 1024, 5800 };

	[Fact]
	public void Test() {
		Assert.True(input.Length == output.Length);
		int parsed;
		for (int i = 0; i < input.Length; i++) {
			parsed = Fields.ParseInt(Fields.TrimPerSecond(input[i]));
			assertEquals(parsed, output[i]);
		}
	}
}
