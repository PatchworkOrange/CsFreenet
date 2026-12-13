using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Freenet.Compat;
using Freenet.Crypt;
using Freenet.Crypt.Ciphers;
using Freenet.Support;
using Freenet.Support.Api;
using Freenet.Support.Compress;
using Freenet.Support.IO;
using Freenet.Support.Mathematics;
using SHA256 = Freenet.Crypt.SHA256;
using Rijndael = Freenet.Crypt.Ciphers.Rijndael;

namespace Freenet.Keys;

/// <summary>A client-level key of any kind: something that can be turned into a FreenetURI.</summary>
public abstract class BaseClientKey
{
    /// <summary>Creates the client key for a URI.</summary>
    public static BaseClientKey GetBaseKey(FreenetURI origURI)
    {
        string keyType = origURI.GetKeyType();
        if (keyType == "CHK") return new ClientCHK(origURI);
        if (keyType == "SSK") return new ClientSSK(origURI);
        if (keyType == "KSK") return ClientKSK.Create(origURI.GetDocName()!);
        if (keyType == "USK") return USK.Create(origURI);
        throw new MalformedURLException("Unknown keytype from " + origURI);
    }

    public abstract FreenetURI GetURI();
}

/// <summary>A client key for a single block: it can produce the node-level key.</summary>
public abstract class ClientKey : BaseClientKey
{
    /// <summary>The node-level key (cloned if asked, so the caller may keep it).</summary>
    public abstract Key GetNodeKey(bool cloneKey);

    public Key GetNodeKey() => GetNodeKey(true);

    public abstract ClientKey CloneKey();
}

/// <summary>A decodable block (a block plus its client key).</summary>
public interface IClientKeyBlock
{
    /// <summary>Decodes the data, decompressing it unless asked not to.</summary>
    IBucket Decode(IBucketFactory factory, int maxLength, bool dontDecompress);

    bool IsMetadata();

    ClientKey GetClientKey();

    /// <summary>Decodes into a byte array (at most 32KB).</summary>
    byte[] MemoryDecode();

    IKeyBlock GetBlock();

    Key GetKey();
}

/// <summary>A client-level CHK: routing key, decryption key and the "extra" bytes (algorithms, metadata flag).</summary>
public class ClientCHK : ClientKey
{
    internal NodeCHK? nodeKey;
    internal readonly byte[] routingKey;
    internal readonly byte[] cryptoKey;
    internal readonly bool controlDocument;
    internal readonly byte cryptoAlgorithm;
    internal readonly short compressionAlgorithm;
    internal readonly int hashCode;

    /// <summary>Extra bytes: crypto algorithm (2), control document flag (1), compression algorithm (2).</summary>
    public const short EXTRA_LENGTH = 5;
    public const short CRYPTO_KEY_LENGTH = 32;

    /// <summary>A random key, for tests that need one.</summary>
    public static readonly ClientCHK TEST_KEY = new(FreenetURI.GenerateRandomCHK(new JavaRandom()));

    private ClientCHK(ClientCHK key)
    {
        routingKey = (byte[])key.routingKey.Clone();
        nodeKey = null;
        cryptoKey = (byte[])key.cryptoKey.Clone();
        controlDocument = key.controlDocument;
        cryptoAlgorithm = key.cryptoAlgorithm;
        compressionAlgorithm = key.compressionAlgorithm;
        hashCode = key.hashCode;
    }

    public ClientCHK(byte[] routingKey, byte[] encKey, bool isControlDocument, byte algo, short compressionAlgorithm)
    {
        this.routingKey = routingKey ?? throw new NullReferenceException();
        cryptoKey = encKey;
        controlDocument = isControlDocument;
        cryptoAlgorithm = algo;
        this.compressionAlgorithm = compressionAlgorithm;
        hashCode = Fields.HashCode(routingKey) ^ Fields.HashCode(encKey) ^ compressionAlgorithm;
    }

    public ClientCHK(byte[] routingKey, byte[] encKey, byte[]? extra)
    {
        this.routingKey = routingKey;
        cryptoKey = encKey;
        (cryptoAlgorithm, controlDocument, compressionAlgorithm) = ParseExtra(extra);
        hashCode = Fields.HashCode(routingKey) ^ Fields.HashCode(cryptoKey) ^ compressionAlgorithm;
    }

    public ClientCHK(FreenetURI uri)
    {
        if (uri.GetKeyType() != "CHK") throw new MalformedURLException("Not CHK");
        routingKey = uri.GetRoutingKey()!;
        cryptoKey = uri.GetCryptoKey()!;
        (cryptoAlgorithm, controlDocument, compressionAlgorithm) = ParseExtra(uri.GetExtra());
        hashCode = Fields.HashCode(routingKey) ^ Fields.HashCode(cryptoKey) ^ compressionAlgorithm;
    }

    private static (byte, bool, short) ParseExtra(byte[]? extra)
    {
        if (extra == null || extra.Length < 5) throw new MalformedURLException("No extra bytes in CHK - maybe a 0.5 key?");
        // byte 0 is reserved, for now
        byte algo = extra[1];
        if (!(algo == Key.ALGO_AES_PCFB_256_SHA256 || algo == Key.ALGO_AES_CTR_256_SHA256)) throw new MalformedURLException("Invalid crypto algorithm");
        bool control = (extra[2] & 0x02) != 0;
        short compression = (short)(((extra[3] & 0xff) << 8) + (extra[4] & 0xff));
        return (algo, control, compression);
    }

    /// <summary>Reads a raw binary CHK (extra bytes, routing key, crypto key).</summary>
    public ClientCHK(IDataInput dis)
    {
        byte[] extra = new byte[EXTRA_LENGTH];
        dis.ReadFully(extra);
        (cryptoAlgorithm, controlDocument, compressionAlgorithm) = ParseExtra(extra);
        routingKey = new byte[NodeCHK.KEY_LENGTH];
        dis.ReadFully(routingKey);
        cryptoKey = new byte[CRYPTO_KEY_LENGTH];
        dis.ReadFully(cryptoKey);
        hashCode = Fields.HashCode(routingKey) ^ Fields.HashCode(cryptoKey) ^ compressionAlgorithm;
    }

    protected ClientCHK()
    {
        routingKey = null!;
        cryptoKey = null!;
    }

    /// <summary>Writes a raw binary CHK, readable by ReadRawBinaryKey.</summary>
    public void WriteRawBinaryKey(DataOutputStream dos)
    {
        dos.Write(GetExtra());
        dos.Write(routingKey);
        dos.Write(cryptoKey);
    }

    public byte[] GetExtra() => GetExtra(cryptoAlgorithm, compressionAlgorithm, controlDocument);

    public static byte[] GetExtra(byte cryptoAlgorithm, short compressionAlgorithm, bool controlDocument)
    {
        byte[] extra = new byte[EXTRA_LENGTH];
        extra[0] = (byte)((sbyte)cryptoAlgorithm >> 8);
        extra[1] = cryptoAlgorithm;
        extra[2] = (byte)(controlDocument ? 2 : 0);
        extra[3] = (byte)(compressionAlgorithm >> 8);
        extra[4] = (byte)compressionAlgorithm;
        return extra;
    }

    public static byte GetCryptoAlgorithmFromExtra(byte[] extra) => extra[1];

    [Obsolete("No longer interned.")]
    public static byte[] InternExtra(byte[] extra) => extra;

    public override string ToString() =>
        Support.Loader.DotNetToJavaName(GetType()) + "@" + GetHashCode().ToString("x") + ':' + Base64.Encode(routingKey) + ',' + Base64.Encode(cryptoKey) +
        ',' + compressionAlgorithm + ',' + (controlDocument ? "true" : "false") + ',' + (sbyte)cryptoAlgorithm;

