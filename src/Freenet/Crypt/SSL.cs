using System.Net.Security;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Freenet.Config;
using Freenet.Compat;
using Freenet.Support;
using Freenet.Support.Api;

namespace Freenet.Crypt;

/// <summary>
/// TLS for the node's servers (FProxy, FCP, TMCI). The certificate and key live in a PKCS#12
/// keystore (default datastore/certs, the same format as the Java node's), created with a
/// self-signed EC P-256 certificate when SSL is first enabled.
/// </summary>
/// <remarks>
/// .NET does TLS on streams rather than with SSL server sockets: servers accept a plain socket
/// and call <see cref="AuthenticateAsServer"/>. TLS 1.2 and 1.3 are allowed (Java's "TLSv1.2"
/// context allowed only 1.2).
/// </remarks>
public static class SSL
{
    private const int KEY_SIZE = 256; // EC P-256
    private const long CERTIFICATE_LIFETIME = 10L * 365 * 24 * 60 * 60; // 10 years, in seconds
    private const string CERTIFICATE_CN = "Freenet";
    private const string CERTIFICATE_OU = "Freenet";
    private const string CHAIN_ALIAS = "freenet";

    private static volatile bool enable;
    private static X509Certificate2? certificate; // with private key; null until the keystore has one
    private static volatile bool contextReady;
    private static string keyStore = "datastore/certs";
    private static string keyStorePass = "freenet";
    private static string keyPass = "freenet";
    private static int HSTSMaxAge;
    private static readonly object sync = new();

    /// <summary>Whether TLS can be used (enabled and a certificate is loaded).</summary>
    public static bool Available() => contextReady;

    public static string GetHSTSHeader() => enable && Available() && HSTSMaxAge > 0 ? "max-age=" + HSTSMaxAge : "";

    public static void Init(SubConfig sslConfig)
    {
        int configItemOrder = 0;
        sslConfig.Register("sslEnable", false, configItemOrder++, true, true, "SSL.enable", "SSL.enable", BooleanCallback.From(() => enable, newValue =>
        {
            if (enable == newValue) return;
            enable = newValue;
            if (enable)
            {
                try
                {
                    LoadKeyStoreAndCreateCertificate();
                    CreateSSLContext();
                }
                catch (Exception e)
                {
                    enable = false;
                    Console.WriteLine(e);
                    Logger.Error(typeof(SSL), "SSL could not be enabled", e);
                    ThrowConfigError("SSL could not be enabled", e);
                }
            }
            else
            {
                lock (sync)
                {
                    contextReady = false;
                    certificate = null;
                }
            }
        }));
        sslConfig.Register("sslKeyStore", "datastore/certs", configItemOrder++, true, true, "SSL.keyStore", "SSL.keyStoreLong", StringCallback.From(() => keyStore, newKeyStore =>
        {
            if (newKeyStore == keyStore) return;
            string oldKeyStore = keyStore;
            keyStore = newKeyStore;
            try
            {
                LoadKeyStore();
            }
            catch (Exception e)
            {
                keyStore = oldKeyStore;
                Console.WriteLine(e);
                Logger.Error(typeof(SSL), "Keystore file could not be changed", e);
                ThrowConfigError("Keystore file could not be changed", e);
            }
        }));
        sslConfig.Register("sslKeyStorePass", "freenet", configItemOrder++, true, true, "SSL.keyStorePass", "SSL.keyStorePass", StringCallback.From(() => keyStorePass, newKeyStorePass =>
        {
            if (newKeyStorePass == keyStorePass) return;
            string oldKeyStorePass = keyStorePass;
            keyStorePass = newKeyStorePass;
            try
            {
                StoreKeyStore();
            }
            catch (Exception e)
            {
                keyStorePass = oldKeyStorePass;
                Console.WriteLine(e);
                Logger.Error(typeof(SSL), "Keystore password could not be changed", e);
                ThrowConfigError("Keystore password could not be changed", e);
            }
        }));
        sslConfig.Register("sslKeyPass", "freenet", configItemOrder++, true, true, "SSL.keyPass", "SSL.keyPass", StringCallback.From(() => keyPass, newKeyPass =>
        {
            if (newKeyPass == keyPass) return;
            string oldKeyPass = keyPass;
            keyPass = newKeyPass;
            try
            {
                // A PKCS#12 file written by .NET has one password; the key password is kept for
                // compatibility and used as a fallback when loading.
                CreateSSLContext();
            }
            catch (Exception e)
            {
                keyPass = oldKeyPass;
                Console.WriteLine(e);
                Logger.Error(typeof(SSL), "Private key password could not be changed", e);
                ThrowConfigError("Private key password could not be changed", e);
            }
        }));
        sslConfig.Register("sslHSTS", 0, configItemOrder++, true, true, "SSL.HSTS", "SSL.HSTSLong", IntCallback.From(() => HSTSMaxAge, newHSTSMaxAge =>
        {
            if (newHSTSMaxAge < 0) ThrowConfigError("HSTS Max age must be not less than 0", new ArgumentException());
            else HSTSMaxAge = newHSTSMaxAge;
        }), false);

        enable = sslConfig.GetBoolean("sslEnable");
        keyStore = sslConfig.GetString("sslKeyStore");
        keyStorePass = sslConfig.GetString("sslKeyStorePass");
        keyPass = sslConfig.GetString("sslKeyPass");
        HSTSMaxAge = sslConfig.GetInt("sslHSTS");

        try
        {
            LoadKeyStore();
            CreateSSLContext();
        }
        catch (Exception e)
        {
            Logger.Error(typeof(SSL), "Keystore cannot be loaded, SSL will be disabled", e);
        }
        finally
        {
            if (enable && !Available()) Logger.Error(typeof(SSL), "SSL cannot be enabled!");
            else if (enable) Logger.Normal(typeof(SSL), "SSL is enabled.");
            sslConfig.FinishedInitialization();
        }
    }

