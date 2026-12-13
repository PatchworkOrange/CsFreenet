using System.Numerics;
using System.Text;
using Freenet.Compat;
using Freenet.Node;
using Freenet.Tests;
using Freenet.Support;
using Freenet.Crypt;
using Freenet.Support.Mathematics;
using Freenet.Crypt.Ciphers;
using MessageDigest = Freenet.Compat.MessageDigest;
using Xunit;
using static Freenet.Tests.JUnit;
using static Freenet.Tests.Hamcrest;

namespace Freenet.Crypt.Tests;

public class CTRBlockCipherTest {

	/** Whether to assume JCA is available, and non-crippled. */
	public static bool TEST_JCA = Rijndael.AesCtrProvider != null;
	
	static CTRBlockCipherTest() {
		if(!TEST_JCA)
			Console.WriteLine("JCA is crippled, not doing tests requiring JCA");
	}

	private MersenneTwister mt = new MersenneTwister(1634);

	// FIXME test decryptability.

	byte[] NIST_128_ENCRYPT_KEY = HexUtil
			.HexToBytes("2b7e151628aed2a6abf7158809cf4f3c");
	byte[] NIST_128_ENCRYPT_IV = HexUtil
			.HexToBytes("f0f1f2f3f4f5f6f7f8f9fafbfcfdfeff");
	byte[] NIST_128_ENCRYPT_PLAINTEXT = HexUtil
			.HexToBytes("6bc1bee22e409f96e93d7e117393172a"
					+ "ae2d8a571e03ac9c9eb76fac45af8e51"
					+ "30c81c46a35ce411e5fbc1191a0a52ef"
					+ "f69f2445df4f9b17ad2b417be66c3710");
	byte[] NIST_128_ENCRYPT_CIPHERTEXT = HexUtil
			.HexToBytes("874d6191b620e3261bef6864990db6ce"
					+ "9806f66b7970fdff8617187bb9fffdff"
					+ "5ae4df3edbd5d35e5b4f09020db03eab"
					+ "1e031dda2fbe03d1792170a0f3009cee");

	byte[] NIST_128_DECRYPT_KEY = HexUtil
			.HexToBytes("2b7e151628aed2a6abf7158809cf4f3c");
	byte[] NIST_128_DECRYPT_IV = HexUtil
			.HexToBytes("f0f1f2f3f4f5f6f7f8f9fafbfcfdfeff");
	byte[] NIST_128_DECRYPT_PLAINTEXT = HexUtil
			.HexToBytes("6bc1bee22e409f96e93d7e117393172a"
					+ "ae2d8a571e03ac9c9eb76fac45af8e51"
					+ "30c81c46a35ce411e5fbc1191a0a52ef"
					+ "f69f2445df4f9b17ad2b417be66c3710");
	byte[] NIST_128_DECRYPT_CIPHERTEXT = HexUtil
			.HexToBytes("874d6191b620e3261bef6864990db6ce"
					+ "9806f66b7970fdff8617187bb9fffdff"
					+ "5ae4df3edbd5d35e5b4f09020db03eab"
					+ "1e031dda2fbe03d1792170a0f3009cee");

	byte[] NIST_192_ENCRYPT_KEY = HexUtil
			.HexToBytes("8e73b0f7da0e6452c810f32b809079e562f8ead2522c6b7b");
	byte[] NIST_192_ENCRYPT_IV = HexUtil
			.HexToBytes("f0f1f2f3f4f5f6f7f8f9fafbfcfdfeff");
	byte[] NIST_192_ENCRYPT_PLAINTEXT = HexUtil
			.HexToBytes("6bc1bee22e409f96e93d7e117393172a"
					+ "ae2d8a571e03ac9c9eb76fac45af8e51"
					+ "30c81c46a35ce411e5fbc1191a0a52ef"
					+ "f69f2445df4f9b17ad2b417be66c3710");
	byte[] NIST_192_ENCRYPT_CIPHERTEXT = HexUtil
			.HexToBytes("1abc932417521ca24f2b0459fe7e6e0b"
					+ "090339ec0aa6faefd5ccc2c6f4ce8e94"
					+ "1e36b26bd1ebc670d1bd1d665620abf7"
					+ "4f78a7f6d29809585a97daec58c6b050");