    public override Key GetNodeKey(bool cloneKey) => cloneKey ? GetNodeCHK().CloneKey() : GetNodeCHK();

    public NodeCHK GetNodeCHK()
    {
        lock (this) return nodeKey ??= new NodeCHK(routingKey, cryptoAlgorithm);
    }

    public override FreenetURI GetURI() => new("CHK", null, routingKey, cryptoKey, GetExtra());

    public static ClientCHK ReadRawBinaryKey(IDataInput dis) => new(dis);

    public bool IsMetadata() => controlDocument;

    public bool IsCompressed() => compressionAlgorithm >= 0;

    public override ClientCHK CloneKey() => new(this);

    public override int GetHashCode() => hashCode;

    public override bool Equals(object? o)
    {
        if (o is not ClientCHK key) return false;
        return controlDocument == key.controlDocument && cryptoAlgorithm == key.cryptoAlgorithm && compressionAlgorithm == key.compressionAlgorithm &&
               routingKey.AsSpan().SequenceEqual(key.routingKey) && cryptoKey.AsSpan().SequenceEqual(key.cryptoKey);
    }

    public byte[] GetRoutingKey() => routingKey;

    public byte[] GetCryptoKey() => cryptoKey;

    public byte GetCryptoAlgorithm() => cryptoAlgorithm;
}

/// <summary>A CHK block with its client key, so it can be decoded; also encodes data into CHK blocks.</summary>
public class ClientCHKBlock : IClientKeyBlock
{
    internal readonly ClientCHK key;
    private readonly CHKBlock block;

    public override string ToString() => Support.Loader.DotNetToJavaName(GetType()) + "@" + GetHashCode().ToString("x") + ",key=" + key;

    /// <summary>Constructs from data, headers and a key (verifying the hash if asked).</summary>
    public ClientCHKBlock(byte[] data, byte[] header, ClientCHK key2, bool verify)
    {
        block = new CHKBlock(data, header, key2.GetNodeCHK(), verify, key2.cryptoAlgorithm);
        key = key2;
    }

    public ClientCHKBlock(CHKBlock block, ClientCHK key2) : this(block.GetData(), block.GetHeaders(), key2, true) { }

    public byte[] MemoryDecode() => BucketTools.ToByteArray(Decode(new ArrayBucketFactory(), 32 * 1024, false));

    public IBucket Decode(IBucketFactory bf, int maxLength, bool dontCompress) => Decode(bf, maxLength, dontCompress, false);

    /// <summary>Decodes; forceNoJCA selects the pure Rijndael CTR implementation (for testing).</summary>
    internal IBucket Decode(IBucketFactory bf, int maxLength, bool dontCompress, bool forceNoJCA)
    {
        if (key.cryptoAlgorithm == Key.ALGO_AES_PCFB_256_SHA256) return DecodeOld(bf, maxLength, dontCompress);
        if (key.cryptoAlgorithm == Key.ALGO_AES_CTR_256_SHA256)
            return forceNoJCA ? DecodeNewNoJCA(bf, maxLength, dontCompress) : DecodeNew(bf, maxLength, dontCompress);
        throw new NotSupportedException();
    }

    /// <summary>Decodes an old-style (Rijndael-256 PCFB) block.</summary>
    public IBucket DecodeOld(IBucketFactory bf, int maxLength, bool dontCompress)
    {
        if (key.cryptoAlgorithm != Key.ALGO_AES_PCFB_256_SHA256) throw new NotSupportedException();
        var cipher = new Rijndael(256, 256);
        byte[] cryptoKey = key.cryptoKey;
        if (cryptoKey.Length < Freenet.Node.Node.SYMMETRIC_KEY_LENGTH) throw new CHKDecodeException("Crypto key too short");
        cipher.Initialize(key.cryptoKey);
        PCFBMode pcfb = PCFBMode.Create(cipher);
        byte[] headers = block.headers;
        byte[] data = block.data;
        byte[] hbuf = headers.AsSpan(2).ToArray();
        byte[] dbuf = (byte[])data.Clone();
        // Decipher header first - it doesn't change the IV.
        pcfb.BlockDecipher(hbuf, 0, hbuf.Length);
        pcfb.BlockDecipher(dbuf, 0, dbuf.Length);
        byte[] predIV = SHA256.Digest(key.cryptoKey);
        // Check: IV == hash of decryption key.
        if (!hbuf.AsSpan(0, 32).SequenceEqual(predIV)) throw new CHKDecodeException("Check failed: Decrypted IV == H(decryption key)");
        // Checks complete.
        int size = ((hbuf[32] & 0xff) << 8) + (hbuf[33] & 0xff);
        if (size > 32768 || size < 0) throw new CHKDecodeException("Invalid size: " + size);
        return Key.Decompress(!dontCompress && key.IsCompressed(), dbuf, size, bf,
            System.Math.Min(maxLength, CHKBlock.MAX_LENGTH_BEFORE_COMPRESSION), key.compressionAlgorithm, false);
    }

    /// <summary>Decodes a new-style (AES-256 CTR + HMAC-SHA256) block on the platform AES.</summary>
    public IBucket DecodeNew(IBucketFactory bf, int maxLength, bool dontCompress)
    {
        if (key.cryptoAlgorithm != Key.ALGO_AES_CTR_256_SHA256) throw new NotSupportedException();
        byte[] headers = block.headers;
        byte[] data = block.data;
        byte[] hash = headers.AsSpan(2, 32).ToArray();
        byte[] cryptoKey = key.cryptoKey;
        if (cryptoKey.Length < Freenet.Node.Node.SYMMETRIC_KEY_LENGTH) throw new CHKDecodeException("Crypto key too short");
        byte[] plaintext = new byte[data.Length + 2];
        using (var ctr = new AesCtr(cryptoKey, hash, 0))
        {
            ctr.Process(data, 0, data.Length, plaintext, 0);
            ctr.Process(headers, hash.Length + 2, 2, plaintext, data.Length);
        }
        int size = ((plaintext[data.Length] & 0xff) << 8) + (plaintext[data.Length + 1] & 0xff);
        if (size > 32768 || size < 0) throw new CHKDecodeException("Invalid size: " + size);
        // plaintext includes the length bytes
        byte[] hashCheck = HMACSHA256.HashData(cryptoKey, plaintext);
        if (!hash.AsSpan().SequenceEqual(hashCheck)) throw new CHKDecodeException("HMAC is wrong, wrong decryption key?");
        return Key.Decompress(!dontCompress && key.IsCompressed(), plaintext, size, bf,
            System.Math.Min(maxLength, CHKBlock.MAX_LENGTH_BEFORE_COMPRESSION), key.compressionAlgorithm, false);
    }

    /// <summary>Decodes a new-style block with the pure Rijndael implementation.</summary>
    public IBucket DecodeNewNoJCA(IBucketFactory bf, int maxLength, bool dontCompress)
    {
        if (key.cryptoAlgorithm != Key.ALGO_AES_CTR_256_SHA256) throw new NotSupportedException();
        byte[] headers = block.headers;
        byte[] data = block.data;
        byte[] hash = headers.AsSpan(2, 32).ToArray();
        byte[] cryptoKey = key.cryptoKey;
        if (cryptoKey.Length < Freenet.Node.Node.SYMMETRIC_KEY_LENGTH) throw new CHKDecodeException("Crypto key too short");
        var aes = new Rijndael(256, 128);
        aes.Initialize(cryptoKey);
        var cipher = new CTRBlockCipher(aes);
        cipher.Init(hash, 0, 16);
        byte[] plaintext = new byte[data.Length];
        cipher.ProcessBytes(data, 0, data.Length, plaintext, 0);
        byte[] lengthBytes = new byte[2];
        cipher.ProcessBytes(headers, hash.Length + 2, 2, lengthBytes, 0);
        int size = ((lengthBytes[0] & 0xff) << 8) + (lengthBytes[1] & 0xff);
        if (size > 32768 || size < 0) throw new CHKDecodeException("Invalid size: " + size);
        using (var hmac = new HMACSHA256(cryptoKey))
        {
            hmac.TransformBlock(plaintext, 0, plaintext.Length, null, 0);
            hmac.TransformFinalBlock(lengthBytes, 0, 2);
            if (!hash.AsSpan().SequenceEqual(hmac.Hash)) throw new CHKDecodeException("HMAC is wrong, wrong decryption key?");
        }
        return Key.Decompress(!dontCompress && key.IsCompressed(), plaintext, size, bf,
            System.Math.Min(maxLength, CHKBlock.MAX_LENGTH_BEFORE_COMPRESSION), key.compressionAlgorithm, false);
    }

