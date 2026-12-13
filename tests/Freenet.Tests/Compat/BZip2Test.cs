using System.Security.Cryptography;
using System.Text;
using Freenet.Compat.BZip2;
using Xunit;
using static Freenet.Tests.JUnit;

namespace Freenet.Compat.Tests;

/// <summary>
/// The bzip2 compressor must produce exactly libbzip2's output (the expected hashes are from
/// Python's bz2 module, which is libbzip2 1.0.8, at level 9).
/// </summary>
public class BZip2Test
{
    private static readonly string[][] VECTORS =
    [
        ["empty", "14", "d3dda84eb03b9738d118eb2be78e246106900493c0ae07819ad60815134a8058"],
        ["hello", "70", "f96d21aad361fe7a9afbfc9db4b543ea1ea651594badea3337f21da62c548df4"],
        ["random", "100696", "14bb40dc0fb7e6ae9633f49df98c45340de09180c85049d0f7c2755b4c6e35e1"],
        ["text", "37377", "af4d8c8c5ce56438302d0eaec803e6aa9064637e64ab091914793b2a44c5ad21"],
        ["lowent", "54183", "cb01f30accff39e16153288fb1b556568419cf29d34ab71a5e107873602f7c18"],
        ["patterned", "58406", "be8ce48304d4f55ca19c3ed9f54c7d3b72094741ae1b8cf41940fda254aba9b7"],
        ["runs", "69", "3a5246af008cbe730b9558a7b111fdb39e242151bab93a3f875146fd810444b7"],
        ["same2M", "50", "cb0f7e4cea52ddc2648ed28ffb02d83660d5841f2ecb8f5410b2f8cfaef58bf8"],
        ["runmix", "26869", "eb25b6e8e3d716a43c9d34ad33f802d79720a7bdfc95d5e220f1f3136dc01e3e"],
    ];

    private static Func<uint> Lcg(uint seed)
    {
        uint x = seed;
        return () => x = unchecked(x * 1103515245u + 12345u);
    }

    private static IEnumerable<(string, byte[])> Inputs()
    {
        foreach (var x in ZlibDeflaterTest.Inputs()) yield return x;
        var runs = new List<byte>();
        runs.AddRange(Enumerable.Repeat((byte)'a', 255));
        runs.AddRange(Enumerable.Repeat((byte)'b', 256));
        runs.AddRange(Enumerable.Repeat((byte)'c', 4));
        runs.AddRange(Enumerable.Repeat((byte)'d', 1000));
        runs.AddRange(Enumerable.Repeat((byte)'e', 3));
        runs.AddRange(Encoding.ASCII.GetBytes(string.Concat(Enumerable.Repeat("xyz", 50))));
        yield return ("runs", runs.ToArray());
        yield return ("same2M", Enumerable.Repeat((byte)'Q', 2000000).ToArray());
        {
            var g = Lcg(5);
            var b = new List<byte>();
            while (b.Count < 2500000)
            {
                int n = (int)((g() >> 16) % 300) + 1;
                int c = (int)((g() >> 24) & 15);
                b.AddRange(Enumerable.Repeat((byte)(65 + c), n));
            }
            yield return ("runmix", b.Take(2500000).ToArray());
        }
    }

    [Fact]
    public void TestMatchesLibbzip2()
    {
        var inputs = Inputs().ToDictionary(x => x.Item1, x => x.Item2);
        var r = new JavaRandom(7);
        foreach (var v in VECTORS)
        {
            byte[] data = inputs[v[0]];
            var ms = new MemoryStream();
            var bz = new BZip2OutputStream(ms);
            int off = 0;
            while (off < data.Length)
            {
                int n = System.Math.Min(data.Length - off, r.NextInt(100000) + 1);
                bz.Write(data, off, n);
                off += n;
            }
            bz.Finish();
            byte[] c = ms.ToArray();
            assertEquals(v[0], long.Parse(v[1]), (long)c.Length);
            assertEquals(v[0], v[2], Convert.ToHexString(SHA256.HashData(c)).ToLowerInvariant());

            var back = new MemoryStream();
            using (var bin = new BZip2InputStream(new MemoryStream(c))) bin.CopyTo(back);
            assertArrayEquals(v[0], data, back.ToArray());
        }
    }

    [Fact]
    public void TestCorruptionDetected()
    {
        var data = Inputs().First(x => x.Item1 == "text").Item2;
        var ms = new MemoryStream();
        using (var bz = new BZip2OutputStream(ms)) bz.Write(data);
        byte[] c = ms.ToArray();
        c[c.Length / 2] ^= 0x10;
        Assert.ThrowsAny<IOException>(() =>
        {
            using var bin = new BZip2InputStream(new MemoryStream(c));
            bin.CopyTo(Stream.Null);
        });
    }
}
