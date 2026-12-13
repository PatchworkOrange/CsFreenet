using System.Numerics;
using System.Text;
using Freenet.Compat;
using Freenet.Node;
using Freenet.Tests;
using Freenet.Support;
using Freenet.Crypt;
using Freenet.Crypt.Ciphers;
using Freenet.Support.Mathematics;
using Xunit;
using static Freenet.Tests.JUnit;

namespace Freenet.Crypt.Tests;

// 256,256 PCFB is the same as 256,256 CFB, however JCA does not support 256-bit block size, so we can't
// test against JCA. We will move to the standard block size, and stop using PCFB, eventually, but we'll 
// need PCFB for a while if only for old keys, so we need to test it.
public class PCFBModeTest {

	private MersenneTwister mt = new MersenneTwister(1634);

	// FIXME I don't think there are any standard test vectors?
	static readonly byte[] PCFB_256_ENCRYPT_KEY = HexUtil
			.HexToBytes("603deb1015ca71be2b73aef0857d77811f352c073b6108d72d9810a30914dff4");
	// FIXME This IV was tailored for CTR mode and 128-bit block, maybe needs adjustement
	static readonly byte[] PCFB_256_ENCRYPT_IV = HexUtil
			.HexToBytes("f0f1f2f3f4f5f6f7f8f9fafbfcfdfefff0f1f2f3f4f5f6f7f8f9fafbfcfdfeff");
	// FIXME This plaintext was tailored for 128-bit block, maybe needs adjustement
	static readonly byte[] PCFB_256_ENCRYPT_PLAINTEXT = HexUtil
			.HexToBytes("6bc1bee22e409f96e93d7e117393172a"
					+ "ae2d8a571e03ac9c9eb76fac45af8e51"
					+ "30c81c46a35ce411e5fbc1191a0a52ef"
					+ "f69f2445df4f9b17ad2b417be66c3710");
	static readonly byte[] PCFB_256_ENCRYPT_CIPHERTEXT = HexUtil
			.HexToBytes("c964b00326e216214f1a68f5b0872608"
					+ "1b403c92fe02898664a81f5bbbbf8341"
					+ "fc1d04b2c1addfb826cca1eab6813127"
					+ "2751b9d6cd536f78059b10b4867dbbd9");

	static readonly byte[] PCFB_256_DECRYPT_KEY = PCFB_256_ENCRYPT_KEY;
	static readonly byte[] PCFB_256_DECRYPT_IV = PCFB_256_ENCRYPT_IV;
	static readonly byte[] PCFB_256_DECRYPT_PLAINTEXT = PCFB_256_ENCRYPT_PLAINTEXT;
	static readonly byte[] PCFB_256_DECRYPT_CIPHERTEXT = PCFB_256_ENCRYPT_CIPHERTEXT;

	[Fact]
	public void TestKnownValues() {
		// Rijndael(256,256)
		CheckKnownValues(256, PCFB_256_ENCRYPT_KEY, PCFB_256_ENCRYPT_IV,
				PCFB_256_ENCRYPT_PLAINTEXT, PCFB_256_ENCRYPT_CIPHERTEXT);
		CheckKnownValues(256, PCFB_256_DECRYPT_KEY, PCFB_256_DECRYPT_IV,
				PCFB_256_DECRYPT_PLAINTEXT, PCFB_256_DECRYPT_CIPHERTEXT);
	}

	[Fact]
	public void TestKnownValuesRandomLength() {
		// Rijndael(256,256)
		CheckKnownValuesRandomLength(256, PCFB_256_ENCRYPT_KEY, PCFB_256_ENCRYPT_IV,
				PCFB_256_ENCRYPT_PLAINTEXT, PCFB_256_ENCRYPT_CIPHERTEXT);
		CheckKnownValuesRandomLength(256, PCFB_256_DECRYPT_KEY, PCFB_256_DECRYPT_IV,
				PCFB_256_DECRYPT_PLAINTEXT, PCFB_256_DECRYPT_CIPHERTEXT);
	}