    /// <summary>Encodes a 32KB splitfile block (no compression); the key is the data hash unless given.</summary>
    public static ClientCHKBlock EncodeSplitfileBlock(byte[] data, byte[]? cryptoKey, byte cryptoAlgorithm)
    {
        if (data.Length != CHKBlock.DATA_LENGTH) throw new ArgumentException("data must be " + CHKBlock.DATA_LENGTH + " bytes");
        if (cryptoKey != null && cryptoKey.Length != 32) throw new ArgumentException("cryptoKey must be 32 bytes");
        cryptoKey ??= SHA256.Digest(data);
        if (cryptoAlgorithm == Key.ALGO_AES_PCFB_256_SHA256)
            return InnerEncode(data, CHKBlock.DATA_LENGTH, cryptoKey, false, -1, cryptoAlgorithm);
        if (cryptoAlgorithm != Key.ALGO_AES_CTR_256_SHA256) throw new ArgumentException("Unknown crypto algorithm: " + cryptoAlgorithm);
        return EncodeNew(data, CHKBlock.DATA_LENGTH, cryptoKey, false, -1, cryptoAlgorithm, IKeyBlock.HASH_SHA256);
    }

    /// <summary>Encodes data into a CHK block, compressing it if that helps.</summary>
    public static ClientCHKBlock Encode(IBucket sourceData, bool asMetadata, bool dontCompress, short alreadyCompressedCodec, long sourceLength,
        string? compressorDescriptor, byte[]? cryptoKey, byte cryptoAlgorithm) =>
        Encode(sourceData, asMetadata, dontCompress, alreadyCompressedCodec, sourceLength, compressorDescriptor, cryptoKey, cryptoAlgorithm, false);

    internal static ClientCHKBlock Encode(IBucket sourceData, bool asMetadata, bool dontCompress, short alreadyCompressedCodec, long sourceLength,
        string? compressorDescriptor, byte[]? cryptoKey, byte cryptoAlgorithm, bool forceNoJCA)
    {
        byte[] finalData;
        short compressionAlgorithm;
        try
        {
            Key.Compressed comp = Key.Compress(sourceData, dontCompress, alreadyCompressedCodec, sourceLength,
                CHKBlock.MAX_LENGTH_BEFORE_COMPRESSION, CHKBlock.DATA_LENGTH, false, compressorDescriptor);
            finalData = comp.compressedData;
            compressionAlgorithm = comp.compressionAlgorithm;
        }
        catch (KeyEncodeException e2) when (e2 is not CHKEncodeException)
        {
            throw new CHKEncodeException(e2.Message, e2);
        }
        catch (InvalidCompressionCodecException e2)
        {
            throw new CHKEncodeException(e2.Message, e2);
        }
        // Now do the actual encode.
        int dataLength = finalData.Length;
        byte[] data;
        if (finalData.Length != 32768)
        {
            // Hash the data, then pad with MersenneTwister output seeded by the hash.
            byte[] digest = SHA256.Digest(finalData);
            MersenneTwister mt = MersenneTwister.CreateUnsynchronized(digest);
            data = Java.ArraysCopyOf(finalData, 32768);
            Util.RandomBytes(mt, data, finalData.Length, 32768 - finalData.Length);
        }
        else
        {
            data = finalData;
        }
        // Key is the hash of the data, unless given.
        byte[] encKey = cryptoKey ?? SHA256.Digest(data);
        if (cryptoAlgorithm == 0)
        {
            // Historical: the default was PCFB.
            Logger.Error(typeof(ClientCHKBlock), "Passed in 0 crypto algorithm", new Exception("warning"));
            cryptoAlgorithm = Key.ALGO_AES_PCFB_256_SHA256;
        }
        if (cryptoAlgorithm == Key.ALGO_AES_PCFB_256_SHA256)
            return InnerEncode(data, dataLength, encKey, asMetadata, compressionAlgorithm, cryptoAlgorithm);
        return forceNoJCA
            ? EncodeNewNoJCA(data, dataLength, encKey, asMetadata, compressionAlgorithm, cryptoAlgorithm, IKeyBlock.HASH_SHA256)
            : EncodeNew(data, dataLength, encKey, asMetadata, compressionAlgorithm, cryptoAlgorithm, IKeyBlock.HASH_SHA256);
    }

    private static (byte[] hash, byte[] tmpLen, byte[] header) NewHeader(byte[] data, int dataLength, byte[] encKey, ref byte cryptoAlgorithm, int blockHashAlgorithm)
    {
        if (cryptoAlgorithm != Key.ALGO_AES_CTR_256_SHA256) throw new ArgumentException("Unsupported crypto algorithm " + cryptoAlgorithm);
        // IV = HMAC<cryptokey>(plaintext || length).
        byte[] tmpLen = [(byte)(dataLength >> 8), (byte)(dataLength & 0xff)];
        byte[] hash;
        using (var hmac = new HMACSHA256(encKey))
        {
            hmac.TransformBlock(data, 0, data.Length, null, 0);
            hmac.TransformFinalBlock(tmpLen, 0, 2);
            hash = hmac.Hash!;
        }
        byte[] header = new byte[hash.Length + 2 + 2];
        if (blockHashAlgorithm == 0) cryptoAlgorithm = IKeyBlock.HASH_SHA256; // (as in Java)
        if (blockHashAlgorithm != IKeyBlock.HASH_SHA256) throw new ArgumentException("Unsupported block hash algorithm " + cryptoAlgorithm);
        header[0] = (byte)(blockHashAlgorithm >> 8);
        header[1] = (byte)(blockHashAlgorithm & 0xff);
        Array.Copy(hash, 0, header, 2, hash.Length);
        return (hash, tmpLen, header);
    }

    private static ClientCHKBlock FinishNew(byte[] cdata, byte[] header, byte[] encKey, bool asMetadata, byte cryptoAlgorithm, short compressionAlgorithm)
    {
        // Now calculate the final hash.
        MessageDigest md256 = SHA256.GetMessageDigest();
        md256.Update(header);
        byte[] finalHash = md256.Digest(cdata);
        SHA256.ReturnMessageDigest(md256);
        var finalKey = new ClientCHK(finalHash, encKey, asMetadata, cryptoAlgorithm, compressionAlgorithm);
        // Now convert it into a ClientCHKBlock.
        return new ClientCHKBlock(cdata, header, finalKey, false);
    }

    /// <summary>Encodes a new-style (AES-256 CTR + HMAC-SHA256) block on the platform AES.</summary>
    public static ClientCHKBlock EncodeNew(byte[] data, int dataLength, byte[] encKey, bool asMetadata, short compressionAlgorithm, byte cryptoAlgorithm,
        int blockHashAlgorithm)
    {
        var (hash, tmpLen, header) = NewHeader(data, dataLength, encKey, ref cryptoAlgorithm, blockHashAlgorithm);
        byte[] cdata = new byte[data.Length];
        using (var ctr = new AesCtr(encKey, hash, 0))
        {
            ctr.Process(data, 0, data.Length, cdata, 0);
            ctr.Process(tmpLen, 0, 2, header, hash.Length + 2);
        }
        return FinishNew(cdata, header, encKey, asMetadata, cryptoAlgorithm, compressionAlgorithm);
    }

