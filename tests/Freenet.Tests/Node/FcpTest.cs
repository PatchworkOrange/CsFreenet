using System.Net;
using System.Net.Sockets;
using System.Text;
using Freenet.Crypt;
using Freenet.Support;
using Xunit;

namespace Freenet.Node.Tests;

/// <summary>Talks FCP 2.0 to a test node over TCP, as a client application would.</summary>
public class FcpTest
{
    private static int FreeTcpPort()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        int port = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return port;
    }

    internal sealed class FcpClient : IDisposable
    {
        private readonly TcpClient tcp;
        private readonly Stream s;

        public FcpClient(int port)
        {
            tcp = new TcpClient();
            var deadline = DateTime.UtcNow.AddSeconds(30);
            while (true)
            {
                try { tcp.Connect(IPAddress.Loopback, port); break; }
                catch (SocketException) when (DateTime.UtcNow < deadline) { Thread.Sleep(200); }
            }
            s = tcp.GetStream();
            s.ReadTimeout = 60_000;
        }

        public void Send(string header, params string[] fields) => SendWithData(header, null, fields);

        public void SendWithData(string header, byte[]? data, params string[] fields)
        {
            var sb = new StringBuilder(header).Append('\n');
            foreach (var f in fields) sb.Append(f).Append('\n');
            sb.Append(data != null ? "Data\n" : "EndMessage\n");
            var b = Encoding.UTF8.GetBytes(sb.ToString());
            s.Write(b, 0, b.Length);
            if (data != null) s.Write(data, 0, data.Length);
            s.Flush();
        }

        private string ReadLine()
        {
            var ms = new MemoryStream();
            while (true)
            {
                int c = s.ReadByte();
                if (c < 0) throw new EndOfStreamException();
                if (c == '\n') break;
                ms.WriteByte((byte)c);
            }
            return Encoding.UTF8.GetString(ms.ToArray());
        }

        /// <summary>Reads one message: (name, fields, data or null).</summary>
        public (string Name, Dictionary<string, string> Fields, byte[]? Data) Read()
        {
            string name = ReadLine();
            var fields = new Dictionary<string, string>();
            while (true)
            {
                string line = ReadLine();
                if (line == "EndMessage") return (name, fields, null);
                if (line == "Data")
                {
                    var data = new byte[long.Parse(fields["DataLength"])];
                    int off = 0;
                    while (off < data.Length) off += s.Read(data, off, data.Length - off);
                    return (name, fields, data);
                }
                int eq = line.IndexOf('=');
                fields[line[..eq]] = line[(eq + 1)..];
            }
        }

        /// <summary>
        /// Reads the outcome of a ClientPut: the PutSuccessful (or PutFailed/ProtocolError) and the
        /// final URI. As in fred, the URI can come in a URIGenerated after PutSuccessful (the
        /// "Got URI" callback runs on another thread), so wait for it if PutSuccessful lacks it.
        /// </summary>
        public (string Name, string? Uri, Dictionary<string, string> Fields) ReadPutResult()
        {
            string? uri = null;
            while (true)
            {
                var m = ReadUntil("URIGenerated", "PutSuccessful", "PutFailed", "ProtocolError");
                if (m.Name == "URIGenerated")
                {
                    uri ??= m.Fields["URI"];
                    continue;
                }
                if (m.Name == "PutSuccessful")
                {
                    if (m.Fields.TryGetValue("URI", out var u)) uri = u;
                    while (uri == null) uri = ReadUntil("URIGenerated").Fields["URI"];
                }
                return (m.Name, uri, m.Fields);
            }
        }

        /// <summary>Reads until a message with one of the names arrives (skipping progress messages).</summary>
        public (string Name, Dictionary<string, string> Fields, byte[]? Data) ReadUntil(params string[] names)
        {
            while (true)
            {
                var m = Read();
                if (names.Contains(m.Name)) return m;
            }
        }

        public void Dispose() => tcp.Dispose();
    }

    [Fact]
    public void HelloInsertAndFetchOverFcp()
    {
        var random = new DummyRandomSource(5050);
        NodeStarter.GlobalTestInit(TestNodeStartupTest.BaseDir, false, LogLevel.ERROR, Environment.GetEnvironmentVariable("FCS_LOG") ?? "", true, random);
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
            enableFCP = true,
            fcpPort = fcpPort,
        };
        Node node = NodeStarter.CreateTestNode(p);
        try
        {
            node.Start(true);
            using var fcp = new FcpClient(fcpPort);

            fcp.Send("ClientHello", "Name=fcs-test", "ExpectedVersion=2.0");
            var hello = fcp.Read();
            Assert.Equal("NodeHello", hello.Name);
            Assert.Equal("2.0", hello.Fields["FCPVersion"]);
            Assert.Equal("Fred", hello.Fields["Node"]);

            fcp.Send("GenerateSSK", "Identifier=ssk1");
            var keypair = fcp.ReadUntil("SSKKeypair");
            Assert.StartsWith("SSK@", keypair.Fields["InsertURI"]);
            Assert.StartsWith("SSK@", keypair.Fields["RequestURI"]);

            byte[] data = Encoding.UTF8.GetBytes("Hello over FCP from the C# node!");
            fcp.SendWithData("ClientPut", data, "URI=CHK@", "Identifier=put1", "Verbosity=0", "UploadFrom=direct",
                "LocalRequestOnly=true", "Metadata.ContentType=text/plain", "DataLength=" + data.Length);
            var put = fcp.ReadPutResult();
            Assert.True(put.Name == "PutSuccessful", put.Name + " " + string.Join(",", put.Fields.Select(kv => kv.Key + "=" + kv.Value)));
            string uri = put.Uri!;
            Assert.StartsWith("CHK@", uri);

            fcp.Send("ClientGet", "URI=" + uri, "Identifier=get1", "ReturnType=direct", "LocalRequestOnly=true", "Verbosity=0");
            var got = fcp.ReadUntil("AllData", "GetFailed", "ProtocolError");
            Assert.True(got.Name == "AllData", got.Name + " " + string.Join(",", got.Fields.Select(kv => kv.Key + "=" + kv.Value)));
            Assert.Equal(data, got.Data);
        }
        finally
        {
            node.Park();
        }
    }
}