	private void CheckKnownValues(int bits, byte[] key, byte[] iv, byte[] plaintext,
			byte[] ciphertext) {
		Rijndael cipher = new Rijndael(bits, bits);
		cipher.Initialize(key);
		PCFBMode ctr = PCFBMode.Create(cipher);
		ctr.Reset(iv);
		byte[] output = new byte[plaintext.Length];
		Array.Copy(plaintext, 0, output, 0, plaintext.Length);
		//ctr.BlockEncipher(plaintext, 0, plaintext.Length, output, 0);
		ctr.BlockEncipher(output, 0, output.Length);
		//Console.WriteLine(HexUtil.BytesToHex(output));
		assertTrue(JavaArrays.Equals(output, ciphertext));
		ctr.Reset(iv);
		//ctr.BlockDecipher(output, 0, output.Length, output, 0);
		ctr.BlockDecipher(output, 0, output.Length);
		assertTrue(JavaArrays.Equals(output, plaintext));
	}
	private void CheckKnownValuesRandomLength(int bits, byte[] key, byte[] iv,
			byte[] plaintext, byte[] ciphertext) {
		for (int i = 0; i < 1024; i++) {
			long seed = mt.NextLong();

			Rijndael cipher = new Rijndael(bits, bits);
			cipher.Initialize(key);
			PCFBMode ctr = PCFBMode.Create(cipher);
			ctr.Reset(iv);
			byte[] output = new byte[plaintext.Length];
			MersenneTwister random = new MersenneTwister(seed);
			int ptr = 0;
			Array.Copy(plaintext, 0, output, 0, plaintext.Length);
			while (ptr < plaintext.Length) {
				int max = plaintext.Length - ptr;
				int count = (max == 1) ? 1 : (random.NextInt(max - 1) + 1);
				/*ctr.BlockEncipher(plaintext, ptr, count, output, ptr);*/
				ctr.BlockEncipher(output, ptr, count);
				ptr += count;
			}
			assertTrue(JavaArrays.Equals(output, ciphertext));
			ctr.Reset(iv);
			ptr = 0;
			while (ptr < plaintext.Length) {
				int max = plaintext.Length - ptr;
				int count = (max == 1) ? 1 : (random.NextInt(max - 1) + 1);
				/*ctr.BlockDecipher(output, ptr, count, output, ptr);*/
				ctr.BlockDecipher(output, ptr, count);
				ptr += count;
			}
			assertTrue(JavaArrays.Equals(output, plaintext));
		}
	}
	
	[Fact]
	public void TestRandom() {
		for(int i=0;i<1024;i++) {
			byte[] plaintext = new byte[mt.NextInt(4096)+1];
			byte[] key = new byte[32];
			byte[] iv = new byte[32];
			mt.NextBytes(plaintext);
			mt.NextBytes(key);
			mt.NextBytes(iv);
			// First encrypt as a block.
			Rijndael cipher = new Rijndael(256, 256);
			cipher.Initialize(key);
			PCFBMode ctr = PCFBMode.Create(cipher);
			ctr.Reset(iv);
			byte[] ciphertext = new byte[plaintext.Length];
			Array.Copy(plaintext, 0, ciphertext, 0, ciphertext.Length);
			//ctr.BlockEncipher(plaintext, 0, plaintext.Length, ciphertext, 0);
			ctr.BlockEncipher(ciphertext, 0, ciphertext.Length);
			// Now decrypt.
			ctr = PCFBMode.Create(cipher);
			ctr.Reset(iv);
			byte[] finalPlaintext = new byte[plaintext.Length];
			Array.Copy(ciphertext, 0, finalPlaintext, 0, ciphertext.Length);
			//ctr.BlockDecipher(ciphertext, 0, ciphertext.Length, finalPlaintext, 0);
			ctr.BlockDecipher(finalPlaintext, 0, finalPlaintext.Length);
			assertTrue(JavaArrays.Equals(finalPlaintext, plaintext));

			// Now encrypt again, in random pieces.
			cipher.Initialize(key);
			ctr = PCFBMode.Create(cipher);
			ctr.Reset(iv);
			byte[] output = new byte[plaintext.Length];

			MersenneTwister random = new MersenneTwister(mt.NextLong());
			int ptr = 0;
			Array.Copy(plaintext, 0, output, 0, plaintext.Length);
			while (ptr < plaintext.Length) {
				int max = plaintext.Length - ptr;
				int count = (max == 1) ? 1 : (random.NextInt(max - 1) + 1);
				//ctr.BlockEncipher(plaintext, ptr, count, output, ptr);
				ctr.BlockEncipher(output, ptr, count);
				ptr += count;
			}
			assertTrue(JavaArrays.Equals(output, ciphertext));
			// ... and decrypt again, in random pieces.
			ptr = 0;
			ctr.Reset(iv);
			while (ptr < plaintext.Length) {
				int max = plaintext.Length - ptr;
				int count = (max == 1) ? 1 : (random.NextInt(max - 1) + 1);
				//ctr.BlockDecipher(output, ptr, count, output, ptr);
				ctr.BlockDecipher(output, ptr, count);
				ptr += count;
			}
			assertTrue(JavaArrays.Equals(output, plaintext));
			
		}
	}

}
