// Port of freenet.clients.http.ImageCreatorToadlet: "/imagecreator/?text=..&width=..&height=.."
// returns a PNG with the text in white on black, at the largest size that fits (the content
// filter uses it to replace images). Java draws with Java2D in the default font; .NET has no
// portable drawing API, so this scales a built-in 5x7 bitmap font and writes the PNG itself.
using System.Buffers.Binary;
using System.IO.Compression;
using Freenet.Client;
using Freenet.Compat;
using Freenet.Support;
using Freenet.Support.Api;

namespace Freenet.Clients.Http;

public partial class ImageCreatorToadlet : Toadlet
{
    private const string ROOT_URL = "/imagecreator/";

    /// <summary>The default width.</summary>
    public const int DEFAULT_WIDTH = 100;

    /// <summary>The default height.</summary>
    public const int DEFAULT_HEIGHT = 100;

    private const short WIDTH_AND_HEIGHT_LIMIT = 3500;

    /// <summary>The last modification time of the class (for the client-side cache).</summary>
    public static readonly JavaDate LAST_MODIFIED = new(1593361729000L);

    protected internal ImageCreatorToadlet(IHighLevelSimpleClient client) : base(client) { }

    public override void HandleMethodGET(JavaURI uri, IHTTPRequest req, IToadletContext ctx)
    {
        bool needsGeneration = true;
        if (ctx.GetHeaders().ContainsKey("if-modified-since"))
        {
            try
            {
                if (ToadletContextImpl.ParseHTTPDate(ctx.GetHeaders().GetFirst("if-modified-since")).CompareTo(LAST_MODIFIED) == 0)
                {
                    ctx.SendReplyHeadersStatic(304, "Not Modified", null, "image/png", 0, LAST_MODIFIED);
                    needsGeneration = false;
                }
            }
            catch (FormatException)
            {
                // regenerate
            }
        }
        if (!needsGeneration) return;
        string text = req.GetParam("text");
        int requiredWidth = req.GetParam("width") != "" ? Java.ParseInt(StripPx(req.GetParam("width"))) : DEFAULT_WIDTH;
        int requiredHeight = req.GetParam("height") != "" ? Java.ParseInt(StripPx(req.GetParam("height"))) : DEFAULT_HEIGHT;
        if (requiredWidth <= 0 || requiredHeight <= 0)
        {
            WriteHTMLReply(ctx, 400, "Bad request", "Illegal argument");
            return; // Java goes on and fails in BufferedImage; stop here instead
        }
        if (requiredWidth > WIDTH_AND_HEIGHT_LIMIT || requiredHeight > WIDTH_AND_HEIGHT_LIMIT)
        {
            WriteHTMLReply(ctx, 400, "Bad request", "Too large (max " + WIDTH_AND_HEIGHT_LIMIT + "x" + WIDTH_AND_HEIGHT_LIMIT + "px)");
            return;
        }
        byte[] png = Render(text, requiredWidth, requiredHeight);
        IBucket data = ctx.GetBucketFactory().MakeBucket(-1);
        using (Stream os = data.GetOutputStream()) os.Write(png, 0, png.Length);
        var headers = new MultiValueTable<string, string>();
        ctx.SendReplyHeadersStatic(200, "OK", headers, "image/png", data.Size(), LAST_MODIFIED);
        ctx.WriteData(data);
    }

    private static string StripPx(string s) => s.EndsWith("px", StringComparison.Ordinal) ? s[..^2] : s;

    public override string Path() => ROOT_URL;