    /// <summary>Encodes a new-style block with the pure Rijndael implementation.</summary>
    public static ClientCHKBlock EncodeNewNoJCA(byte[] data, int dataLength, byte[] encKey, bool asMetadata, short compressionAlgorithm, byte cryptoAlgorithm,
        int blockHashAlgorithm)
    {
        var (hash, tmpLen, header) = NewHeader(data, dataLength, encKey, ref cryptoAlgorithm, blockHashAlgorithm);
        var aes = new Rijndael(256, 128);
        aes.Initialize(encKey);
        var ctr = new CTRBlockCipher(aes);
        // CTR mode IV is only 128 bits.
        ctr.Init(hash, 0, 16);
        byte[] cdata = new byte[data.Length];
        ctr.ProcessBytes(data, 0, data.Length, cdata, 0);
        ctr.ProcessBytes(tmpLen, 0, 2, header, hash.Length + 2);
        return FinishNew(cdata, header, encKey, asMetadata, cryptoAlgorithm, compressionAlgorithm);
    }

    /// <summary>Encodes an old-style (Rijndael-256 PCFB) block. Kept for compatibility with old keys.</summary>
    public static ClientCHKBlock InnerEncode(byte[] data, int dataLength, byte[] encKey, bool asMetadata, short compressionAlgorithm, byte cryptoAlgorithm)
    {
        data = (byte[])data.Clone(); // would be overwritten otherwise; callers expect data not to be clobbered
        if (cryptoAlgorithm != Key.ALGO_AES_PCFB_256_SHA256) throw new ArgumentException("Unsupported crypto algorithm " + cryptoAlgorithm);
        // IV = E(H(crypto key))
        byte[] plainIV = SHA256.Digest(encKey);
        byte[] header = new byte[plainIV.Length + 2 + 2];
        header[0] = (byte)(IKeyBlock.HASH_SHA256 >> 8);
        header[1] = (byte)(IKeyBlock.HASH_SHA256 & 0xff);
        Array.Copy(plainIV, 0, header, 2, plainIV.Length);
        header[plainIV.Length + 2] = (byte)(dataLength >> 8);
        header[plainIV.Length + 3] = (byte)(dataLength & 0xff);
        // GRRR, java 1.4 does not have any symmetric crypto: Rijndael-256 it is.
        var cipher = new Rijndael(256, 256);
        cipher.Initialize(encKey);
        // FIXME CHK: the IV is constant (all zeros), because the key is H(plaintext).
        PCFBMode pcfb = PCFBMode.Create(cipher);
        pcfb.BlockEncipher(header, 2, header.Length - 2);
        pcfb.BlockEncipher(data, 0, data.Length);
        // Now calculate the final hash.
        MessageDigest md256 = SHA256.GetMessageDigest();
        md256.Update(header);
        byte[] finalHash = md256.Digest(data);
        SHA256.ReturnMessageDigest(md256);
        var key = new ClientCHK(finalHash, encKey, asMetadata, cryptoAlgorithm, compressionAlgorithm);
        return new ClientCHKBlock(data, header, key, false);
    }

    /// <summary>Encodes a byte array with AES-CTR (the default for new inserts).</summary>
    public static ClientCHKBlock Encode(byte[] sourceData, bool asMetadata, bool dontCompress, short alreadyCompressedCodec, int sourceLength, string? compressorDescriptor) =>
        Encode(new ArrayBucket(sourceData), asMetadata, dontCompress, alreadyCompressedCodec, sourceLength, compressorDescriptor, null, Key.ALGO_AES_CTR_256_SHA256);

    public ClientCHK GetClientKey() => key;

    ClientKey IClientKeyBlock.GetClientKey() => key;

    public bool IsMetadata() => key.IsMetadata();

    public override int GetHashCode() => key.hashCode;

    public override bool Equals(object? o) => o is ClientCHKBlock b && key.Equals(b.key) && b.block.Equals(block);

    public CHKBlock GetBlock() => block;

    IKeyBlock IClientKeyBlock.GetBlock() => block;

    public Key GetKey() => block.GetKey();
}

/// <summary>A client-level SSK: public key hash, decryption key and document name.</summary>
public class ClientSSK : ClientKey
{
    public readonly byte cryptoAlgorithm;
    /// <summary>Document name.</summary>
    public readonly string docName;
    /// <summary>Public key (may be null until fetched).</summary>
    protected internal DSAPublicKey? pubKey;
    /// <summary>Hash of the public key.</summary>
    public readonly byte[] pubKeyHash;
    /// <summary>Encryption key.</summary>
    public readonly byte[] cryptoKey;
    /// <summary>Encrypted hashed docname.</summary>
    public readonly byte[] ehDocname;
    private readonly int hashCode;

    public const int CRYPTO_KEY_LENGTH = 32;
    public const int EXTRA_LENGTH = 5;

    private ClientSSK(ClientSSK key)
    {
        cryptoAlgorithm = key.cryptoAlgorithm;
        docName = key.docName;
        pubKey = key.pubKey?.CloneKey();
        pubKeyHash = (byte[])key.pubKeyHash.Clone();
        cryptoKey = (byte[])key.cryptoKey.Clone();
        ehDocname = (byte[])key.ehDocname.Clone();
        hashCode = Fields.HashCode(pubKeyHash) ^ Fields.HashCode(cryptoKey) ^ Fields.HashCode(ehDocname) ^ Java.StringHashCode(docName);
    }

    public ClientSSK(string? docName, byte[] pubKeyHash, byte[]? extras, DSAPublicKey? pubKey, byte[] cryptoKey)
    {
        this.docName = docName ?? throw new MalformedURLException("No document name.");
        this.pubKey = pubKey;
        this.pubKeyHash = pubKeyHash;
        if (extras == null) throw new MalformedURLException("No extra bytes in SSK - maybe a 0.5 key?");
        if (extras.Length < 5) throw new MalformedURLException("Extra bytes too short: " + extras.Length + " bytes");
        cryptoAlgorithm = extras[2];
        if (cryptoAlgorithm != Key.ALGO_AES_PCFB_256_SHA256) throw new MalformedURLException("Unknown encryption algorithm " + (sbyte)cryptoAlgorithm);
        if (!extras.AsSpan().SequenceEqual(GetExtraBytes())) throw new MalformedURLException("Wrong extra bytes");
        if (pubKeyHash.Length != NodeSSK.PUBKEY_HASH_SIZE)
            throw new MalformedURLException("Pubkey hash wrong length: " + pubKeyHash.Length + " should be " + NodeSSK.PUBKEY_HASH_SIZE);
        if (cryptoKey.Length != CRYPTO_KEY_LENGTH)
            throw new MalformedURLException("Decryption key wrong length: " + cryptoKey.Length + " should be " + CRYPTO_KEY_LENGTH);
        if (pubKey != null && !SHA256.Digest(pubKey.AsBytes()).AsSpan().SequenceEqual(pubKeyHash)) throw new ArgumentException("pubKey does not match pubKeyHash");
        this.cryptoKey = cryptoKey;
        byte[] buf = SHA256.Digest(Encoding.UTF8.GetBytes(docName));
        var aes = new Rijndael(256, 256);
        aes.Initialize(cryptoKey);
        aes.Encipher(buf, buf);
        ehDocname = buf;
        hashCode = Fields.HashCode(pubKeyHash) ^ Fields.HashCode(cryptoKey) ^ Fields.HashCode(ehDocname) ^ Java.StringHashCode(docName);
    }

