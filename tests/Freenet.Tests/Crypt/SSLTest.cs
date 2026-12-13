using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;
using Freenet.Config;
using Freenet.Crypt;
using Freenet.Support;
using Xunit;
using static Freenet.Tests.JUnit;
using FConfig = Freenet.Config.Config;

namespace Freenet.Crypt.Tests;

public class SSLTest
{
    [Fact]
    public void EnableCreatesKeystoreAndHandshakes()
    {
        string dir = Path.Combine(Path.GetTempPath(), "ssltest-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var sfs = new SimpleFieldSet(true);
            sfs.PutSingle("ssl.sslKeyStore", Path.Combine(dir, "certs"));
            var config = new PersistentConfig(sfs);
            SubConfig sc = config.CreateSubConfig("ssl");
            SSL.Init(sc);
            assertFalse(SSL.Available());
            assertEquals("", SSL.GetHSTSHeader());
            sc.Set("sslHSTS", "100");
            sc.Set("sslEnable", "true");
            assertTrue(SSL.Available());
            assertEquals("max-age=100", SSL.GetHSTSHeader());
            assertTrue(File.Exists(Path.Combine(dir, "certs")));
            X509Certificate2 cert = SSL.GetCertificate()!;
            assertEquals("DC=Freenet", cert.Subject);
            assertEquals("CN=Freenet, OU=Freenet", cert.Issuer);
            assertEquals("1.2.840.10045.2.1", cert.PublicKey.Oid.Value); // EC

            // A loopback TLS handshake.
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            int port = ((IPEndPoint)listener.LocalEndpoint).Port;
            var serverTask = Task.Run(() =>
            {
                using TcpClient c = listener.AcceptTcpClient();
                using SslStream s = SSL.AuthenticateAsServer(c.GetStream());
                s.WriteByte(42);
                s.Flush();
            });
            using (var client = new TcpClient())
            {
                client.Connect(IPAddress.Loopback, port);
                using var ssl = new SslStream(client.GetStream(), false, (_, c, _, _) => c != null && c.GetCertHashString() == cert.GetCertHashString());
                ssl.AuthenticateAsClient("localhost");
                assertEquals(42, ssl.ReadByte());
            }
            serverTask.Wait(10000);
            listener.Stop();

            // Reloading the stored keystore gives the same certificate.
            var config2 = new PersistentConfig(null);
            SubConfig sc2 = config2.CreateSubConfig("ssl");
            sc2.Register("unused", "", 99, false, false, "x", "x", (Freenet.Support.Api.StringCallback?)null);
            sc.Set("sslEnable", "false");
            assertFalse(SSL.Available());
            sc.Set("sslEnable", "true");
            assertEquals(cert.GetCertHashString(), SSL.GetCertificate()!.GetCertHashString());
            Assert.Throws<InvalidConfigValueException>(() => sc.Set("sslHSTS", "-1"));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }
}
