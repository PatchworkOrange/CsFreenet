using System.Numerics;
using System.Text;
using Freenet.Compat;
using MessageDigest = Freenet.Compat.MessageDigest;
using Freenet.Node;
using Freenet.Tests;
using Freenet.Support;
using Xunit;
using static Freenet.Tests.JUnit;

namespace Freenet.Support.Mathematics.Tests;

public class MersenneTwisterTest {

	// Should be sufficient for testing MT
	private static int SEED_SIZE = 624;
	private static int[] INT_SEED = new int[SEED_SIZE];
	private static byte[] BYTE_SEED;

	static MersenneTwisterTest() {
		ByteBuffer bb = ByteBuffer.Allocate(INT_SEED.Length*4);
		for(int i=0; i<INT_SEED.Length; i++){
			INT_SEED[i] = i;
			bb.PutInt(i);
		}
		BYTE_SEED = bb.Array();
	}

	private static int[] INPUT_1 = new int[] {
		123456789, 123456789, 123456789, 123456789
	};
	private static byte[] OUTPUT_1 = new byte[] {
	 unchecked((byte)(0x15)), unchecked((byte)(0xCD)), unchecked((byte)(0x5B)), unchecked((byte)(0x7)),
	 unchecked((byte)(0x15)), unchecked((byte)(0xCD)), unchecked((byte)(0x5B)), unchecked((byte)(0x7)),
	 unchecked((byte)(0x15)), unchecked((byte)(0xCD)), unchecked((byte)(0x5B)), unchecked((byte)(0x7)),
	 unchecked((byte)(0x15)), unchecked((byte)(0xCD)), unchecked((byte)(0x5B)), unchecked((byte)(0x7))
	};

	private static byte[] EXPECTED_OUTPUT_MT_INT = new byte[] {
	 unchecked((byte)(0x9a)), unchecked((byte)(0x6)), unchecked((byte)(0xab)), unchecked((byte)(0x8c)), unchecked((byte)(0x2b)), unchecked((byte)(0xf3)),
	 unchecked((byte)(0x3d)), unchecked((byte)(0x7f)), unchecked((byte)(0x6)), unchecked((byte)(0x4)), unchecked((byte)(0x5b)), unchecked((byte)(0x20ac)),
	 unchecked((byte)(0x46)), unchecked((byte)(0xdd)), unchecked((byte)(0xdf)), unchecked((byte)(0x47)), unchecked((byte)(0x28)), unchecked((byte)(0xc0)),
	 unchecked((byte)(0xb7)), unchecked((byte)(0x74))
	 };

	private static byte[] EXPECTED_OUTPUT_MT_LONG = new byte[] {
	 unchecked((byte)(0x4f)), unchecked((byte)(0x75)), unchecked((byte)(0xda)), unchecked((byte)(0x52)), unchecked((byte)(0xe2)), unchecked((byte)(0x40)),
	 unchecked((byte)(0xf0)), unchecked((byte)(0x1)), unchecked((byte)(0x8a)), unchecked((byte)(0x69)), unchecked((byte)(0xf6)), unchecked((byte)(0xcb)),
	 unchecked((byte)(0x1a)), unchecked((byte)(0xe3)), unchecked((byte)(0x1)), unchecked((byte)(0xb6)), unchecked((byte)(0x21)), unchecked((byte)(0x1f)),
	 unchecked((byte)(0x73)), unchecked((byte)(0xec))
	 };
	private static byte[] EXPECTED_OUTPUT_MT_INTS = new byte[] {
	 unchecked((byte)(0x1C)), unchecked((byte)(0x58)), unchecked((byte)(0xB0)), unchecked((byte)(0x47)), unchecked((byte)(0x92)),
	 unchecked((byte)(0xC7)), unchecked((byte)(0xBE)), unchecked((byte)(0xC4)), unchecked((byte)(0x25)), unchecked((byte)(0x64)),
	 unchecked((byte)(0x31)), unchecked((byte)(0x27)), unchecked((byte)(0x12)), unchecked((byte)(0x14)), unchecked((byte)(0xDB)),
	 unchecked((byte)(0xF)), unchecked((byte)(0x61)), unchecked((byte)(0xA6)), unchecked((byte)(0x73)), unchecked((byte)(0x32))
	 };
	private static byte[] EXPECTED_OUTPUT_MT_BYTES = new byte[] {
	 unchecked((byte)(0x5C)), unchecked((byte)(0x6)), unchecked((byte)(0xAD)), unchecked((byte)(0x71)), unchecked((byte)(0x56)),
	 unchecked((byte)(0xDB)), unchecked((byte)(0xBE)), unchecked((byte)(0x69)), unchecked((byte)(0x87)), unchecked((byte)(0xDF)),
	 unchecked((byte)(0xC4)), unchecked((byte)(0x3B)), unchecked((byte)(0xCB)), unchecked((byte)(0x71)), unchecked((byte)(0x73)),
	 unchecked((byte)(0xF1)), unchecked((byte)(0x9B)), unchecked((byte)(0xED)), unchecked((byte)(0x9)), unchecked((byte)(0x2D)),
	 };


	[Fact]
	public void TestBytesToInts() {
		// Test the consistency in order to avoid the freenet-ext #24 fiasco
		int[] output = Fields.BytesToInts(OUTPUT_1, 0, OUTPUT_1.Length);

		assertEquals(INPUT_1.Length, output.Length);
		for(int i=0; i<INPUT_1.Length; i++)
			assertEquals(INPUT_1[i], output[i]);
	}

	[Fact]
	public void TestConsistencySeedFromInts() {
		MessageDigest md = MessageDigest.GetInstance("SHA-1");
		MersenneTwister mt = new MersenneTwister(INT_SEED);
		byte[] bytes = new byte[SEED_SIZE];

		mt.NextBytes(bytes);
		md.Update(bytes);

		assertEquals(BytesToString(EXPECTED_OUTPUT_MT_INTS), BytesToString(md.Digest()));
	}

	[Fact]
	public void TestConsistencySeedFromBytes() {
		MessageDigest md = MessageDigest.GetInstance("SHA-1");
		MersenneTwister mt = MersenneTwister.CreateUnsynchronized(BYTE_SEED);
		byte[] bytes = new byte[SEED_SIZE];

		mt.NextBytes(bytes);
		md.Update(bytes);

		assertEquals(BytesToString(EXPECTED_OUTPUT_MT_BYTES), BytesToString(md.Digest()));
	}

	[Fact]
	public void TestConsistencySeedFromInteger() {
		MessageDigest md = MessageDigest.GetInstance("SHA-1");
		MersenneTwister mt = new MersenneTwister(int.MaxValue);
		byte[] bytes = new byte[SEED_SIZE];

		mt.NextBytes(bytes);
		md.Update(bytes);

		assertEquals(BytesToString(EXPECTED_OUTPUT_MT_INT), BytesToString(md.Digest()));
	}

	[Fact]
	public void TestConsistencySeedFromLong() {
		MessageDigest md = MessageDigest.GetInstance("SHA-1");
		MersenneTwister mt = new MersenneTwister(long.MaxValue);
		byte[] bytes = new byte[SEED_SIZE];

		mt.NextBytes(bytes);
		md.Update(bytes);

		assertEquals(BytesToString(EXPECTED_OUTPUT_MT_LONG), BytesToString(md.Digest()));
	}

	private static string BytesToString(byte[] bytes) {
		return Java.Utf8.GetString(bytes);
	}

}
