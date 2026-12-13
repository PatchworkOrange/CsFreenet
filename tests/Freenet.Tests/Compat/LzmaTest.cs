using System.Security.Cryptography;
using Freenet.Compat.SevenZip;
using Xunit;
using static Freenet.Tests.JUnit;

namespace Freenet.Compat.Tests;

/// <summary>
/// The LZMA encoder must make exactly the Java SDK's choices. Expected hashes come from LZMA-JS,
/// a mechanical (GWT) translation of the 7-Zip LZMA SDK for Java, run with Freenet's settings
/// (BT4, 32 fast bytes, end marker) over the same inputs as ZlibDeflaterTest.
/// </summary>
public class LzmaTest
{
    private static readonly string[][] VECTORS =
    [
        ["empty", "1", "15", "1d24332c8867a9902836f01480127493200b3fcf21d6f745822213dfb1151f51"],
        ["empty", "1048576", "15", "c8ab364a889269ed28f1aa632109ad8e41d91e6b68442770e30105895a1ef1f9"],
        ["empty", "4096", "15", "3a3535bf31546519925f511606dd6ca97fe52353aef1f4bb0ca7589af899b9ea"],
        ["empty", "65536", "15", "a5f48646363e83c7693f3e4129d46c913db3aa4bc2cc5c77433730429d63a185"],
        ["hello", "1048576", "71", "c8c354d3e5c9540e07567eaabc4c6f6342b926f66e2f170715ed88cf46b434b9"],
        ["hello", "16384", "71", "4910903a868782ca4a9ae28a6492a59058c00f750e67a2dcaf069820db292537"],
        ["hello", "4096", "71", "13dc7c0ba241bec059fc01bbf6132bce6fe597aa073e5890bea1191a7447fee3"],
        ["hello", "65536", "71", "0d7c308a95b301ba90a7600efcd822c27d378ea1ee68213929cabf1add28a0cb"],
        ["lowent", "1048576", "55700", "b5bb2189718b6423889a036476e300be86719309aa2c5494519a6f174d44a99f"],
        ["lowent", "262144", "55700", "8dd843b6c41bb28e6f465ec90c8a0e348d42fa4c301c870b515adc13f7486e88"],
        ["lowent", "4096", "55976", "4fcc8c79c9bf0d604fb302633ea3312df5a953e3b1c73e0bc941446be0dc8dd3"],
        ["lowent", "65536", "55696", "4be7a5dcbb6041dae8ed2f01f0634d3ccb99e5f3f618ced1c84fe14c68c37a75"],
        ["patterned", "1048576", "9263", "61a0c93864b9563600bea7079b17e50342bc9b9b9d364d4a1e73354bc1fb4088"],
        ["patterned", "4096", "205627", "ffd22f4511c8c6191bda3043261e11c7cfd413e6456c14760674065b7e8f70d6"],
        ["patterned", "65536", "11685", "5eba650f4c82810ab2c81955d1b4a52ebec663906ea06e696ca4b32507e02e3e"],
        ["random", "1048576", "101386", "b43608220758230da136597c6713ebc7f73ba77d27d685fb4e3521e1d94e39a1"],
        ["random", "131072", "101386", "718130aa2b76b3a39e60e813dfe1231ff9404e93e89d180dd67f8e746a1cb3a7"],
        ["random", "4096", "101386", "2e008deb633bd9d88ea3fdcc7a7ccc2df7b3a990d31eebb14dfa3da2f0409f01"],
        ["random", "65536", "101386", "efafcff831a2ee2c97e024c03864d5babea209737f74fad590c27901818d26dd"],
        ["text", "1048576", "49970", "b968fc9798a162777f75b747cceccc1501367e62a5b2ccddb3cae602afbbbc1c"],
        ["text", "4096", "56683", "12aa26a26c51b7f50556e780c9982de420c1382bce1c4c430d85240f94a313cf"],
        ["text", "524288", "49970", "4f407c96dfd8cf26e0141d9e886f31d833188054a01de1dc13c7dc9f0ebe12af"],
        ["text", "65536", "50888", "da3047e3d3822aba9e6a0d349cccdc95a6a8b2dd5dab19be07d5e4ce7cdd814e"],
    ];

    [Fact]
    public void TestMatchesJavaSdk()
    {
        var inputs = ZlibDeflaterTest.Inputs().ToDictionary(x => x.Item1, x => x.Item2);
        foreach (var v in VECTORS)
        {
            byte[] data = inputs[v[0]];
            int dict = int.Parse(v[1]);
            var enc = new LzmaEncoder();
            enc.SetEndMarkerMode(true);
            assertTrue(enc.SetDictionarySize(dict));
            var ms = new MemoryStream();
            enc.WriteCoderProperties(ms);
            enc.Code(new MemoryStream(data), ms, -1, -1, null);
            byte[] c = ms.ToArray();
            assertEquals(v[0] + "/" + dict, long.Parse(v[2]), (long)c.Length);
            assertEquals(v[0] + "/" + dict, v[3], Convert.ToHexString(SHA256.HashData(c)).ToLowerInvariant());

            // Round trip through the decoder.
            var dec = new LzmaDecoder();
            assertTrue(dec.SetDecoderProperties(c[..5]));
            var back = new MemoryStream();
            assertTrue(dec.Code(new MemoryStream(c, 5, c.Length - 5), back, -1));
            assertArrayEquals(data, back.ToArray());
        }
    }

    [Fact]
    public void TestOutSizeLimitAndCorruption()
    {
        var data = ZlibDeflaterTest.Inputs().First(x => x.Item1 == "text").Item2;
        var enc = new LzmaEncoder();
        enc.SetEndMarkerMode(true);
        enc.SetDictionarySize(1 << 20);
        var ms = new MemoryStream();
        enc.WriteCoderProperties(ms);
        enc.Code(new MemoryStream(data), ms, -1, -1, null);
        byte[] c = ms.ToArray();
        // Stops after at least outSize bytes (a match may overrun it), like the SDK.
        var dec = new LzmaDecoder();
        dec.SetDecoderProperties(c[..5]);
        var part = new MemoryStream();
        assertTrue(dec.Code(new MemoryStream(c, 5, c.Length - 5), part, 1000));
        assertTrue(part.Length >= 1000 && part.Length < 1000 + 273);
        assertArrayEquals(data[..(int)part.Length], part.ToArray());
        // Garbage decodes to an error, not an exception.
        var junk = new byte[2000];
        new JavaRandom(3).NextBytes(junk);
        var dec2 = new LzmaDecoder();
        dec2.SetDecoderProperties(c[..5]);
        assertFalse(dec2.Code(new MemoryStream(junk), new MemoryStream(), -1));
    }
}
