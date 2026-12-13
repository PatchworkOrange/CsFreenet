using System.Numerics;
using System.Text;
using Freenet.Compat;
using Freenet.Node;
using Freenet.Tests;
using Freenet.Support;
using Freenet.Crypt;
using MessageDigest = Freenet.Compat.MessageDigest;
using Xunit;
using static Freenet.Tests.JUnit;

namespace Freenet.Crypt.Tests;

/* This code is part of Freenet. It is distributed under the GNU General
 * Public License, version 2 (or at your option any later version). See
 * http://www.gnu.org/ for further details of the GPL. */
/**
 * Implements the HMAC Keyed Message Authentication function, as described
 * in the draft FIPS standard.
 */
public class HMAC_legacy {

	protected static int B = 64;
	protected static byte[] ipad = new byte[B];
	protected static byte[] opad = new byte[B];

	static HMAC_legacy() {
		for(int i = 0; i < B; i++) {
			ipad[i] = unchecked((byte)(0x36));
			opad[i] = unchecked((byte)(0x5c));
		}
	}
	protected MessageDigest d;

	public HMAC_legacy(MessageDigest md) {
		this.d = md;
	}

	public bool Verify(byte[] K, byte[] text, byte[] mac) {
		byte[] mac2 = Mac(K, text, mac.Length);

		// this is constant-time; DO NOT 'optimize'
		return MessageDigest.IsEqual(mac, mac2);
	}

	public byte[] Mac(byte[] K, byte[] text, int macbytes) {
		byte[] K0 = null;

		if(K.Length == B) // Step 1
			K0 = K;
		else {
			// Step 2
			if(K.Length > B)
				K0 = K = Util.HashBytes(d, K);

			if(K.Length < B) { // Step 3
				K0 = new byte[B];
				Array.Copy(K, 0, K0, 0, K.Length);
			}
		}

		// Step 4
		byte[] IS1 = Util.Xor(K0, ipad);

		// Step 5/6
		d.Update(IS1);
		d.Update(text);
		IS1 = d.Digest();

		// Step 7
		byte[] IS2 = Util.Xor(K0, opad);

		// Step 8/9
		d.Update(IS2);
		d.Update(IS1);
		IS1 = d.Digest();

		// Step 10
		if(macbytes == IS1.Length)
			return IS1;
		else {
			byte[] rv = new byte[macbytes];
			Array.Copy(IS1, 0, rv, 0, Math.Min(rv.Length, IS1.Length));
			return rv;
		}
	}

	public static byte[] MacWithSHA256(byte[] K, byte[] text, int macbytes) {
		MessageDigest sha256 = SHA256.GetMessageDigest();
		HMAC_legacy hash = new HMAC_legacy(sha256);
		return hash.Mac(K, text, macbytes);
	}

	public static bool VerifyWithSHA256(byte[] K, byte[] text, byte[] mac) {
		MessageDigest sha256 = SHA256.GetMessageDigest();
		HMAC_legacy hash = new HMAC_legacy(sha256);
		return hash.Verify(K, text, mac);
	}
}
