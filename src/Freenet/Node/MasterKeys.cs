using System.Text;
using Freenet.Compat;
using Freenet.Crypt;
using Freenet.Support;
using Freenet.Support.Api;
using Freenet.Support.IO;
using Rijndael = Freenet.Crypt.Ciphers.Rijndael;
using SHA256 = Freenet.Crypt.SHA256;

namespace Freenet.Node;

public class MasterKeysWrongPasswordException : Exception
{
}

public class MasterKeysFileSizeException : Exception
{
    public readonly bool tooBig;

    public MasterKeysFileSizeException(bool tooBig)
    {
        this.tooBig = tooBig;
    }

    public bool IsTooBig() => tooBig;

    public string SizeToString() => tooBig ? "big" : "small";
}

/// <summary>
/// Keys read from the master.keys file, which is encrypted with the user's password: the client
/// cache key, the database key and the persistent tempfiles master secret. Same file format as
/// the Java node, so an existing master.keys opens.
/// </summary>
public partial class MasterKeys
{
    // Currently we only encrypt the client cache
    internal readonly byte[] clientCacheMasterKey;
    private readonly byte[] databaseKey;
    private readonly byte[] tempfilesMasterSecret;
    internal readonly long flags;
    internal const long FLAG_ENCRYPT_DATABASE = 2;

    public MasterKeys(byte[] clientCacheKey, byte[] databaseKey, byte[] tempfilesMasterSecret, long flags)
    {
        clientCacheMasterKey = clientCacheKey;
        this.databaseKey = databaseKey;
        this.flags = flags;
        this.tempfilesMasterSecret = tempfilesMasterSecret;
    }

    /// <summary>Random keys. The RNG should be secure (any JavaRandom, so tests can use a seeded one).</summary>
    public static MasterKeys CreateRandom(JavaRandom random)
    {
        byte[] clientCacheKey = new byte[32];
        random.NextBytes(clientCacheKey);
        byte[] dbKey = new byte[32];
        random.NextBytes(dbKey);
        byte[] secret = new byte[64];
        random.NextBytes(secret);
        return new MasterKeys(clientCacheKey, dbKey, secret, 0);
    }

    public byte[] GetClientCacheMasterKey() => clientCacheMasterKey;

    internal void ClearClientCacheKeys() => Clear(clientCacheMasterKey);

    internal const int OLD_HASH_LENGTH = 4;
    internal const int HASH_LENGTH = 12;
    internal const int VERSION = 1;
    /// <summary>Sanity check</summary>
    internal const long MAX_ITERATIONS = 1L << 40;
    /// <summary>Time in ms to iterate for when encrypting a non-empty password.</summary>
    internal static int ITERATE_TIME = 1000;

    private static byte[] OuterKey(string password, byte[] salt, out MessageDigest md)
    {
        byte[] pwd = Encoding.UTF8.GetBytes(password);
        md = SHA256.GetMessageDigest();
        md.Update(pwd);
        md.Update(salt);
        return md.Digest();
    }

    private static PCFBMode Cipher(byte[] outerKey, byte[] iv)
    {
        var cipher = new Rijndael(256, 256);
        cipher.Initialize(outerKey);
        return PCFBMode.Create(cipher, iv);
    }