	byte[] NIST_192_DECRYPT_KEY = HexUtil
			.HexToBytes("8e73b0f7da0e6452c810f32b809079e562f8ead2522c6b7b");
	byte[] NIST_192_DECRYPT_IV = HexUtil
			.HexToBytes("f0f1f2f3f4f5f6f7f8f9fafbfcfdfeff");
	byte[] NIST_192_DECRYPT_PLAINTEXT = HexUtil
			.HexToBytes("6bc1bee22e409f96e93d7e117393172a"
					+ "ae2d8a571e03ac9c9eb76fac45af8e51"
					+ "30c81c46a35ce411e5fbc1191a0a52ef"
					+ "f69f2445df4f9b17ad2b417be66c3710");
	byte[] NIST_192_DECRYPT_CIPHERTEXT = HexUtil
			.HexToBytes("1abc932417521ca24f2b0459fe7e6e0b"
					+ "090339ec0aa6faefd5ccc2c6f4ce8e94"
					+ "1e36b26bd1ebc670d1bd1d665620abf7"
					+ "4f78a7f6d29809585a97daec58c6b050");

	byte[] NIST_256_ENCRYPT_KEY = HexUtil
			.HexToBytes("603deb1015ca71be2b73aef0857d77811f352c073b6108d72d9810a30914dff4");
	byte[] NIST_256_ENCRYPT_IV = HexUtil
			.HexToBytes("f0f1f2f3f4f5f6f7f8f9fafbfcfdfeff");
	byte[] NIST_256_ENCRYPT_PLAINTEXT = HexUtil
			.HexToBytes("6bc1bee22e409f96e93d7e117393172a"
					+ "ae2d8a571e03ac9c9eb76fac45af8e51"
					+ "30c81c46a35ce411e5fbc1191a0a52ef"
					+ "f69f2445df4f9b17ad2b417be66c3710");
	byte[] NIST_256_ENCRYPT_CIPHERTEXT = HexUtil
			.HexToBytes("601ec313775789a5b7a7f504bbf3d228"
					+ "f443e3ca4d62b59aca84e990cacaf5c5"
					+ "2b0930daa23de94ce87017ba2d84988d"
					+ "dfc9c58db67aada613c2dd08457941a6");

	byte[] NIST_256_DECRYPT_KEY = HexUtil
			.HexToBytes("603deb1015ca71be2b73aef0857d77811f352c073b6108d72d9810a30914dff4");
	byte[] NIST_256_DECRYPT_IV = HexUtil
			.HexToBytes("f0f1f2f3f4f5f6f7f8f9fafbfcfdfeff");
	byte[] NIST_256_DECRYPT_PLAINTEXT = HexUtil
			.HexToBytes("6bc1bee22e409f96e93d7e117393172a"
					+ "ae2d8a571e03ac9c9eb76fac45af8e51"
					+ "30c81c46a35ce411e5fbc1191a0a52ef"
					+ "f69f2445df4f9b17ad2b417be66c3710");
	byte[] NIST_256_DECRYPT_CIPHERTEXT = HexUtil
			.HexToBytes("601ec313775789a5b7a7f504bbf3d228"
					+ "f443e3ca4d62b59aca84e990cacaf5c5"
					+ "2b0930daa23de94ce87017ba2d84988d"
					+ "dfc9c58db67aada613c2dd08457941a6");

	[Fact]
	public void TestNIST() {
		// CTR mode test vectors.
		// AES128
		CheckNIST(128, NIST_128_ENCRYPT_KEY, NIST_128_ENCRYPT_IV,
				NIST_128_ENCRYPT_PLAINTEXT, NIST_128_ENCRYPT_CIPHERTEXT);
		CheckNIST(128, NIST_128_DECRYPT_KEY, NIST_128_DECRYPT_IV,
				NIST_128_DECRYPT_PLAINTEXT, NIST_128_DECRYPT_CIPHERTEXT);
		// AES192
		CheckNIST(192, NIST_192_ENCRYPT_KEY, NIST_192_ENCRYPT_IV,
				NIST_192_ENCRYPT_PLAINTEXT, NIST_192_ENCRYPT_CIPHERTEXT);
		CheckNIST(192, NIST_192_DECRYPT_KEY, NIST_192_DECRYPT_IV,
				NIST_192_DECRYPT_PLAINTEXT, NIST_192_DECRYPT_CIPHERTEXT);
		// AES256
		CheckNIST(256, NIST_256_ENCRYPT_KEY, NIST_256_ENCRYPT_IV,
				NIST_256_ENCRYPT_PLAINTEXT, NIST_256_ENCRYPT_CIPHERTEXT);
		CheckNIST(256, NIST_256_DECRYPT_KEY, NIST_256_DECRYPT_IV,
				NIST_256_DECRYPT_PLAINTEXT, NIST_256_DECRYPT_CIPHERTEXT);
	}