    /// <summary>
    /// The Java node allows only ECDHE with AES-GCM (SSLNetworkInterface.ALLOWED_CIPHERS); TLS 1.3's
    /// AEAD suites are added. Where the OS does not let us choose suites (Windows: SChannel), its
    /// defaults are used.
    /// </summary>
    private static readonly CipherSuitesPolicy? CipherPolicy = CreateCipherPolicy();

    private static CipherSuitesPolicy? CreateCipherPolicy()
    {
        try
        {
            return new CipherSuitesPolicy(
            [
                TlsCipherSuite.TLS_ECDHE_ECDSA_WITH_AES_256_GCM_SHA384,
                TlsCipherSuite.TLS_ECDHE_ECDSA_WITH_AES_128_GCM_SHA256,
                TlsCipherSuite.TLS_ECDHE_RSA_WITH_AES_256_GCM_SHA384,
                TlsCipherSuite.TLS_ECDHE_RSA_WITH_AES_128_GCM_SHA256,
                TlsCipherSuite.TLS_AES_256_GCM_SHA384,
                TlsCipherSuite.TLS_AES_128_GCM_SHA256,
                TlsCipherSuite.TLS_CHACHA20_POLY1305_SHA256,
            ]);
        }
        catch (PlatformNotSupportedException)
        {
            return null;
        }
    }

    /// <summary>Performs the server side of a TLS handshake on an accepted connection.</summary>
    public static SslStream AuthenticateAsServer(Stream inner, bool leaveInnerStreamOpen = false)
    {
        X509Certificate2 cert;
        lock (sync)
        {
            if (!contextReady || certificate == null) throw new IOException("SSL not initialized");
            cert = certificate;
        }
        var ssl = new SslStream(inner, leaveInnerStreamOpen);
        var options = new SslServerAuthenticationOptions
        {
            ServerCertificate = cert,
            ClientCertificateRequired = false,
            EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
            CertificateRevocationCheckMode = X509RevocationMode.NoCheck,
        };
        if (CipherPolicy != null) options.CipherSuitesPolicy = CipherPolicy;
        ssl.AuthenticateAsServer(options);
        return ssl;
    }