    /// <summary>White text on black, centred, with the largest whole-pixel scale that fits.</summary>
    internal static byte[] Render(string text, int width, int height)
    {
        var pix = new byte[width * height]; // 0 black, 1 white
        if (!string.IsNullOrEmpty(text))
        {
            int cols = text.Length * 6 - 1; // 5 columns per glyph, 1 between
            int scale = Math.Max(1, Math.Min(width / Math.Max(1, cols), height / 7));
            int tw = cols * scale, th = 7 * scale;
            int x0 = width / 2 - tw / 2, y0 = height / 2 - th / 2;
            for (int i = 0; i < text.Length; i++)
            {
                ushort[] g = Glyph(text[i]);
                for (int row = 0; row < 7; row++)
                    for (int col = 0; col < 5; col++)
                    {
                        if ((g[row] & (0x10 >> col)) == 0) continue;
                        for (int dy = 0; dy < scale; dy++)
                            for (int dx = 0; dx < scale; dx++)
                            {
                                int x = x0 + (i * 6 + col) * scale + dx, y = y0 + row * scale + dy;
                                if (x >= 0 && y >= 0 && x < width && y < height) pix[y * width + x] = 1;
                            }
                    }
            }
        }
        return EncodePng(pix, width, height);
    }

    /// <summary>An 8-bit RGB PNG (as ImageIO writes TYPE_INT_RGB images).</summary>
    private static byte[] EncodePng(byte[] pix, int width, int height)
    {
        var raw = new byte[height * (1 + width * 3)];
        int o = 0;
        for (int y = 0; y < height; y++)
        {
            raw[o++] = 0; // filter: none
            for (int x = 0; x < width; x++)
            {
                byte v = pix[y * width + x] == 1 ? (byte)255 : (byte)0;
                raw[o++] = v; raw[o++] = v; raw[o++] = v;
            }
        }
        var idat = new MemoryStream();
        using (var z = new ZLibStream(idat, CompressionLevel.Optimal, true)) z.Write(raw, 0, raw.Length);
        var ms = new MemoryStream();
        ms.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        var ihdr = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(ihdr, width);
        BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(4), height);
        ihdr[8] = 8; // bit depth
        ihdr[9] = 2; // colour type: RGB
        Chunk(ms, "IHDR", ihdr);
        Chunk(ms, "IDAT", idat.ToArray());
        Chunk(ms, "IEND", []);
        return ms.ToArray();
    }

    private static void Chunk(Stream s, string type, byte[] data)
    {
        var len = new byte[4];
        BinaryPrimitives.WriteInt32BigEndian(len, data.Length);
        s.Write(len);
        byte[] t = System.Text.Encoding.ASCII.GetBytes(type);
        s.Write(t);
        s.Write(data);
        uint crc = Crc(Crc(0xFFFFFFFFu, t), data) ^ 0xFFFFFFFFu;
        var c = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(c, crc);
        s.Write(c);
    }

    private static readonly uint[] CrcTable = MakeCrcTable();

    private static uint[] MakeCrcTable()
    {
        var t = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            uint c = n;
            for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            t[n] = c;
        }
        return t;
    }

    private static uint Crc(uint crc, byte[] buf)
    {
        foreach (byte b in buf) crc = CrcTable[(crc ^ b) & 0xFF] ^ (crc >> 8);
        return crc;
    }

    private static ushort[] Glyph(char c)
    {
        c = char.ToUpperInvariant(c);
        return Font.TryGetValue(c, out var g) ? g : Font['?'];
    }

    // 5x7 glyphs, one row per entry, bit 4 = leftmost column.
    private static readonly Dictionary<char, ushort[]> Font = new()
    {
        [' '] = [0, 0, 0, 0, 0, 0, 0],
        ['!'] = [4, 4, 4, 4, 4, 0, 4],
        ['"'] = [10, 10, 0, 0, 0, 0, 0],
        ['#'] = [10, 31, 10, 10, 31, 10, 0],
        ['%'] = [25, 26, 2, 4, 8, 11, 19],
        ['&'] = [12, 18, 20, 8, 21, 18, 13],
        ['\''] = [4, 4, 0, 0, 0, 0, 0],
        ['('] = [2, 4, 8, 8, 8, 4, 2],
        [')'] = [8, 4, 2, 2, 2, 4, 8],
        ['*'] = [0, 4, 21, 14, 21, 4, 0],
        ['+'] = [0, 4, 4, 31, 4, 4, 0],
        [','] = [0, 0, 0, 0, 12, 4, 8],
        ['-'] = [0, 0, 0, 31, 0, 0, 0],
        ['.'] = [0, 0, 0, 0, 0, 12, 12],
        ['/'] = [1, 1, 2, 4, 8, 16, 16],
        ['0'] = [14, 17, 19, 21, 25, 17, 14],
        ['1'] = [4, 12, 4, 4, 4, 4, 14],
        ['2'] = [14, 17, 1, 2, 4, 8, 31],
        ['3'] = [31, 2, 4, 2, 1, 17, 14],
        ['4'] = [2, 6, 10, 18, 31, 2, 2],
        ['5'] = [31, 16, 30, 1, 1, 17, 14],
        ['6'] = [6, 8, 16, 30, 17, 17, 14],
        ['7'] = [31, 1, 2, 4, 8, 8, 8],
        ['8'] = [14, 17, 17, 14, 17, 17, 14],
        ['9'] = [14, 17, 17, 15, 1, 2, 12],
        [':'] = [0, 12, 12, 0, 12, 12, 0],
        [';'] = [0, 12, 12, 0, 12, 4, 8],
        ['<'] = [2, 4, 8, 16, 8, 4, 2],
        ['='] = [0, 0, 31, 0, 31, 0, 0],
        ['>'] = [8, 4, 2, 1, 2, 4, 8],
        ['?'] = [14, 17, 1, 2, 4, 0, 4],
        ['@'] = [14, 17, 1, 13, 21, 21, 14],
        ['A'] = [14, 17, 17, 17, 31, 17, 17],
        ['B'] = [30, 17, 17, 30, 17, 17, 30],
        ['C'] = [14, 17, 16, 16, 16, 17, 14],
        ['D'] = [28, 18, 17, 17, 17, 18, 28],
        ['E'] = [31, 16, 16, 30, 16, 16, 31],
        ['F'] = [31, 16, 16, 30, 16, 16, 16],
        ['G'] = [14, 17, 16, 23, 17, 17, 15],
        ['H'] = [17, 17, 17, 31, 17, 17, 17],
        ['I'] = [14, 4, 4, 4, 4, 4, 14],
        ['J'] = [7, 2, 2, 2, 2, 18, 12],
        ['K'] = [17, 18, 20, 24, 20, 18, 17],
        ['L'] = [16, 16, 16, 16, 16, 16, 31],
        ['M'] = [17, 27, 21, 21, 17, 17, 17],
        ['N'] = [17, 17, 25, 21, 19, 17, 17],
        ['O'] = [14, 17, 17, 17, 17, 17, 14],
        ['P'] = [30, 17, 17, 30, 16, 16, 16],
        ['Q'] = [14, 17, 17, 17, 21, 18, 13],
        ['R'] = [30, 17, 17, 30, 20, 18, 17],
        ['S'] = [15, 16, 16, 14, 1, 1, 30],
        ['T'] = [31, 4, 4, 4, 4, 4, 4],
        ['U'] = [17, 17, 17, 17, 17, 17, 14],
        ['V'] = [17, 17, 17, 17, 17, 10, 4],
        ['W'] = [17, 17, 17, 21, 21, 21, 10],
        ['X'] = [17, 17, 10, 4, 10, 17, 17],
        ['Y'] = [17, 17, 17, 10, 4, 4, 4],
        ['Z'] = [31, 1, 2, 4, 8, 16, 31],
        ['['] = [14, 8, 8, 8, 8, 8, 14],
        [']'] = [14, 2, 2, 2, 2, 2, 14],
        ['_'] = [0, 0, 0, 0, 0, 0, 31],
    };
}