    public ClientSSK(FreenetURI origURI) : this(origURI.GetDocName(), origURI.GetRoutingKey()!, origURI.GetExtra(), null, origURI.GetCryptoKey()!)
    {
        if (!origURI.GetKeyType().Equals("SSK", StringComparison.OrdinalIgnoreCase)) throw new MalformedURLException();
    }

    protected ClientSSK()
    {
        docName = null!;
        pubKeyHash = null!;
        cryptoKey = null!;
        ehDocname = null!;
    }

    public void SetPublicKey(DSAPublicKey pubKey)
    {
        lock (this)
        {
            if (this.pubKey != null && !ReferenceEquals(this.pubKey, pubKey) && !this.pubKey.Equals(pubKey))
                throw new ArgumentException("Cannot reassign: was " + this.pubKey + " now " + pubKey);
            byte[] newKeyHash = pubKey.AsBytesHash();
            if (!newKeyHash.AsSpan().SequenceEqual(pubKeyHash))
                throw new ArgumentException("New pubKey hash does not match pubKeyHash: " + HexUtil.BytesToHex(newKeyHash) + " ( " +
                                            HexUtil.BytesToHex(pubKey.AsBytesHash()) + " != " + HexUtil.BytesToHex(pubKeyHash) + " for " + pubKey);
            this.pubKey = pubKey;
            cachedNodeKey = null;
        }
    }

    public override FreenetURI GetURI() => new("SSK", docName, pubKeyHash, cryptoKey, GetExtraBytes());

    protected byte[] GetExtraBytes() => GetExtraBytes(cryptoAlgorithm);

    protected internal static byte[] GetExtraBytes(byte cryptoAlgorithm)
    {
        // 5 bytes.
        byte[] extra = new byte[5];
        extra[0] = NodeSSK.SSK_VERSION;
        extra[1] = 0; // 0 = fetch (public) URI; 1 = insert (private) URI
        extra[2] = cryptoAlgorithm;
        extra[3] = (byte)(IKeyBlock.HASH_SHA256 >> 8);
        extra[4] = (byte)IKeyBlock.HASH_SHA256;
        return extra;
    }

    public static byte[] InternExtra(byte[] buf) => buf;

    private Key? cachedNodeKey;

    public override Key GetNodeKey(bool cloneKey)
    {
        try
        {
            Key nodeKey;
            lock (this)
            {
                if (ehDocname == null) throw new NullReferenceException();
                if (pubKeyHash == null) throw new NullReferenceException();
                if (cachedNodeKey == null || cachedNodeKey.GetKeyBytes() == null || cachedNodeKey.GetRoutingKey() == null)
                    cachedNodeKey = new NodeSSK(pubKeyHash, ehDocname, pubKey, cryptoAlgorithm);
                nodeKey = cachedNodeKey;
            }
            return cloneKey ? nodeKey.CloneKey() : nodeKey;
        }
        catch (SSKVerifyException e)
        {
            Logger.Error(this, "Have already verified and yet it fails!: " + e);
            throw new InvalidOperationException("Have already verified and yet it fails!", e);
        }
    }

    public DSAPublicKey? GetPubKey() => pubKey;

    public override string ToString() => "ClientSSK:" + GetURI();

    public override ClientKey CloneKey() => new ClientSSK(this);

    public override int GetHashCode() => hashCode;

    public override bool Equals(object? o)
    {
        if (o is not ClientSSK key) return false;
        return cryptoAlgorithm == key.cryptoAlgorithm && docName == key.docName && pubKeyHash.AsSpan().SequenceEqual(key.pubKeyHash) &&
               cryptoKey.AsSpan().SequenceEqual(key.cryptoKey) && ehDocname.AsSpan().SequenceEqual(key.ehDocname);
    }
}

/// <summary>An SSK block with its client key, so it can be decoded.</summary>
public class ClientSSKBlock : IClientKeyBlock
{
    internal const int DATA_DECRYPT_KEY_LENGTH = 32;
    public const int MAX_DECOMPRESSED_DATA_LENGTH = 32768;

    private readonly SSKBlock block;
    private bool isMetadata;
    private bool decoded;
    private readonly ClientSSK key;
    private short compressionAlgorithm = -1;

    public ClientSSKBlock(byte[] data, byte[] headers, ClientSSK key, bool dontVerify)
    {
        block = new SSKBlock(data, headers, (NodeSSK)key.GetNodeKey(true), dontVerify);
        this.key = key;
    }

    public static ClientSSKBlock Construct(SSKBlock block, ClientSSK key)
    {
        // Constructor will do most of the verification of internal consistency.
        if (key.GetPubKey() == null) key.SetPublicKey(block.GetPubKey());
        return new ClientSSKBlock(block.data, block.headers, key, false);
    }

    /// <summary>Decodes the data. The signature and E(H(docname)) were checked in the constructor.</summary>
    public IBucket Decode(IBucketFactory factory, int maxLength, bool dontDecompress)
    {
        byte[] decryptedHeaders = block.headers.AsSpan(block.headersOffset, SSKBlock.ENCRYPTED_HEADERS_LENGTH).ToArray();
        Logger.Minor(this, "cryptoAlgorithm=" + key.cryptoAlgorithm + " for " + GetClientKey().GetURI());
        var aes = new Rijndael(256, 256);
        aes.Initialize(key.cryptoKey);
        // ECB-encrypted E(H(docname)) serves as IV.
        PCFBMode pcfb = PCFBMode.Create(aes, key.ehDocname);
        pcfb.BlockDecipher(decryptedHeaders, 0, decryptedHeaders.Length);
        // First 32 bytes are the key.
        byte[] dataDecryptKey = Java.ArraysCopyOf(decryptedHeaders, DATA_DECRYPT_KEY_LENGTH);
        aes.Initialize(dataDecryptKey);
        byte[] dataOutput = (byte[])block.data.Clone();
        // Data decrypt key should be unique, so use it as IV.
        pcfb.Reset(dataDecryptKey);
        pcfb.BlockDecipher(dataOutput, 0, dataOutput.Length);
        // 2 bytes - data length
        int dataLength = ((decryptedHeaders[DATA_DECRYPT_KEY_LENGTH] & 0xff) << 8) + (decryptedHeaders[DATA_DECRYPT_KEY_LENGTH + 1] & 0xff);
        // Metadata flag is top bit.
        if ((dataLength & 32768) != 0)
        {
            dataLength &= ~32768;
            isMetadata = true;
        }
        if (dataLength > dataOutput.Length) throw new SSKDecodeException("Data length: " + dataLength + " but data.length=" + dataOutput.Length);
        compressionAlgorithm = (short)(((decryptedHeaders[DATA_DECRYPT_KEY_LENGTH + 2] & 0xff) << 8) + (decryptedHeaders[DATA_DECRYPT_KEY_LENGTH + 3] & 0xff));
        decoded = true;
        if (dontDecompress)
        {
            if (compressionAlgorithm == -1) return BucketTools.MakeImmutableBucket(factory, dataOutput, dataLength);
            if (dataLength < 2) throw new SSKDecodeException("Data length is less than 2 yet compressed!");
            return BucketTools.MakeImmutableBucket(factory, dataOutput, 2, dataLength - 2);
        }
        return Key.Decompress(compressionAlgorithm >= 0, dataOutput, dataLength, factory, System.Math.Min(MAX_DECOMPRESSED_DATA_LENGTH, maxLength), compressionAlgorithm, true);
    }

    public bool IsMetadata()
    {
        if (!decoded) throw new InvalidOperationException("Cannot read isMetadata before decoded");
        return isMetadata;
    }

    public ClientSSK GetClientKey() => key;

    ClientKey IClientKeyBlock.GetClientKey() => key;

    public short GetCompressionCodec() => compressionAlgorithm;