    /// <summary>The server certificate (with its private key), or null.</summary>
    public static X509Certificate2? GetCertificate()
    {
        lock (sync) return certificate;
    }

    private static X509Certificate2 LoadPkcs12(byte[] data)
    {
        // The Java node may have used different keystore and key passwords; try both.
        try
        {
            return X509CertificateLoader.LoadPkcs12(data, keyStorePass, X509KeyStorageFlags.Exportable);
        }
        catch (CryptographicException) when (keyPass != keyStorePass)
        {
            return X509CertificateLoader.LoadPkcs12(data, keyPass, X509KeyStorageFlags.Exportable);
        }
    }

    private static void LoadKeyStore()
    {
        if (!enable) return;
        lock (sync)
        {
            certificate = File.Exists(keyStore) ? LoadPkcs12(File.ReadAllBytes(keyStore)) : null;
        }
    }

    private static void LoadKeyStoreAndCreateCertificate()
    {
        if (!enable) return;
        if (File.Exists(keyStore))
        {
            lock (sync) certificate = LoadPkcs12(File.ReadAllBytes(keyStore));
        }
        else
        {
            CreateSelfSignedCertificate();
        }
    }

    private static void CreateSelfSignedCertificate()
    {
        using ECDsa key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        System.Diagnostics.Debug.Assert(key.KeySize == KEY_SIZE);
        // As in Java: subject "dc=Freenet", issuer "CN=Freenet, OU=Freenet", EKU timeStamping (critical).
        var subject = new X500DistinguishedName("DC=" + CERTIFICATE_CN);
        var issuer = new X500DistinguishedName("CN=" + CERTIFICATE_CN + ", OU=" + CERTIFICATE_OU);
        var request = new CertificateRequest(subject, key, HashAlgorithmName.SHA256);
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(new OidCollection { new Oid("1.3.6.1.5.5.7.3.8") }, true));
        long now = Java.CurrentTimeMillis();
        byte[] serial = System.Numerics.BigInteger.Parse(now.ToString()).ToByteArray(isUnsigned: true, isBigEndian: true);
        DateTimeOffset notBefore = DateTimeOffset.FromUnixTimeMilliseconds(now);
        DateTimeOffset notAfter = DateTimeOffset.FromUnixTimeMilliseconds(now + CERTIFICATE_LIFETIME * 1000);
        // Self-signed but with a different issuer name: sign with a generator over our own key.
        using X509Certificate2 cert = request.Create(issuer, X509SignatureGenerator.CreateForECDsa(key), notBefore, notAfter, serial);
        X509Certificate2 withKey = cert.CopyWithPrivateKey(key);
        lock (sync) certificate = X509CertificateLoader.LoadPkcs12(withKey.Export(X509ContentType.Pkcs12, keyStorePass), keyStorePass, X509KeyStorageFlags.Exportable);
        StoreKeyStore();
        CreateSSLContext();
    }

    private static void StoreKeyStore()
    {
        if (!enable) return;
        X509Certificate2? cert;
        lock (sync) cert = certificate;
        if (cert == null) return;
        string? dir = Path.GetDirectoryName(Path.GetFullPath(keyStore));
        if (dir != null) Directory.CreateDirectory(dir);
        File.WriteAllBytes(keyStore, cert.Export(X509ContentType.Pkcs12, keyStorePass));
    }

    private static void CreateSSLContext()
    {
        if (!enable) return;
        lock (sync)
        {
            // No certificate: can't create a TLS context.
            if (certificate == null || !certificate.HasPrivateKey) return;
            contextReady = true;
        }
    }

    private static void ThrowConfigError(string message, Exception cause)
    {
        string causeMsg = string.IsNullOrEmpty(cause.Message) ? cause.ToString() : cause.Message;
        throw new InvalidConfigValueException(string.Format("{0}: {1}", message, causeMsg));
    }
}