    /// <summary>Reads the keys, or creates a new file with random keys if there is none.</summary>
    public static MasterKeys Read(string? masterKeysFile, JavaRandom hardRandom, string password)
    {
        Console.Error.WriteLine("Trying to read master keys file...");
        if (masterKeysFile != null && System.IO.File.Exists(masterKeysFile))
        {
            long len = new FileInfo(masterKeysFile).Length;
            if (len > 1024) throw new MasterKeysFileSizeException(true);
            if (len < 32 + 32 + 8 + 32) throw new MasterKeysFileSizeException(false);
            int length = (int)len;
            try
            {
                using var fis = new FileStream(masterKeysFile, FileMode.Open, FileAccess.Read);
                var dis = new DataInputStream(fis);
                if (len == 140)
                {
                    MasterKeys old = ReadOldFormat(dis, length, hardRandom, password);
                    Console.WriteLine("Read old-format master keys file. Writing new format master.keys ...");
                    fis.Dispose();
                    old.ChangePassword(masterKeysFile, password, hardRandom);
                    return old;
                }
                if (dis.ReadInt() != VERSION) throw new IOException("Bad version for master.keys");
                long iterations = dis.ReadLong();
                if (iterations < 0 || iterations > MAX_ITERATIONS) throw new IOException("Bad iterations " + iterations + " for master.keys");
                byte[] salt = new byte[32];
                dis.ReadFully(salt);
                byte[] iv = new byte[32];
                dis.ReadFully(iv);
                byte[] dataAndHash = new byte[length - salt.Length - iv.Length - 4 - 8];
                dis.ReadFully(dataAndHash);
                byte[] outerKey = OuterKey(password, salt, out MessageDigest md);
                if (iterations > 0)
                {
                    Console.WriteLine("Decrypting master keys using password with " + iterations + " iterations...");
                    for (long i = 0; i < iterations; i++)
                    {
                        md.Update(salt);
                        md.Update(outerKey);
                        outerKey = md.Digest();
                    }
                }
                Cipher(outerKey, iv).BlockDecipher(dataAndHash, 0, dataAndHash.Length);
                byte[] data = dataAndHash.AsSpan(0, dataAndHash.Length - HASH_LENGTH).ToArray();
                byte[] hash = dataAndHash.AsSpan(data.Length).ToArray();
                Clear(dataAndHash);
                byte[] checkHash = md.Digest(data);
                if (!Fields.ByteArrayEqual(checkHash, hash, 0, 0, HASH_LENGTH))
                {
                    Clear(data);
                    Clear(hash);
                    throw new MasterKeysWrongPasswordException();
                }
                // It matches. Now decode it.
                var ddis = new DataInputStream(new MemoryStream(data));
                long flags = ddis.ReadLong();
                // At the moment there are no interesting flags.
                byte[] clientCacheKey = new byte[32];
                ddis.ReadFully(clientCacheKey);
                byte[] dbKey = new byte[32];
                ddis.ReadFully(dbKey);
                byte[] secret = new byte[64];
                bool mustWrite = false;
                if (data.Length >= 8 + 32 + 32 + 64)
                {
                    ddis.ReadFully(secret);
                }
                else
                {
                    Console.Error.WriteLine("Created new master secret for encrypted tempfiles");
                    hardRandom.NextBytes(secret);
                    mustWrite = true;
                }
                var ret = new MasterKeys(clientCacheKey, dbKey, secret, flags);
                Clear(data);
                Clear(hash);
                Console.Error.WriteLine("Read old master keys file");
                fis.Dispose();
                if (mustWrite) ret.ChangePassword(masterKeysFile, password, hardRandom);
                return ret;
            }
            catch (EOFException)
            {
                throw new MasterKeysFileSizeException(false);
            }
            catch (FileNotFoundException)
            {
                // Ok, create a new one.
            }
        }
        Console.Error.WriteLine("Creating new master keys file");
        MasterKeys created = CreateRandom(hardRandom);
        created.Write(masterKeysFile!, password, hardRandom);
        return created;
    }

    private static MasterKeys ReadOldFormat(DataInputStream dis, int length, JavaRandom hardRandom, string password)
    {
        byte[] salt = new byte[32];
        dis.ReadFully(salt);
        byte[] iv = new byte[32];
        dis.ReadFully(iv);
        byte[] dataAndHash = new byte[length - salt.Length - iv.Length];
        dis.ReadFully(dataAndHash);
        byte[] outerKey = OuterKey(password, salt, out MessageDigest md);
        Cipher(outerKey, iv).BlockDecipher(dataAndHash, 0, dataAndHash.Length);
        byte[] data = dataAndHash.AsSpan(0, dataAndHash.Length - OLD_HASH_LENGTH).ToArray();
        byte[] hash = dataAndHash.AsSpan(data.Length).ToArray();
        Clear(dataAndHash);
        byte[] checkHash = md.Digest(data);
        if (!Fields.ByteArrayEqual(checkHash, hash, 0, 0, OLD_HASH_LENGTH))
        {
            Clear(data);
            Clear(hash);
            throw new MasterKeysWrongPasswordException();
        }
        var ddis = new DataInputStream(new MemoryStream(data));
        // The old format used Fields.bytesToLong (little-endian) for the flags.
        byte[] flagsBytes = new byte[8];
        ddis.ReadFully(flagsBytes);
        long flags = Fields.BytesToLong(flagsBytes);
        byte[] clientCacheKey = new byte[32];
        ddis.ReadFully(clientCacheKey);
        byte[] dbKey = new byte[32];
        ddis.ReadFully(dbKey);
        byte[] secret = new byte[64];
        Console.Error.WriteLine("Created new master secret for encrypted tempfiles");
        hardRandom.NextBytes(secret);
        var ret = new MasterKeys(clientCacheKey, dbKey, secret, flags);
        Clear(data);
        Clear(hash);
        return ret;
    }

