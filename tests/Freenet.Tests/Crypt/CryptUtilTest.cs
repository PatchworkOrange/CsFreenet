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

namespace Freenet.Crypt.Tests;

/* This code is part of Freenet. It is distributed under the GNU General
 * Public License, version 2 (or at your option any later version). See
 * http://www.gnu.org/ for further details of the GPL. */
public class CryptUtilTest {

	[Fact]
	public void TestRandomBytes()
	{
		// two predictable pseudo-random sequence
		MersenneTwister mt1 = new MersenneTwister(long.MaxValue);
		MersenneTwister mt2 = new MersenneTwister(long.MaxValue);

		for(int off = 0; off < 15; off++) {
			for(int len = 0; len < 31; len++) {
				byte[] b1 = new byte[len];
				byte[] b2 = new byte[len + off];
				mt1.NextBytes(b1);
				Util.RandomBytes(mt2, b2, off, len);
				assertTrue("JavaRandom offset="+off+" length="+len,
						Fields.ByteArrayEqual(b1, b2, 0, off, len));
			}
		}
	}
	[Fact]
	public void TestSecureRandomBytes()
	{
		// .NET has no seedable SHA1PRNG; the OS CSPRNG ignores seeds, so (as Java does when
		// SHA1PRNG is not repeatable) the test skips itself below.
		JavaSecureRandom r1 = new JavaSecureRandom();
		JavaSecureRandom r2 = new JavaSecureRandom();
		// SHA1PRNG have repeatable output when seeded
		try {
			byte[] seed = Java.GetUtf8Bytes("foobar barfoo feedbeef barfeed");
			r1.SetSeed(seed);
			r2.SetSeed(seed);
		} catch(Exception e) {
			throw new InvalidOperationException("Cannot seed SHA1PRNG", e);
		}
		// Confirm
		{
			byte[] b1 = new byte[128];
			byte[] b2 = new byte[128];
			r1.NextBytes(b1);
			r2.NextBytes(b2);
			if (!JavaArrays.Equals(b1, b2)) {
				Console.Error.WriteLine("SHA1PRNG is not repeatable despite same seed, skipping test");
				return;
			}
		}
		for(int off = 0; off < 15; off++) {
			for(int len = 0; len < 31; len++) {
				byte[] b1 = new byte[len];
				byte[] b2 = new byte[len + off];
				r1.NextBytes(b1);
				Util.RandomBytes(r2, b2, off, len);
				assertTrue("SecureRandom offset="+off+" length="+len,
						Fields.ByteArrayEqual(b1, b2, 0, off, len));
			}
		}
	}
}
