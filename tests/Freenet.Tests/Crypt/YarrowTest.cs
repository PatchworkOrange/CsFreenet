using System.Numerics;
using System.Text;
using Freenet.Compat;
using Freenet.Node;
using Freenet.Tests;
using Freenet.Support;
using Freenet.Crypt;
using Xunit;
using static Freenet.Tests.JUnit;

namespace Freenet.Crypt.Tests;

/* This code is part of Freenet. It is distributed under the GNU General
 * Public License, version 2 (or at your option any later version). See
 * http://www.gnu.org/ for further details of the GPL. */
public class YarrowTest : IDisposable {
    public YarrowTest() { SetUp(); }


	
	// One seed file per test instance, so test classes can run in parallel.
	private readonly string SEED_FILE = Path.Combine(Path.GetTempPath(), "prng-test-" + Guid.NewGuid().ToString("N") + ".seed");
	private static int SEED_SIZE = 624;
	private static byte[] SEED_OUTPUT_YARROW_FILE = new byte[]{
		unchecked((byte)(0xEE)), unchecked((byte)(0x9E)), unchecked((byte)(0xE2)), unchecked((byte)(0x3B)), unchecked((byte)(0x8D)),
		unchecked((byte)(0x1B)), unchecked((byte)(0x97)), unchecked((byte)(0xED)), unchecked((byte)(0x68)), unchecked((byte)(0x40)),
		unchecked((byte)(0x1F)), unchecked((byte)(0xBD)), unchecked((byte)(0x91)), unchecked((byte)(0xEA)), unchecked((byte)(0xA2)),
		unchecked((byte)(0xCD)), unchecked((byte)(0xD0)), unchecked((byte)(0xEB)), unchecked((byte)(0x37)), unchecked((byte)(0xF4)) 
	};
	
		public void SetUp() {
		// Java's FileWriter.write(int) writes the char i in the default charset (UTF-8).
		using var fw = new StreamWriter(SEED_FILE, false, Java.Utf8);
		for(int i = 0; i < 256; i++)
			fw.Write((char)i);
	}

	public void Dispose() {
		File.Delete(SEED_FILE);
	}

//	public void testConsistencySeedFromFile() {
//		Yarrow y = new Yarrow(SEED_FILE, "SHA1", "Rijndael", false, false, false);
//		MessageDigest md = MessageDigest.GetInstance("SHA-1");
//
//		byte[] bytes = new byte[SEED_SIZE];
//
//		y.NextBytes(bytes);
//		md.Update(bytes);
//
//		bytes = md.Digest();
//		assertEquals(new string(bytes, "UTF-8"), new string(SEED_OUTPUT_YARROW_FILE, "UTF-8"));
//	}

	[Fact]
	public void TestDouble() {
		Yarrow y = new Yarrow(SEED_FILE, "SHA1", "Rijndael", false, false, false);
		ScalarSampleStatistics sample = new ScalarSampleStatistics();

		for(int i = 0; i < 10000; ++i) {
			sample.Add(y.NextDouble());
		}

		assertEquals(0.5, sample.GetMean(), 0.02);
		assertEquals(1.0 / (2.0 * Math.Sqrt(3.0)), sample.GetStandardDeviation(), 0.002);
	}

	[Fact]
	public void TestNextInt() {
//		Yarrow y = new Yarrow(SEED_FILE, "SHA1", "Rijndael", false, false, false);
//		for(int n = 1; n < 20; ++n) {
//			int[] count = new int[n];
//			for(int k = 0; k < 10000; ++k) {
//				int l = y.NextInt(n);
//				++count[l];
//				assertTrue(l >= 0);
//				assertTrue(l < n);
//			}
//			for(int i = 0; i < n; ++i) {
//				assertTrue(n * count[i] > 8800);
//				assertTrue(n * count[i] < 11100);
//			}
//		}
	}
	
	[Fact]
	public void TestNextBoolean() {
		Yarrow y = new Yarrow(SEED_FILE, "SHA1", "Rijndael", false, false, false);
		int[] results = new int[2];
		int RUNS = 1000000;
		for(int i=0; i<RUNS; i++) {
			if(y.NextBoolean())
				results[0]++;
			else
				results[1]++;
		}

		assertEquals(RUNS, results[0]+results[1]);
		assertTrue(results[0] > RUNS/2 - RUNS/1000);
		assertTrue(results[1] > RUNS/2 - RUNS/1000);
	}
}