    public static void Clear(byte[]? buf)
    {
        if (buf == null) return; // Valid no-op, simplifies code
        Array.Clear(buf);
    }

    public void ChangePassword(string masterKeysFile, string newPassword, JavaRandom hardRandom)
    {
        Console.Error.WriteLine("Writing new master.keys file");
        Write(masterKeysFile, newPassword, hardRandom);
    }

    private void Write(string masterKeysFile, string newPassword, JavaRandom hardRandom)
    {
        // Write to a byte[], check size, then replace in-place. New IV and salt, same keys.
        var baos = new MemoryStream();
        byte[] iv = new byte[32];
        hardRandom.NextBytes(iv);
        byte[] salt = new byte[32];
        hardRandom.NextBytes(salt);
        byte[] outerKey = OuterKey(newPassword, salt, out MessageDigest md);
        long iterations = 0;
        if (newPassword.Length != 0)
        {
            long startTime = Java.CurrentTimeMillis();
            while (Java.CurrentTimeMillis() < startTime + ITERATE_TIME && iterations < MAX_ITERATIONS - 20)
            {
                for (int i = 0; i < 10; i++)
                {
                    iterations++;
                    md.Update(salt);
                    md.Update(outerKey);
                    outerKey = md.Digest();
                }
            }
            Console.WriteLine("Encrypted password with " + iterations + " iterations.");
        }
        var dos = new DataOutputStream(baos);
        dos.WriteInt(VERSION);
        dos.WriteLong(iterations);
        dos.Write(salt);
        dos.Write(iv);
        int hashedStart = salt.Length + iv.Length + 4 + 8;
        dos.WriteLong(flags);
        dos.Write(clientCacheMasterKey);
        dos.Write(databaseKey);
        dos.Write(tempfilesMasterSecret);
        dos.Flush();
        byte[] data = baos.ToArray();
        md.Update(data, hashedStart, data.Length - hashedStart);
        byte[] hash = md.Digest();
        baos.Write(hash, 0, HASH_LENGTH);
        data = baos.ToArray();
        Cipher(outerKey, iv).BlockEncipher(data, hashedStart, data.Length - hashedStart);
        using var raf = new FileStream(masterKeysFile, FileMode.OpenOrCreate, FileAccess.ReadWrite);
        raf.Seek(0, SeekOrigin.Begin);
        raf.Write(data);
        long len = raf.Length;
        if (len > data.Length)
        {
            // Overwrite the old tail before truncating.
            raf.Write(new byte[len - data.Length]);
            raf.SetLength(data.Length);
        }
        raf.Flush(true);
    }

    public static void KillMasterKeys(string masterKeysFile) => FileUtil.SecureDelete(masterKeysFile);

    public DatabaseKey CreateDatabaseKey() => new(databaseKey);

    /// <summary>Used for creating keys for persistent encrypted tempfiles.</summary>
    public MasterSecret GetPersistentMasterSecret() => new((byte[])tempfilesMasterSecret.Clone());
}

/// <summary>Derives the keys for the client layer database and plugin stores.</summary>
public class DatabaseKey
{
    private static readonly byte[] PLUGIN = Encoding.UTF8.GetBytes("PLUGIN");
    private static readonly byte[] CLIENT_LAYER = Encoding.UTF8.GetBytes("CLIENT");

    private readonly byte[] databaseKey;

    internal DatabaseKey(byte[] key)
    {
        databaseKey = (byte[])key.Clone();
    }

    public IBucket CreateEncryptedBucketForClientLayer(IBucket underlying) => new AEADCryptBucket(underlying, GetKeyForClientLayer());

    public static DatabaseKey CreateRandom(RandomSource random)
    {
        byte[] key = new byte[32];
        random.NextBytes(key);
        return new DatabaseKey(key);
    }

    public byte[] GetPluginStoreKey(string storeIdentifier)
    {
        byte[] id = Encoding.UTF8.GetBytes(storeIdentifier);
        byte[] full = [.. databaseKey, .. PLUGIN, .. id];
        return HMAC.MacWithSHA256(databaseKey, full);
    }

    public byte[] GetKeyForClientLayer()
    {
        byte[] full = [.. databaseKey, .. CLIENT_LAYER];
        return HMAC.MacWithSHA256(databaseKey, full);
    }

    public override int GetHashCode() => 31 + Java.ArraysHashCode(databaseKey);

    public override bool Equals(object? obj) => obj is DatabaseKey other && other.GetType() == GetType() && databaseKey.AsSpan().SequenceEqual(other.databaseKey);
}