    public byte[] MemoryDecode() => MemoryDecode(false);

    public byte[] MemoryDecode(bool dontDecompress) => BucketTools.ToByteArray(Decode(new ArrayBucketFactory(), 32 * 1024, dontDecompress));

    public override int GetHashCode() => block.GetHashCode() ^ key.GetHashCode();

    public override bool Equals(object? o) => o is ClientSSKBlock b && key.Equals(b.key) && block.Equals(b.block);

    public IKeyBlock GetBlock() => block;

    public Key GetKey() => block.GetKey();
}

/// <summary>An SSK with its private key, so blocks can be inserted under it.</summary>
public class InsertableClientSSK : ClientSSK
{
    public readonly DSAPrivateKey privKey;

    private static volatile bool logMINOR;

    static InsertableClientSSK()
    {
        Logger.RegisterLogThresholdCallback(new LogThresholdCallback(() => logMINOR = Logger.ShouldLog(LogLevel.MINOR, typeof(InsertableClientSSK))));
    }

    public InsertableClientSSK(string docName, byte[] pubKeyHash, DSAPublicKey pubKey, DSAPrivateKey privKey, byte[] cryptoKey, byte cryptoAlgorithm)
        : base(docName, pubKeyHash, GetExtraBytes(cryptoAlgorithm), pubKey ?? throw new NullReferenceException(), cryptoKey)
    {
        this.privKey = privKey;
    }

    protected InsertableClientSSK()
    {
        privKey = null!;
    }

    /// <summary>Creates from an insert URI (the routing key is the private key x); a KSK URI gives a ClientKSK.</summary>
    public static InsertableClientSSK Create(FreenetURI uri)
    {
        if (uri.GetKeyType().Equals("KSK", StringComparison.OrdinalIgnoreCase)) return ClientKSK.Create(uri);
        if (uri.GetRoutingKey() == null) throw new MalformedURLException("Insertable SSK URIs must have a private key!: " + uri);
        if (uri.GetCryptoKey() == null) throw new MalformedURLException("Insertable SSK URIs must have a private key!: " + uri);
        byte keyType;
        byte[]? extra = uri.GetExtra();
        if (uri.GetKeyType() == "SSK")
        {
            // Formatted exactly as ,extra on fetching
            if (extra == null) throw new MalformedURLException("Inserting pre-1010 keys not supported");
            // Formatted exactly as ,extra on fetching
            if (extra.Length < 5) throw new MalformedURLException("SSK private key ,extra too short");
            if (extra[1] != 1) throw new MalformedURLException("SSK not a private key");
            keyType = extra[2];
            if (keyType != Key.ALGO_AES_PCFB_256_SHA256) throw new MalformedURLException("Unrecognized crypto type in SSK private key");
        }
        else
        {
            throw new MalformedURLException("Not a valid SSK insert URI type: " + uri.GetKeyType());
        }
        // Allow docName="" for SSKs. E.g. GenerateSSK returns "SSK@[long string]/" for the insert URI.
        if (uri.GetDocName() == null) throw new MalformedURLException("SSK URIs must have a document name (to avoid ambiguity)");
        DSAGroup g = Global.DSAgroupBigA;
        DSAPrivateKey privKey;
        try
        {
            privKey = new DSAPrivateKey(Java.PositiveBigInteger(uri.GetRoutingKey()), g);
        }
        catch (ArgumentException e)
        {
            // DSAPrivateKey is invalid
            Logger.Error(typeof(InsertableClientSSK), "Caught " + e, e);
            throw new MalformedURLException("SSK private key (routing key) is invalid: " + e);
        }
        var pubKey = new DSAPublicKey(g, privKey);
        byte[] pkHash = pubKey.AsBytesHash();
        return new InsertableClientSSK(uri.GetDocName()!, pkHash, pubKey, privKey, uri.GetCryptoKey()!, keyType);
    }

    /// <summary>Encodes and signs a block. The signature is deterministic (RFC 6979), as in Java.</summary>
    public ClientSSKBlock Encode(IBucket sourceData, bool asMetadata, bool dontCompress, short alreadyCompressedCodec, long sourceLength, RandomSource? r,
        string? compressordescriptor)
    {
        byte[] compressedData;
        short compressionAlgo;
        try
        {
            Key.Compressed comp = Key.Compress(sourceData, dontCompress, alreadyCompressedCodec, sourceLength,
                ClientSSKBlock.MAX_DECOMPRESSED_DATA_LENGTH, SSKBlock.DATA_LENGTH, true, compressordescriptor);
            compressedData = comp.compressedData;
            compressionAlgo = comp.compressionAlgorithm;
        }
        catch (KeyEncodeException e)
        {
            throw new SSKEncodeException(e.Message, e);
        }
        // Pad it
        byte[] data;
        if (compressedData.Length != SSKBlock.DATA_LENGTH)
        {
            // Hash the data, then pad with MersenneTwister output seeded by the hash.
            byte[] digest = SHA256.Digest(compressedData);
            MersenneTwister mt = MersenneTwister.CreateUnsynchronized(digest);
            data = Java.ArraysCopyOf(compressedData, SSKBlock.DATA_LENGTH);
            if (compressedData.Length > data.Length)
                throw new InvalidOperationException("compressedData.length = " + compressedData.Length + " but data.length=" + data.Length);
            Util.RandomBytes(mt, data, compressedData.Length, SSKBlock.DATA_LENGTH - compressedData.Length);
        }
        else
        {
            data = compressedData;
        }
        // Implicit hash of data
        byte[] origDataHash = SHA256.Digest(data);
        var aes = new Rijndael(256, 256);
        // Encrypt data. Data encryption key = H(plaintext data).
        aes.Initialize(origDataHash);
        PCFBMode pcfb = PCFBMode.Create(aes, origDataHash);
        pcfb.BlockEncipher(data, 0, data.Length);
        byte[] encryptedDataHash = SHA256.Digest(data);
        // Create headers
        byte[] headers = new byte[SSKBlock.TOTAL_HEADERS_LENGTH];
        // First two bytes = hash ID
        int x = 0;
        headers[x++] = (byte)(IKeyBlock.HASH_SHA256 >> 8);
        headers[x++] = IKeyBlock.HASH_SHA256;
        // Then crypto ID
        headers[x++] = (byte)(Key.ALGO_AES_PCFB_256_SHA256 >> 8);
        headers[x++] = Key.ALGO_AES_PCFB_256_SHA256;
        // Then E(H(docname))
        // Copy to headers
        Array.Copy(ehDocname, 0, headers, x, ehDocname.Length);
        x += ehDocname.Length;
        // Now the encrypted headers
        byte[] encryptedHeaders = Java.ArraysCopyOf(origDataHash, SSKBlock.ENCRYPTED_HEADERS_LENGTH);
        int y = origDataHash.Length;
        short len = (short)compressedData.Length;
        if (asMetadata) len = (short)(len | 32768);
        encryptedHeaders[y++] = (byte)(len >> 8);
        encryptedHeaders[y++] = (byte)len;
        encryptedHeaders[y++] = (byte)(compressionAlgo >> 8);
        encryptedHeaders[y++] = (byte)compressionAlgo;
        if (encryptedHeaders.Length != y) throw new InvalidOperationException("Have more bytes to generate encoding SSK");
        aes.Initialize(cryptoKey);
        pcfb.Reset(ehDocname);
        pcfb.BlockEncipher(encryptedHeaders, 0, encryptedHeaders.Length);
        Array.Copy(encryptedHeaders, 0, headers, x, encryptedHeaders.Length);
        x += encryptedHeaders.Length;
        // Generate implicit overall hash.
        MessageDigest md256 = SHA256.GetMessageDigest();
        md256.Update(headers, 0, x);
        md256.Update(encryptedDataHash);
        byte[] overallHash = md256.Digest();
        SHA256.ReturnMessageDigest(md256);
        // Now sign it
        var dsa = new DSASigner(true); // HMacDSAKCalculator(SHA256Digest)
        dsa.InitSign(privKey.GetX(), Global.GetDSAgroupBigAParameters());
        BigInteger[] sig = dsa.GenerateSignature(Global.TruncateHash(overallHash));
        // Pack R and S into 32 bytes each, and copy to headers.
        // Then create and return the ClientSSKBlock.
        byte[] rBuf = Truncate(sig[0].ToJavaByteArray(), SSKBlock.SIG_R_LENGTH);
        byte[] sBuf = Truncate(sig[1].ToJavaByteArray(), SSKBlock.SIG_S_LENGTH);
        Array.Copy(rBuf, 0, headers, x, rBuf.Length);
        x += rBuf.Length;
        Array.Copy(sBuf, 0, headers, x, sBuf.Length);
        x += sBuf.Length;
        if (x != SSKBlock.TOTAL_HEADERS_LENGTH) throw new InvalidOperationException("Too long");
        try
        {
            return new ClientSSKBlock(data, headers, this, !logMINOR);
        }
        catch (SSKVerifyException e)
        {
            throw new InvalidOperationException("Impossible encoding error", e);
        }
    }

