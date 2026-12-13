using System.Net;
using System.Net.Sockets;
using System.Text;
using Freenet.Crypt;
using Freenet.Support;
using Xunit;

namespace Freenet.Node.Tests;

/// <summary>Fetches pages of the web interface (FProxy) from a test node over HTTP, as a browser would.</summary>
public class FProxyTest
{
    private static int FreeTcpPort()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        int port = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return port;
    }

    /// <summary>A plain HTTP/1.1 GET (no client library, so we see exactly what the node sends).</summary>
    private static (int Status, Dictionary<string, string> Headers, byte[] Body) Get(int port, string path)
    {
        var deadline = DateTime.UtcNow.AddSeconds(30);
        var tcp = new TcpClient();
        while (true)
        {
            try { tcp.Connect(IPAddress.Loopback, port); break; }
            catch (SocketException) when (DateTime.UtcNow < deadline) { Thread.Sleep(200); }
        }
        using (tcp)
        {
            var s = tcp.GetStream();
            s.ReadTimeout = 60_000;
            byte[] req = Encoding.ASCII.GetBytes("GET " + path + " HTTP/1.1\r\nHost: 127.0.0.1:" + port + "\r\nConnection: close\r\nAccept-Encoding: identity\r\n\r\n");
            s.Write(req);
            var ms = new MemoryStream();
            s.CopyTo(ms);
            byte[] all = ms.ToArray();
            int split = IndexOf(all, "\r\n\r\n"u8.ToArray());
            Assert.True(split > 0, "no end of headers in: " + Encoding.ASCII.GetString(all, 0, Math.Min(all.Length, 300)));
            string[] lines = Encoding.ASCII.GetString(all, 0, split).Split("\r\n");
            int status = int.Parse(lines[0].Split(' ')[1]);
            var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var l in lines.Skip(1))
            {
                int c = l.IndexOf(':');
                if (c > 0) headers[l[..c].Trim()] = l[(c + 1)..].Trim();
            }
            byte[] body = all[(split + 4)..];
            if (headers.TryGetValue("Transfer-Encoding", out var te) && te.Contains("chunked")) body = Dechunk(body);
            if (status >= 400) Console.Error.WriteLine("HTTP " + status + " for " + path + ":\n" + Encoding.UTF8.GetString(body));
            return (status, headers, body);
        }
    }

    private static byte[] Dechunk(byte[] b)
    {
        var o = new MemoryStream();
        int i = 0;
        while (i < b.Length)
        {
            int eol = IndexOf(b, "\r\n"u8.ToArray(), i);
            int n = Convert.ToInt32(Encoding.ASCII.GetString(b, i, eol - i).Split(';')[0].Trim(), 16);
            if (n == 0) break;
            o.Write(b, eol + 2, n);
            i = eol + 2 + n + 2;
        }
        return o.ToArray();
    }

    private static int IndexOf(byte[] hay, byte[] needle, int from = 0)
    {
        for (int i = from; i <= hay.Length - needle.Length; i++)
        {
            int j = 0;
            while (j < needle.Length && hay[i + j] == needle[j]) j++;
            if (j == needle.Length) return i;
        }
        return -1;
    }

    [Fact]
    public void ServesWelcomePageAndStaticFiles()
    {
        var random = new DummyRandomSource(6060);
        NodeStarter.GlobalTestInit(TestNodeStartupTest.BaseDir, false, LogLevel.ERROR, Environment.GetEnvironmentVariable("FCS_LOG") ?? "", true, random);
        int httpPort = FreeTcpPort();
        int fcpPort = FreeTcpPort();
        var p = new NodeStarter.TestNodeParameters
        {
            port = TestNodeStartupTest.FreeUdpPort(),
            baseDirectory = TestNodeStartupTest.BaseDir,
            maxHTL = 5,
            random = random,
            executor = new PooledExecutor(),
            storeSize = 1024 * 1024,
            ramStore = true,
            enableULPRs = true,
            enablePerNodeFailureTables = true,
            ipAddressOverride = "127.0.0.1",
            enableFProxy = true,
            enableFCP = true, // the queue pages need the FCP server
            fcpPort = fcpPort,
            fproxyPort = httpPort,
        };
        Node node = NodeStarter.CreateTestNode(p);
        try
        {
            node.Start(true);

            // A static file, byte for byte from the embedded resources.
            var css = Get(httpPort, "/static/reset.css");
            Assert.Equal(200, css.Status);
            Assert.StartsWith("text/css", css.Headers["Content-Type"]);
            using (var res = typeof(Node).Assembly.GetManifestResourceStream("freenet/clients/http/staticfiles/reset.css")!)
            {
                var expected = new MemoryStream();
                res.CopyTo(expected);
                Assert.Equal(expected.ToArray(), css.Body);
            }

            // The node's home page (the first-time wizard may redirect there first).
            var home = Get(httpPort, "/");
            if (home.Status is 301 or 302 or 307)
            {
                string loc = home.Headers["Location"];
                Assert.False(string.IsNullOrEmpty(loc));
                home = Get(httpPort, new Uri(new Uri("http://127.0.0.1:" + httpPort + "/"), loc).PathAndQuery);
            }
            Assert.Equal(200, home.Status);
            Assert.StartsWith("text/html", home.Headers["Content-Type"]);
            string html = Encoding.UTF8.GetString(home.Body);
            Assert.True(html.Contains("<html"), "page lacks <html");
            Assert.True(html.Contains("</html>"), "page lacks </html>");
            Assert.True(html.Contains("formPassword"), "page lacks formPassword");

            // Every page of the menu renders (no internal errors). Not /stats/ or /?latestlog: they read
            // the "logger" config, which test nodes (as in fred) don't have; smoke_launcher.sh covers them.
            foreach (string page in new[] { "/config/node", "/config/fproxy", "/friends/", "/strangers/", "/queue/",
                         "/uploads/", "/downloads/", "/translation/", "/alerts/", "/seclevels/", "/wizard/",
                         "/bookmarkEditor/", "/diagnostic/", "/addfriend/", "/chat/", "/insertsite/", "/filterfile/", "/external-link/",
                         "/imagecreator/?text=Freenet&width=120&height=40" })
            {
                var r = Get(httpPort, page);
                Console.WriteLine("GET " + page + " -> " + r.Status);
                Assert.True(r.Status < 400, page + " gave HTTP " + r.Status);
            }
            var png = Get(httpPort, "/imagecreator/?text=Freenet&width=120&height=40");
            Assert.Equal(200, png.Status);
            Assert.Equal("image/png", png.Headers["Content-Type"]);
            Assert.Equal(new byte[] { 0x89, (byte)'P', (byte)'N', (byte)'G' }, png.Body[..4]);

            // A freesite page through FProxy: inserted over FCP, fetched over HTTP and content-filtered.
            string sitePage = "<html><head><title>FProxy test page</title></head><body><p>Hello from a C# node</p>" +
                          "<script>alert('scripts must not survive the filter')</script></body></html>";
            string uri;
            using (var fcp = new FcpTest.FcpClient(fcpPort))
            {
                fcp.Send("ClientHello", "Name=fproxy-test", "ExpectedVersion=2.0");
                Assert.Equal("NodeHello", fcp.Read().Name);
                byte[] data = Encoding.UTF8.GetBytes(sitePage);
                fcp.SendWithData("ClientPut", data, "URI=CHK@", "Identifier=page", "Verbosity=0", "UploadFrom=direct",
                    "LocalRequestOnly=true", "Metadata.ContentType=text/html", "DataLength=" + data.Length);
                var put = fcp.ReadPutResult();
                Assert.True(put.Name == "PutSuccessful", put.Name);
                uri = put.Uri!;
            }
            var site = Get(httpPort, "/" + uri);
            Assert.Equal(200, site.Status);
            Assert.StartsWith("text/html", site.Headers["Content-Type"]);
            string filtered = Encoding.UTF8.GetString(site.Body);
            Assert.True(filtered.Contains("Hello from a C# node"), "page text missing: " + filtered);
            Assert.True(filtered.Contains("FProxy test page"), "title missing: " + filtered);
            Assert.False(filtered.Contains("alert("), "script not filtered: " + filtered);
            if (Environment.GetEnvironmentVariable("FCS_SHOW") != null) Console.WriteLine(filtered);

            // An unknown page is a 404 from the node, not a dropped connection.
            var missing = Get(httpPort, "/static/no-such-file.css");
            Assert.Equal(404, missing.Status);
        }
        finally
        {
            node.Park();
        }
    }
}