	[Fact]
	public void TestNISTRandomLength() {
		// CTR mode test vectors.
		// AES128
		CheckNISTRandomLength(128, NIST_128_ENCRYPT_KEY, NIST_128_ENCRYPT_IV,
				NIST_128_ENCRYPT_PLAINTEXT, NIST_128_ENCRYPT_CIPHERTEXT);
		CheckNISTRandomLength(128, NIST_128_DECRYPT_KEY, NIST_128_DECRYPT_IV,
				NIST_128_DECRYPT_PLAINTEXT, NIST_128_DECRYPT_CIPHERTEXT);
		// AES192
		CheckNISTRandomLength(192, NIST_192_ENCRYPT_KEY, NIST_192_ENCRYPT_IV,
				NIST_192_ENCRYPT_PLAINTEXT, NIST_192_ENCRYPT_CIPHERTEXT);
		CheckNISTRandomLength(192, NIST_192_DECRYPT_KEY, NIST_192_DECRYPT_IV,
				NIST_192_DECRYPT_PLAINTEXT, NIST_192_DECRYPT_CIPHERTEXT);
		// AES256
		CheckNISTRandomLength(256, NIST_256_ENCRYPT_KEY, NIST_256_ENCRYPT_IV,
				NIST_256_ENCRYPT_PLAINTEXT, NIST_256_ENCRYPT_CIPHERTEXT);
		CheckNISTRandomLength(256, NIST_256_DECRYPT_KEY, NIST_256_DECRYPT_IV,
				NIST_256_DECRYPT_PLAINTEXT, NIST_256_DECRYPT_CIPHERTEXT);
	}

	private void CheckNIST(int bits, byte[] key, byte[] iv, byte[] plaintext,
			byte[] ciphertext) {
		// First test it with JCA.
		if (TEST_JCA) {
			SecretKeySpec k = new SecretKeySpec(key, "AES");
			Cipher c = Cipher.GetInstance("AES/CTR/NOPADDING", Rijndael.AesCtrProvider);
			c.Init(Cipher.ENCRYPT_MODE, k, new IvParameterSpec(iv));
			byte[] jcaOutput = c.DoFinal(plaintext);
			assertThat(jcaOutput, equalTo(ciphertext));
		}

		Rijndael cipher = new Rijndael(bits, 128);
		cipher.Initialize(key);
		CTRBlockCipher ctr = new CTRBlockCipher(cipher);
		ctr.Init(iv);
		byte[] output = new byte[plaintext.Length];
		ctr.ProcessBytes(plaintext, 0, plaintext.Length, output, 0);
		assertThat(output, equalTo(ciphertext));
	}

	private void CheckNISTRandomLength(int bits, byte[] key, byte[] iv,
			byte[] plaintext, byte[] ciphertext) {
		for (int i = 0; i < 1024; i++) {
			// First test it with JCA.
			long seed = mt.NextLong();
			if (TEST_JCA) {
				SecretKeySpec k = new SecretKeySpec(key, "AES");
				Cipher c = Cipher.GetInstance("AES/CTR/NOPADDING", Rijndael.AesCtrProvider);
				c.Init(Cipher.ENCRYPT_MODE, k, new IvParameterSpec(iv));
				MersenneTwister jcaRandom = new MersenneTwister(seed);
				byte[] jcaOutput = new byte[plaintext.Length];
				int inputPtr = 0;
				int outputPtr = 0;
				// Odd API designed for block ciphers etc.
				// For CTR it should be able to return immediately each time.
				// ... Actually, no. BouncyCastle's CTR breaks this assumption.
				// You must handle when update() produce less than was in input.
				while (inputPtr < plaintext.Length) {
					int max = plaintext.Length - inputPtr;
					int count = (max == 1) ? 1 : (jcaRandom.NextInt(max - 1) + 1);
					int moved = c.Update(plaintext, inputPtr, count, jcaOutput,
							outputPtr);
					outputPtr += moved;
					inputPtr += count;
				}
				c.DoFinal(plaintext, 0, plaintext.Length - inputPtr, jcaOutput,
						outputPtr);
				assertThat(jcaOutput, equalTo(ciphertext));
			}

			Rijndael cipher = new Rijndael(bits, 128);
			cipher.Initialize(key);
			CTRBlockCipher ctr = new CTRBlockCipher(cipher);
			ctr.Init(iv);
			byte[] output = new byte[plaintext.Length];
			MersenneTwister random = new MersenneTwister(seed);
			int ptr = 0;
			while (ptr < plaintext.Length) {
				int max = plaintext.Length - ptr;
				int count = (max == 1) ? 1 : (random.NextInt(max - 1) + 1);
				ctr.ProcessBytes(plaintext, ptr, count, output, ptr);
				ptr += count;
			}
			assertThat(output, equalTo(ciphertext));
		}
	}
	