    private static byte[] Truncate(byte[] bs, int len)
    {
        if (bs.Length == len) return bs;
        if (bs.Length < len)
        {
            byte[] buf = new byte[len];
            Array.Copy(bs, 0, buf, len - bs.Length, bs.Length);
            return buf;
        }
        for (int i = 0; i < bs.Length - len; i++)
            if (bs[i] != 0) throw new InvalidOperationException("Cannot truncate");
        return bs.AsSpan(bs.Length - len, len).ToArray();
    }

    /// <summary>Creates a new random SSK keypair.</summary>
    public static InsertableClientSSK CreateRandom(RandomSource r, string docName)
    {
        byte[] ckey = new byte[CRYPTO_KEY_LENGTH];
        r.NextBytes(ckey);
        DSAGroup g = Global.DSAgroupBigA;
        var privKey = new DSAPrivateKey(g, r);
        var pubKey = new DSAPublicKey(g, privKey);
        byte[] pkHash = SHA256.Digest(pubKey.AsBytes());
        return new InsertableClientSSK(docName, pkHash, pubKey, privKey, ckey, Key.ALGO_AES_PCFB_256_SHA256);
    }

    public FreenetURI GetInsertURI() => new("SSK", docName, privKey.GetX().ToJavaByteArray(), cryptoKey, GetInsertExtraBytes());

    private byte[] GetInsertExtraBytes()
    {
        byte[] extra = GetExtraBytes();
        extra[1] = 1; // insert
        return extra;
    }

    public DSAGroup GetCryptoGroup() => Global.DSAgroupBigA;
}

/// <summary>A keyword-signed key: an SSK whose keypair and crypto key are derived from the keyword.</summary>
public class ClientKSK : InsertableClientSSK
{
    internal readonly string keyword;

    private ClientKSK(string keyword, byte[] pubKeyHash, DSAPublicKey pubKey, DSAPrivateKey privKey, byte[] keywordHash)
        : base(keyword, pubKeyHash, pubKey, privKey, keywordHash, Key.ALGO_AES_PCFB_256_SHA256)
    {
        this.keyword = keyword;
    }

    protected ClientKSK()
    {
        keyword = null!;
    }

    public override FreenetURI GetURI() => new("KSK", keyword);

    public static new InsertableClientSSK Create(FreenetURI uri)
    {
        if (uri.GetKeyType() != "KSK") throw new ArgumentException("Not a KSK");
        return Create(uri.GetDocName()!);
    }

    /// <summary>Derives the KSK for a keyword: the private key comes from a MersenneTwister seeded with SHA-256(keyword).</summary>
    public static ClientKSK Create(string keyword)
    {
        byte[] keywordHash = SHA256.Digest(Encoding.UTF8.GetBytes(keyword));
        MersenneTwister mt = MersenneTwister.CreateUnsynchronized(keywordHash);
        var privKey = new DSAPrivateKey(Global.DSAgroupBigA, mt);
        var pubKey = new DSAPublicKey(Global.DSAgroupBigA, privKey);
        byte[] pubKeyHash = SHA256.Digest(pubKey.AsBytes());
        return new ClientKSK(keyword, pubKeyHash, pubKey, privKey, keywordHash);
    }
}

/// <summary>
/// An updatable subspace key: an SSK with a site name and an edition number, the editions being
/// the SSKs "sitename-edition".
/// </summary>
public class USK : BaseClientKey, IComparable<USK>
{
    /// <summary>Separates the site name from the edition number in the SSK form.</summary>
    protected internal const string SEPARATOR = "-";

    public readonly byte cryptoAlgorithm;
    /// <summary>Public key hash.</summary>
    protected internal readonly byte[] pubKeyHash;
    /// <summary>Encryption key.</summary>
    protected internal readonly byte[] cryptoKey;
    public readonly string siteName;
    public readonly long suggestedEdition;
    private readonly int hashCode;

    private int ComputeHash() => Fields.HashCode(pubKeyHash) ^ Fields.HashCode(cryptoKey) ^ Java.StringHashCode(siteName) ^ (int)suggestedEdition ^ (int)(suggestedEdition >> 32);

    public USK(byte[]? pubKeyHash, byte[]? cryptoKey, byte[]? extra, string siteName, long suggestedEdition)
    {
        this.siteName = siteName;
        this.suggestedEdition = suggestedEdition;
        if (extra == null) throw new MalformedURLException("No extra bytes (third bit) in USK");
        this.pubKeyHash = pubKeyHash ?? throw new MalformedURLException("No pubkey hash (first bit) in USK");
        this.cryptoKey = cryptoKey ?? throw new MalformedURLException("No crypto key (second bit) in USK");
        // Verify extra bytes, get cryptoAlgorithm - FIXME this should be a static method or something?
        var tmp = new ClientSSK(siteName, pubKeyHash, extra, null, cryptoKey);
        cryptoAlgorithm = tmp.cryptoAlgorithm;
        if (pubKeyHash.Length != NodeSSK.PUBKEY_HASH_SIZE)
            throw new MalformedURLException("Pubkey hash wrong length: " + pubKeyHash.Length + " should be " + NodeSSK.PUBKEY_HASH_SIZE);
        if (cryptoKey.Length != ClientSSK.CRYPTO_KEY_LENGTH)
            throw new MalformedURLException("Decryption key wrong length: " + cryptoKey.Length + " should be " + ClientSSK.CRYPTO_KEY_LENGTH);
        hashCode = ComputeHash();
    }

    public static USK Create(FreenetURI uri)
    {
        if (!uri.IsUSK()) throw new MalformedURLException("Not a USK");
        return new USK(uri.GetRoutingKey(), uri.GetCryptoKey(), uri.GetExtra(), uri.GetDocName()!, uri.GetSuggestedEdition());
    }

    protected internal USK(byte[] pubKeyHash2, byte[] cryptoKey2, string siteName2, long suggestedEdition2, byte cryptoAlgorithm)
    {
        pubKeyHash = pubKeyHash2;
        cryptoKey = cryptoKey2;
        siteName = siteName2;
        suggestedEdition = suggestedEdition2;
        this.cryptoAlgorithm = cryptoAlgorithm;
        hashCode = ComputeHash();
    }

    protected USK()
    {
        pubKeyHash = null!;
        cryptoKey = null!;
        siteName = null!;
    }

    private static readonly Regex badDocNamePattern = new(@"^(?:.*\-[0-9]+(\/.*)?)$", RegexOptions.CultureInvariant);

