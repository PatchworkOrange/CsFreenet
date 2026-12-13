using System.Numerics;
using System.Text;
using Freenet.Compat;
using Freenet.Node;
using Freenet.Tests;
using Freenet.Support;
using Freenet.Crypt;
using Freenet.Crypt.Ciphers;
using MessageDigest = Freenet.Compat.MessageDigest;
using Xunit;
using static Freenet.Tests.JUnit;

namespace Freenet.Crypt.Tests;

public class HMACTest {
    public HMACTest() { SetUp(); }


  JavaRandom random;
  // RFC4868 2.7.2.1 SHA256 Authentication Test Vector
  static byte[] plaintext = Java.GetUtf8Bytes("Hi There");
  static byte[]
      knownKey =
      Hex.Decode("0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b0b");
  static byte[]
      knownSHA256 =
      Hex.Decode("198a607eb44bfbc69903a0f1cf2bbdc5ba0aa3f3d9ae3c1c7a3b1696a0b68cf7");

    public void SetUp() {
    random = new JavaRandom(0xAAAAAAAA);
  }

  [Fact]
  public void TestAllCipherNames() {
    foreach (HMAC hmac in HMAC.Values()) {
      HMAC.Mac(hmac, new byte[hmac.digestSize], plaintext);
    }
  }

  [Fact]
  public void TestSHA256SignVerify() {
    byte[] key = new byte[32];
    random.NextBytes(key);

    byte[] hmac = HMAC.MacWithSHA256(key, plaintext);
    assertNotNull(hmac);
    assertTrue(HMAC.VerifyWithSHA256(key, plaintext, hmac));
  }

  [Fact]
  public void TestWrongKeySize() {
    byte[] keyTooLong = new byte[31];
    byte[] keyTooShort = new byte[29];
    random.NextBytes(keyTooLong);
    random.NextBytes(keyTooShort);
    try {
      HMAC.MacWithSHA256(keyTooLong, plaintext);
      fail();
    } catch (ArgumentException e) {
      // This is expected
    }
    try {
      HMAC.MacWithSHA256(keyTooShort, plaintext);
      fail();
    } catch (ArgumentException e) {
      // This is expected
    }
  }

  [Fact]
  public void TestKnownVectors() {
    byte[] hmac = HMAC.MacWithSHA256(knownKey, plaintext);
    assertEquals(Hex.ToHexString(hmac), Hex.ToHexString(knownSHA256));
  }

  // ant -Dtest.skip=false -typeof(Dtest)=freenet.crypt.HMACTest -Dtest.benchmark=true unit
  [Fact]
  public void TestBenchmark() {
    if (!TestProperty.BENCHMARK) {
      return;
    }

    int count = 0;
    Console.WriteLine("We're getting ready to benchmark HMACs");
    JavaRandom r = new JavaRandom(0xBBBBBBBB);
    for (int len = 8; len <= 32768; len *= 4) {
      byte [] plaintext = new byte[len];
      r.NextBytes(plaintext);
      Console.WriteLine("plaintext len "+len);
      int ITERATIONS = 10000000/len;
      long t1 = Java.CurrentTimeMillis();
      for (int i = 0; i < ITERATIONS; i++) {
        byte[] r1 = HMAC_legacy.MacWithSHA256(knownKey, plaintext, 32);
        for (int j = 0; j < r1.Length; j++) {
          count += r1[j];
        }
      }
      long legacyLength = Java.CurrentTimeMillis() - t1;

      t1 = Java.CurrentTimeMillis();
      for (int i = 0; i < ITERATIONS; i++) {
        byte[] r1 = HMAC.MacWithSHA256(knownKey, plaintext);
        for (int j = 0; j < r1.Length; j++) {
          count += r1[j];
        }
      }
      long currentLength = Java.CurrentTimeMillis() - t1;

      t1 = Java.CurrentTimeMillis();
      for (int i = 0; i < ITERATIONS; i++) {
        byte[] r1 = new byte[32];
        // Java compared against BouncyCastle's HMac here; the .NET platform HMAC takes its place.
        System.Security.Cryptography.HMACSHA256.HashData(knownKey, plaintext).CopyTo(r1, 0);
        for (int j = 0; j < r1.Length; j++) {
          count += r1[j];
        }
      }
      long BCLength = Java.CurrentTimeMillis() - t1;
      Console.WriteLine("Legacy HMAC took " + TimeUtil.FormatTime(legacyLength, 6, true));
      Console.WriteLine("Current HMAC took " + TimeUtil.FormatTime(currentLength, 6, true));
      Console.WriteLine("BC HMAC took " + TimeUtil.FormatTime(BCLength, 6, true));
    }
  }
}