	[Fact]
	public void TestRandomJCA() {
		if(!TEST_JCA) return;
		for(int i=0;i<1024;i++) {
			byte[] plaintext = new byte[mt.NextInt(4096)+1];
			byte[] key = new byte[32];
			byte[] iv = new byte[16];
			mt.NextBytes(plaintext);
			mt.NextBytes(key);
			mt.NextBytes(iv);
			SecretKeySpec k = new SecretKeySpec(key, "AES");
			Cipher c = Cipher.GetInstance("AES/CTR/NOPADDING", Rijndael.AesCtrProvider);
			c.Init(Cipher.ENCRYPT_MODE, k, new IvParameterSpec(iv));
			byte[] output = c.DoFinal(plaintext);
			c = Cipher.GetInstance("AES/CTR/NOPADDING", Rijndael.AesCtrProvider);
			c.Init(Cipher.DECRYPT_MODE, k, new IvParameterSpec(iv));
			byte[] decrypted = c.DoFinal(output);
			assertThat(decrypted, equalTo(plaintext));
		}
	}
	
	[Fact]
	public void TestRandom() {
		for(int i=0;i<1024;i++) {
			byte[] plaintext = new byte[mt.NextInt(4096)+1];
			byte[] key = new byte[32];
			byte[] iv = new byte[16];
			mt.NextBytes(plaintext);
			mt.NextBytes(key);
			mt.NextBytes(iv);
			// First encrypt as a block.
			Rijndael cipher = new Rijndael(256, 128);
			cipher.Initialize(key);
			CTRBlockCipher ctr = new CTRBlockCipher(cipher);
			ctr.Init(iv);
			byte[] ciphertext = new byte[plaintext.Length];
			ctr.ProcessBytes(plaintext, 0, plaintext.Length, ciphertext, 0);
			// Now decrypt.
			ctr = new CTRBlockCipher(cipher);
			ctr.Init(iv);
			byte[] finalPlaintext = new byte[plaintext.Length];
			ctr.ProcessBytes(ciphertext, 0, ciphertext.Length, finalPlaintext, 0);
			assertThat(finalPlaintext, equalTo(plaintext));
			if (TEST_JCA) {
				SecretKeySpec k = new SecretKeySpec(key, "AES");
				Cipher c = Cipher.GetInstance("AES/CTR/NOPADDING", Rijndael.AesCtrProvider);
				c.Init(Cipher.ENCRYPT_MODE, k, new IvParameterSpec(iv));
				byte[] jcaOutput = c.DoFinal(plaintext);
				assertThat(jcaOutput, equalTo(ciphertext));
				c = Cipher.GetInstance("AES/CTR/NOPADDING", Rijndael.AesCtrProvider);
				c.Init(Cipher.DECRYPT_MODE, k, new IvParameterSpec(iv));
				byte[] decrypted = c.DoFinal(jcaOutput);
				assertThat(decrypted, equalTo(plaintext));
			}
			// Now encrypt again, in random pieces.
			cipher.Initialize(key);
			ctr = new CTRBlockCipher(cipher);
			ctr.Init(iv);
			byte[] output = new byte[plaintext.Length];
			MersenneTwister random = new MersenneTwister(mt.NextLong());
			int ptr = 0;
			while (ptr < plaintext.Length) {
				int max = plaintext.Length - ptr;
				int count = (max == 1) ? 1 : (random.NextInt(max - 1) + 1);
				ctr.ProcessBytes(plaintext, ptr, count, output, ptr);
				ptr += count;
			}
			assertThat(output, equalTo(ciphertext));
			
		}
	}

}