    public USK(ClientSSK ssk, long myARKNumber)
    {
        pubKeyHash = ssk.pubKeyHash;
        cryptoKey = ssk.cryptoKey;
        siteName = ssk.docName;
        suggestedEdition = myARKNumber;
        cryptoAlgorithm = ssk.cryptoAlgorithm;
        if (badDocNamePattern.IsMatch(siteName)) // not error -- just "possible" bug
            Logger.Normal(this, "POSSIBLE BUG: edition in ClientSSK " + ssk, new Exception("debug"));
        hashCode = ComputeHash();
    }

    public USK(USK usk)
    {
        pubKeyHash = (byte[])usk.pubKeyHash.Clone();
        cryptoAlgorithm = usk.cryptoAlgorithm;
        cryptoKey = usk.cryptoKey;
        siteName = usk.siteName;
        suggestedEdition = usk.suggestedEdition;
        hashCode = ComputeHash();
    }

    public override FreenetURI GetURI() => new(pubKeyHash, cryptoKey, ClientSSK.GetExtraBytes(cryptoAlgorithm), siteName, suggestedEdition);

    public ClientSSK GetSSK(long ver) => GetSSK(GetName(ver));

    public ClientSSK GetSSK(string @string)
    {
        try
        {
            return new ClientSSK(@string, pubKeyHash, ClientSSK.GetExtraBytes(cryptoAlgorithm), null, cryptoKey);
        }
        catch (MalformedURLException e)
        {
            Logger.Error(this, "Caught " + e + " should not be possible in USK.getSSK", e);
            throw new InvalidOperationException(e.Message, e);
        }
    }

    public string GetName(long ver) => siteName + SEPARATOR + ver;

    public ClientKey GetSSK() => GetSSK(suggestedEdition);

    public USK Copy(long edition) => suggestedEdition == edition ? this : new USK(pubKeyHash, cryptoKey, siteName, edition, cryptoAlgorithm);

    public USK ClearCopy() => Copy(0);

    public USK Copy() => new(this);

    public override bool Equals(object? o) => o is USK && Equals(o, true);

    public bool Equals(object? o, bool includeVersion)
    {
        if (o is not USK u) return false;
        return pubKeyHash.AsSpan().SequenceEqual(u.pubKeyHash) && cryptoKey.AsSpan().SequenceEqual(u.cryptoKey) && siteName == u.siteName &&
               (!includeVersion || suggestedEdition == u.suggestedEdition);
    }

    public override int GetHashCode() => hashCode;

    public FreenetURI GetBaseSSK() => new("SSK", siteName, pubKeyHash, cryptoKey, ClientSSK.GetExtraBytes(cryptoAlgorithm));

    public override string ToString() => Support.Loader.DotNetToJavaName(GetType()) + "@" + GetHashCode().ToString("x") + ':' + GetURI();

    /// <summary>Turns an SSK edition of this USK back into the USK form; returns the URI unchanged otherwise.</summary>
    public FreenetURI TurnMySSKIntoUSK(FreenetURI uri)
    {
        if (uri.GetKeyType() == "SSK" &&
            uri.GetRoutingKey().AsSpan().SequenceEqual(pubKeyHash) &&
            uri.GetCryptoKey().AsSpan().SequenceEqual(cryptoKey) &&
            uri.GetExtra().AsSpan().SequenceEqual(ClientSSK.GetExtraBytes(cryptoAlgorithm)) &&
            uri.GetDocName() != null &&
            uri.GetDocName()!.StartsWith(siteName, StringComparison.Ordinal))
        {
            string doc = uri.GetDocName()!.Substring(siteName.Length);
            if (doc.Length < 2 || doc[0] != '-') return uri;
            doc = doc.Substring(1);
            if (!FreenetURI.TryParseJavaLong(doc, out long edition))
            {
                Logger.Normal(this, "Trying to turn SSK back into USK: " + uri + " doc=" + doc + " caught NumberFormatException");
                return uri;
            }
            if (doc != edition.ToString(System.Globalization.CultureInfo.InvariantCulture)) return uri;
            return new FreenetURI("USK", siteName, uri.GetAllMetaStrings(), pubKeyHash, cryptoKey, ClientSSK.GetExtraBytes(cryptoAlgorithm), edition);
        }
        return uri;
    }

    public int CompareTo(USK? o)
    {
        if (ReferenceEquals(this, o)) return 0;
        if (cryptoAlgorithm < o!.cryptoAlgorithm) return -1;
        if (cryptoAlgorithm > o.cryptoAlgorithm) return 1;
        int cmp = Fields.CompareBytes(pubKeyHash, o.pubKeyHash);
        if (cmp != 0) return cmp;
        cmp = Fields.CompareBytes(cryptoKey, o.cryptoKey);
        if (cmp != 0) return cmp;
        cmp = string.CompareOrdinal(siteName, o.siteName);
        if (cmp != 0) return cmp;
        if (suggestedEdition > o.suggestedEdition) return 1;
        if (suggestedEdition < o.suggestedEdition) return -1;
        return 0;
    }

    public static readonly IComparer<USK> FAST_COMPARATOR = Comparer<USK>.Create((o1, o2) =>
    {
        if (o1.hashCode > o2.hashCode) return 1;
        if (o1.hashCode < o2.hashCode) return -1;
        return o1.CompareTo(o2);
    });

    public byte[] GetPubKeyHash() => (byte[])pubKeyHash.Clone();

    public bool SamePubKeyHash(NodeSSK k) => k.GetPubKeyHash().AsSpan().SequenceEqual(pubKeyHash);
}

/// <summary>A USK with its private key, so editions can be inserted.</summary>
public class InsertableUSK : USK
{
    public readonly DSAPrivateKey privKey;

    public static InsertableUSK CreateInsertable(FreenetURI uri, bool persistent)
    {
        if (!uri.GetKeyType().Equals("USK", StringComparison.OrdinalIgnoreCase)) throw new MalformedURLException();
        InsertableClientSSK ssk = InsertableClientSSK.Create(uri.SetKeyType("SSK"));
        return new InsertableUSK(ssk.docName, ssk.pubKeyHash, ssk.cryptoKey, ssk.privKey, uri.GetSuggestedEdition(), ssk.cryptoAlgorithm);
    }

    internal InsertableUSK(string docName, byte[] pubKeyHash, byte[] cryptoKey, DSAPrivateKey key, long suggestedEdition, byte cryptoAlgorithm)
        : base(pubKeyHash, cryptoKey, docName, suggestedEdition, cryptoAlgorithm)
    {
        if (cryptoKey.Length != ClientSSK.CRYPTO_KEY_LENGTH)
            throw new MalformedURLException("Decryption key wrong length: " + cryptoKey.Length + " should be " + ClientSSK.CRYPTO_KEY_LENGTH);
        privKey = key;
    }

    public USK GetUSK() => new(pubKeyHash, cryptoKey, siteName, suggestedEdition, cryptoAlgorithm);

    public InsertableClientSSK GetInsertableSSK(long ver) => GetInsertableSSK(siteName + SEPARATOR + ver);

    public InsertableClientSSK GetInsertableSSK(string @string)
    {
        try
        {
            return new InsertableClientSSK(@string, pubKeyHash, new DSAPublicKey(GetCryptoGroup(), privKey), privKey, cryptoKey, cryptoAlgorithm);
        }
        catch (MalformedURLException e)
        {
            Logger.Error(this, "Caught " + e + " should not be possible in USK.getSSK", e);
            throw new InvalidOperationException(e.Message, e);
        }
    }

    public InsertableUSK PrivCopy(long edition) =>
        edition == suggestedEdition ? this : new InsertableUSK(siteName, pubKeyHash, cryptoKey, privKey, edition, cryptoAlgorithm);

    public DSAGroup GetCryptoGroup() => Global.DSAgroupBigA;
}
