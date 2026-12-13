using System.Numerics;
using Freenet.Compat;
using Freenet.Crypt;
using Freenet.IO;
using Freenet.Store;
using Freenet.Support;
using Freenet.Support.Api;
using Freenet.Support.Compress;
using Freenet.Support.IO;
using COMPRESSOR_TYPE = Freenet.Support.Compress.ICompressor.COMPRESSOR_TYPE;

namespace Freenet.Keys;

/// <summary>A block stored on the network: its key, headers, data and (for SSKs) public key.</summary>
public interface IKeyBlock : IStorableBlock
{
    const int HASH_SHA256 = 1;

    Key GetKey();

    byte[] GetRawHeaders();

    byte[] GetRawData();

    byte[]? GetPubkeyBytes();
}

/// <summary>A node-level key: the routing key of a block (CHK or SSK).</summary>
public abstract class Key : IWritableToDataOutputStream, IComparable<Key>
{
    internal readonly int hash;
    internal double cachedNormalizedDouble;
    /// <summary>For CHKs the hash of the block; for SSKs H(E(H(docname)) + H(pubkey)).</summary>
    internal readonly byte[] routingKey;

    public const byte ALGO_AES_PCFB_256_SHA256 = 2;
    public const byte ALGO_AES_CTR_256_SHA256 = 3;

    private static volatile bool logMINOR;

    static Key()
    {
        Logger.RegisterLogThresholdCallback(new LogThresholdCallback(() => logMINOR = Logger.ShouldLog(LogLevel.MINOR, typeof(Key))));
    }

    protected Key(byte[] routingKey)
    {
        this.routingKey = routingKey;
        hash = Fields.HashCode(routingKey);
        cachedNormalizedDouble = -1;
    }

    protected Key(Key key)
    {
        hash = key.hash;
        cachedNormalizedDouble = key.cachedNormalizedDouble;
        routingKey = (byte[])key.routingKey.Clone();
    }

    public abstract Key CloneKey();

    public abstract void Write(IDataOutput _index);

    public abstract void WriteToDataOutputStream(DataOutputStream stream);

    /// <summary>Reads a key written by Write: type byte, subtype (crypto algorithm) byte, then the key.</summary>
    public static Key Read(IDataInput raf)
    {
        byte type = raf.ReadByte();
        byte subtype = raf.ReadByte();
        if (type == NodeCHK.BASE_TYPE) return NodeCHK.ReadCHK(raf, subtype);
        if (type == NodeSSK.BASE_TYPE) return NodeSSK.ReadSSK(raf, subtype);
        throw new IOException("Unrecognized format: " + (sbyte)type);
    }

    public static IKeyBlock CreateBlock(short keyType, byte[] keyBytes, byte[] headersBytes, byte[] dataBytes, byte[]? pubkeyBytes)
    {
        byte type = (byte)(keyType >> 8);
        byte subtype = (byte)(keyType & 0xFF);
        if (type == NodeCHK.BASE_TYPE) return CHKBlock.Construct(dataBytes, headersBytes, subtype);
        if (type == NodeSSK.BASE_TYPE)
        {
            DSAPublicKey pubKey;
            try
            {
                pubKey = new DSAPublicKey(pubkeyBytes!);
            }
            catch (Exception e) when (e is IOException or CryptFormatException)
            {
                throw new KeyVerifyException("Failed to construct pubkey: " + e, e);
            }
            var key = new NodeSSK(pubKey.AsBytesHash(), keyBytes, pubKey, subtype);
            return new SSKBlock(dataBytes, headersBytes, key, false);
        }
        throw new KeyVerifyException("No such key type " + ((int)(sbyte)type).ToString("x"));
    }

    /// <summary>The key's location in [0, 1): from SHA-256 of the routing key and type.</summary>
    public double ToNormalizedDouble()
    {
        lock (this)
        {
            if (cachedNormalizedDouble > 0) return cachedNormalizedDouble;
            MessageDigest md = SHA256.GetMessageDigest();
            if (routingKey == null) throw new NullReferenceException();
            md.Update(routingKey);
            int TYPE = GetType();
            md.Update((byte)(TYPE >> 8));
            md.Update((byte)TYPE);
            byte[] digest = md.Digest();
            SHA256.ReturnMessageDigest(md);
            cachedNormalizedDouble = Util.KeyDigestAsNormalizedDouble(digest);
            return cachedNormalizedDouble;
        }
    }

    /// <summary>Base type (high byte) and crypto algorithm (low byte).</summary>
    public new abstract short GetType();

    public override int GetHashCode() => hash;

    public override bool Equals(object? o) => o is Key k && routingKey.AsSpan().SequenceEqual(k.routingKey);

    /// <summary>Java's Object.toString(): "freenet.keys.NodeCHK@hash".</summary>
    protected string BaseToString() => Support.Loader.DotNetToJavaName(base.GetType()) + "@" + GetHashCode().ToString("x");

    public override string ToString() => BaseToString();

    /// <summary>Decompresses a block's payload (prefixed by its decompressed length) into a bucket.</summary>
    internal static IBucket Decompress(bool isCompressed, byte[] input, int inputLength, IBucketFactory bf, long maxLength, short compressionAlgorithm, bool shortLength)
    {
        if (maxLength < 0) throw new ArgumentException("maxlength=" + maxLength);
        if (input.Length < inputLength) throw new IndexOutOfRangeException(input.Length + "<" + inputLength);
        if (!isCompressed) return BucketTools.MakeImmutableBucket(bf, input, inputLength);
        if (logMINOR) Logger.Minor(typeof(Key), "Decompressing " + inputLength + " bytes in decode with codec " + compressionAlgorithm);
        int inputOffset = shortLength ? 2 : 4;
        if (inputLength < inputOffset + 1) throw new CHKDecodeException("No bytes to decompress");
        int len = shortLength
            ? ((input[0] & 0xff) << 8) + (input[1] & 0xff)
            : ((((((input[0] & 0xff) << 8) + (input[1] & 0xff)) << 8) + (input[2] & 0xff)) << 8) + (input[3] & 0xff);
        if (len > maxLength) throw new TooBigException("Invalid precompressed size: " + len + " maxlength=" + maxLength);
        COMPRESSOR_TYPE decompressor = COMPRESSOR_TYPE.GetCompressorByMetadataID(compressionAlgorithm)
                                       ?? throw new CHKDecodeException("Unknown compression algorithm: " + compressionAlgorithm);
        IBucket inputBucket = new SimpleReadOnlyArrayBucket(input, inputOffset, inputLength - inputOffset);
        IBucket outputBucket = bf.MakeBucket(maxLength);
        Stream outputStream = outputBucket.GetOutputStream();
        Stream inputStream = inputBucket.GetInputStream();
        try
        {
            decompressor.Decompress(inputStream, outputStream, maxLength, -1);
        }
        catch (CompressionOutputSizeException)
        {
            throw new TooBigException("Too big");
        }
        finally
        {
            inputStream.Dispose();
            outputStream.Dispose();
            inputBucket.Free();
        }
        return outputBucket;
    }

    internal sealed class Compressed(byte[] finalData, short compressionAlgorithm)
    {
        internal readonly byte[] compressedData = finalData;
        internal readonly short compressionAlgorithm = compressionAlgorithm;
    }

    /// <summary>
    /// Compresses data for a block: tries each codec in turn (unless the data already fits) and
    /// prefixes the decompressed length (2 or 4 bytes). The output must be identical to the Java
    /// node's, since a CHK is the hash of it.
    /// </summary>
    internal static Compressed Compress(IBucket sourceData, bool dontCompress, short alreadyCompressedCodec, long sourceLength,
        long MAX_LENGTH_BEFORE_COMPRESSION, int MAX_COMPRESSED_DATA_LENGTH, bool shortLength, string? compressordescriptor)
    {
        byte[]? finalData = null;
        short compressionAlgorithm = -1;
        int maxCompressedDataLength = MAX_COMPRESSED_DATA_LENGTH - (shortLength ? 2 : 4);
        if (sourceData.Size() > MAX_LENGTH_BEFORE_COMPRESSION) throw new KeyEncodeException("Too big");
        if (!dontCompress || alreadyCompressedCodec >= 0)
        {
            byte[]? cbuf = null;
            if (alreadyCompressedCodec >= 0)
            {
                if (sourceData.Size() > maxCompressedDataLength) throw new TooBigException("Too big (precompressed)");
                compressionAlgorithm = alreadyCompressedCodec;
                cbuf = BucketTools.ToByteArray(sourceData);
                if (sourceLength > MAX_LENGTH_BEFORE_COMPRESSION) throw new TooBigException("Too big");
            }
            else if (sourceData.Size() > maxCompressedDataLength)
            {
                // Determine the best compression algorithm.
                foreach (COMPRESSOR_TYPE comp in COMPRESSOR_TYPE.GetCompressorsArray(compressordescriptor))
                {
                    IBucket compressedData;
                    try
                    {
                        compressedData = comp.Compress(sourceData, new ArrayBucketFactory(), long.MaxValue, maxCompressedDataLength);
                    }
                    catch (CompressionOutputSizeException)
                    {
                        continue;
                    }
                    if (compressedData.Size() <= maxCompressedDataLength)
                    {
                        compressionAlgorithm = comp.metadataID;
                        sourceLength = sourceData.Size();
                        cbuf = BucketTools.ToByteArray(compressedData);
                        break;
                    }
                }
            }
            if (cbuf != null)
            {
                // Use it.
                int compressedLength = cbuf.Length;
                finalData = new byte[compressedLength + (shortLength ? 2 : 4)];
                Array.Copy(cbuf, 0, finalData, shortLength ? 2 : 4, compressedLength);
                if (!shortLength)
                {
                    finalData[0] = (byte)((sourceLength >> 24) & 0xff);
                    finalData[1] = (byte)((sourceLength >> 16) & 0xff);
                    finalData[2] = (byte)((sourceLength >> 8) & 0xff);
                    finalData[3] = (byte)(sourceLength & 0xff);
                }
                else
                {
                    finalData[0] = (byte)((sourceLength >> 8) & 0xff);
                    finalData[1] = (byte)(sourceLength & 0xff);
                }
            }
        }
        if (finalData == null)
        {
            // Not compressed or not compressible; no size bytes are written.
            if (sourceData.Size() > MAX_COMPRESSED_DATA_LENGTH)
                throw new CHKEncodeException("Too big: " + sourceData.Size() + " should be " + MAX_COMPRESSED_DATA_LENGTH);
            finalData = BucketTools.ToByteArray(sourceData);
        }
        return new Compressed(finalData, compressionAlgorithm);
    }

    public virtual byte[] GetRoutingKey() => routingKey;

    /// <summary>The part of the key that is not derived from elsewhere: the routing key for CHKs, E(H(docname)) for SSKs.</summary>
    public virtual byte[] GetKeyBytes() => routingKey;

    public static IClientKeyBlock CreateKeyBlock(ClientKey key, IKeyBlock block) =>
        key is ClientSSK ssk ? ClientSSKBlock.Construct((SSKBlock)block, ssk) : new ClientCHKBlock((CHKBlock)block, (ClientCHK)key);

    /// <summary>The key including its type bytes, as stored in the datastore.</summary>
    public abstract byte[] GetFullKey();

    /// <summary>A copy for long-term storage (without the cached pubkey for SSKs).</summary>
    public abstract Key ArchivalCopy();

    public static bool IsValidCryptoAlgorithm(byte cryptoAlgorithm) =>
        cryptoAlgorithm == ALGO_AES_PCFB_256_SHA256 || cryptoAlgorithm == ALGO_AES_CTR_256_SHA256;

    public abstract int CompareTo(Key? other);
}

/// <summary>A CHK as seen by a node: the routing key (hash of the encrypted block) and the crypto algorithm.</summary>
public class NodeCHK : Key
{
    public const short FULL_KEY_LENGTH = 34;
    public const int KEY_LENGTH = 32;
    public const byte BASE_TYPE = 1;

    internal readonly byte cryptoAlgorithm;

    public NodeCHK(byte[] routingKey2, byte cryptoAlgorithm) : base(routingKey2)
    {
        if (routingKey2.Length != KEY_LENGTH) throw new ArgumentException("Wrong length: " + routingKey2.Length + " should be " + KEY_LENGTH);
        this.cryptoAlgorithm = cryptoAlgorithm;
    }

    private NodeCHK(NodeCHK key) : base(key)
    {
        cryptoAlgorithm = key.cryptoAlgorithm;
    }

    public override Key CloneKey() => new NodeCHK(this);

    public sealed override void WriteToDataOutputStream(DataOutputStream stream) => Write(stream);

    public override string ToString() => BaseToString() + '@' + Base64.Encode(routingKey) + ':' + hash.ToString("x");

    public sealed override void Write(IDataOutput _index)
    {
        _index.WriteShort(GetType());
        _index.Write(routingKey);
    }

    public static Key ReadCHK(IDataInput raf, byte algo)
    {
        byte[] buf = new byte[KEY_LENGTH];
        raf.ReadFully(buf);
        return new NodeCHK(buf, algo);
    }

    public override bool Equals(object? key)
    {
        if (ReferenceEquals(key, this)) return true;
        return key is NodeCHK chk && chk.routingKey.AsSpan().SequenceEqual(routingKey) && cryptoAlgorithm == chk.cryptoAlgorithm;
    }

    public override int GetHashCode() => base.GetHashCode();

    public override short GetType() => (short)((BASE_TYPE << 8) + (cryptoAlgorithm & 0xFF));

    public override byte[] GetRoutingKey() => routingKey;

    public override byte[] GetFullKey()
    {
        byte[] buf = new byte[FULL_KEY_LENGTH];
        short type = GetType();
        buf[0] = (byte)(type >> 8);
        buf[1] = (byte)(type & 0xFF);
        Array.Copy(routingKey, 0, buf, 2, routingKey.Length);
        return buf;
    }

    public static byte CryptoAlgorithmFromFullKey(byte[] fullKey) => fullKey[1];

    /// <summary>The routing key from a full key (also accepts a bare routing key, and recovers keys stored wrongly).</summary>
    public static byte[]? RoutingKeyFromFullKey(byte[] keyBuf)
    {
        if (keyBuf.Length == KEY_LENGTH) return keyBuf;
        if (keyBuf.Length != FULL_KEY_LENGTH)
        {
            Logger.Error(typeof(NodeCHK), "routingKeyFromFullKey() on " + keyBuf.Length + " bytes");
            return null;
        }
        if (keyBuf[0] != 1 || (keyBuf[1] != ALGO_AES_PCFB_256_SHA256 && keyBuf[1] != ALGO_AES_CTR_256_SHA256))
        {
            if (keyBuf[^1] == 0 && keyBuf[^2] == 0) Logger.Minor(typeof(NodeCHK), "Recovering routing-key stored wrong as full-key (two nulls at end)");
            else Logger.Error(typeof(NodeCHK), "Maybe recovering routing-key stored wrong as full-key");
            return Java.ArraysCopyOf(keyBuf, KEY_LENGTH);
        }
        return keyBuf.AsSpan(2, KEY_LENGTH).ToArray();
    }

    public override int CompareTo(Key? arg0)
    {
        if (arg0 is NodeSSK) return 1;
        return Fields.CompareBytes(routingKey, ((NodeCHK)arg0!).routingKey);
    }

    public override Key ArchivalCopy() => new NodeCHK(this);
}

/// <summary>An SSK as seen by a node: hash of the public key and the encrypted hashed document name.</summary>
public class NodeSSK : Key
{
    internal readonly byte cryptoAlgorithm;
    /// <summary>SHA-256 of the public key.</summary>
    internal readonly byte[] pubKeyHash;
    /// <summary>E(H(docname)), encrypted with the crypto key.</summary>
    internal readonly byte[] encryptedHashedDocname;
    internal DSAPublicKey? pubKey;
    private readonly int hashCode;

    public const int SSK_VERSION = 1;
    public const int PUBKEY_HASH_SIZE = 32;
    public const int E_H_DOCNAME_SIZE = 32;
    public const byte BASE_TYPE = 2;
    public const int FULL_KEY_LENGTH = 66;
    public const int ROUTING_KEY_LENGTH = 32;

    public override string ToString() => BaseToString() + ":pkh=" + HexUtil.BytesToHex(pubKeyHash) + ":ehd=" + HexUtil.BytesToHex(encryptedHashedDocname);

    public override Key ArchivalCopy() => new ArchiveNodeSSK(pubKeyHash, encryptedHashedDocname, cryptoAlgorithm);

    public NodeSSK(byte[] pkHash, byte[] ehDocname, byte cryptoAlgorithm) : base(MakeRoutingKey(pkHash, ehDocname))
    {
        encryptedHashedDocname = ehDocname;
        pubKeyHash = pkHash;
        this.cryptoAlgorithm = cryptoAlgorithm;
        pubKey = null;
        if (ehDocname.Length != E_H_DOCNAME_SIZE) throw new ArgumentException("ehDocname must be " + E_H_DOCNAME_SIZE + " bytes");
        if (pkHash.Length != PUBKEY_HASH_SIZE) throw new ArgumentException("pubKeyHash must be " + PUBKEY_HASH_SIZE + " bytes");
        hashCode = Fields.HashCode(pkHash) ^ Fields.HashCode(ehDocname);
    }

    public NodeSSK(byte[] pkHash, byte[] ehDocname, DSAPublicKey? pubKey, byte cryptoAlgorithm) : base(MakeRoutingKey(pkHash, ehDocname))
    {
        encryptedHashedDocname = ehDocname;
        pubKeyHash = pkHash;
        this.cryptoAlgorithm = cryptoAlgorithm;
        this.pubKey = pubKey;
        if (pubKey != null)
        {
            byte[] hash = SHA256.Digest(pubKey.AsBytes());
            if (!hash.AsSpan().SequenceEqual(pkHash)) throw new SSKVerifyException("Invalid pubKey: wrong hash");
        }
        if (ehDocname.Length != E_H_DOCNAME_SIZE) throw new ArgumentException("ehDocname must be " + E_H_DOCNAME_SIZE + " bytes");
        if (pkHash.Length != PUBKEY_HASH_SIZE) throw new ArgumentException("pubKeyHash must be " + PUBKEY_HASH_SIZE + " bytes");
        hashCode = Fields.HashCode(pkHash) ^ Fields.HashCode(ehDocname);
    }

    private NodeSSK(NodeSSK key) : base(key)
    {
        cryptoAlgorithm = key.cryptoAlgorithm;
        pubKey = key.pubKey;
        pubKeyHash = (byte[])key.pubKeyHash.Clone();
        encryptedHashedDocname = (byte[])key.encryptedHashedDocname.Clone();
        hashCode = key.hashCode;
    }

    public override Key CloneKey() => new NodeSSK(this);

    // routingKey = H( E(H(docname)) + H(pubkey) )
    private static byte[] MakeRoutingKey(byte[] pkHash, byte[] ehDocname)
    {
        MessageDigest md256 = SHA256.GetMessageDigest();
        md256.Update(ehDocname);
        md256.Update(pkHash);
        byte[] key = md256.Digest();
        SHA256.ReturnMessageDigest(md256);
        return key;
    }

    public override void Write(IDataOutput _index)
    {
        _index.WriteShort(GetType());
        _index.Write(encryptedHashedDocname);
        _index.Write(pubKeyHash);
    }

    public static Key ReadSSK(IDataInput raf, byte cryptoAlgorithm)
    {
        byte[] buf = new byte[E_H_DOCNAME_SIZE];
        raf.ReadFully(buf);
        byte[] buf2 = new byte[PUBKEY_HASH_SIZE];
        raf.ReadFully(buf2);
        try
        {
            return new NodeSSK(buf2, buf, null, cryptoAlgorithm);
        }
        catch (SSKVerifyException e)
        {
            throw new InvalidOperationException("Impossible", e);
        }
    }

    public override short GetType() => (short)((BASE_TYPE << 8) + (cryptoAlgorithm & 0xff));

    public override void WriteToDataOutputStream(DataOutputStream stream) => Write(stream);

    public bool HasPubKey() => pubKey != null;

    public DSAPublicKey? GetPubKey() => pubKey;

    public byte[] GetPubKeyHash() => pubKeyHash;

    public virtual void SetPubKey(DSAPublicKey? pubKey2)
    {
        if (ReferenceEquals(pubKey, pubKey2)) return;
        if (pubKey2 == null) return;
        if (pubKey == null || !pubKey2.Equals(pubKey))
        {
            byte[] newPubKeyHash = SHA256.Digest(pubKey2.AsBytes());
            if (pubKeyHash.AsSpan().SequenceEqual(newPubKeyHash))
            {
                if (pubKey != null)
                {
                    // Same hash yet different keys!
                    Logger.Error(this, "Found SHA-256 collision or something... WTF?");
                    throw new SSKVerifyException("Invalid new pubkey: " + pubKey2 + " old pubkey: " + pubKey);
                }
                // Valid key, assign.
            }
            else
            {
                throw new SSKVerifyException("New pubkey has invalid hash");
            }
            pubKey = pubKey2;
        }
    }

    public override bool Equals(object? o)
    {
        if (ReferenceEquals(o, this)) return true;
        if (o is not NodeSSK key) return false;
        return key.encryptedHashedDocname.AsSpan().SequenceEqual(encryptedHashedDocname) &&
               key.pubKeyHash.AsSpan().SequenceEqual(pubKeyHash) &&
               key.routingKey.AsSpan().SequenceEqual(routingKey);
        // cachedNormalizedDouble and pubKey are derived.
    }

    public override int GetHashCode() => hashCode;

    public override byte[] GetKeyBytes() => encryptedHashedDocname;

    public override byte[] GetFullKey()
    {
        byte[] buf = new byte[FULL_KEY_LENGTH];
        short type = GetType();
        buf[0] = (byte)(type >> 8);
        buf[1] = (byte)(type & 0xFF);
        Array.Copy(encryptedHashedDocname, 0, buf, 2, E_H_DOCNAME_SIZE);
        Array.Copy(pubKeyHash, 0, buf, 2 + E_H_DOCNAME_SIZE, PUBKEY_HASH_SIZE);
        return buf;
    }

    public static NodeSSK Construct(byte[] buf)
    {
        if (buf[0] != 2) throw new SSKVerifyException("Unknown type byte " + (sbyte)buf[0]);
        byte cryptoAlgorithm = buf[1];
        if (cryptoAlgorithm != ALGO_AES_PCFB_256_SHA256) throw new SSKVerifyException("Unknown crypto algorithm " + (sbyte)buf[1]);
        byte[] encryptedHashedDocname = buf.AsSpan(2, E_H_DOCNAME_SIZE).ToArray();
        byte[] pubkeyHash = buf.AsSpan(2 + E_H_DOCNAME_SIZE, PUBKEY_HASH_SIZE).ToArray();
        return new NodeSSK(pubkeyHash, encryptedHashedDocname, null, cryptoAlgorithm);
    }

    /// <summary>Fills in the public key from the cache if it is missing; returns whether it was found.</summary>
    public virtual bool GrabPubkey(IGetPubkey pubkeyCache, bool canReadClientCache, bool forULPR, BlockMetadata? meta)
    {
        if (pubKey != null) return false;
        pubKey = pubkeyCache.GetKey(pubKeyHash, canReadClientCache, forULPR, meta);
        return pubKey != null;
    }

    public static byte[] RoutingKeyFromFullKey(byte[] keyBuf)
    {
        if (keyBuf.Length != FULL_KEY_LENGTH) Logger.Error(typeof(NodeSSK), "routingKeyFromFullKey() on buffer length " + keyBuf.Length);
        byte[] encryptedHashedDocname = keyBuf.AsSpan(2, E_H_DOCNAME_SIZE).ToArray();
        byte[] pubKeyHash = keyBuf.AsSpan(2 + E_H_DOCNAME_SIZE, PUBKEY_HASH_SIZE).ToArray();
        return MakeRoutingKey(pubKeyHash, encryptedHashedDocname);
    }

    public override int CompareTo(Key? arg0)
    {
        if (arg0 is NodeCHK) return -1;
        var key = (NodeSSK)arg0!;
        int result = Fields.CompareBytes(encryptedHashedDocname, key.encryptedHashedDocname);
        if (result != 0) return result;
        return Fields.CompareBytes(pubKeyHash, key.pubKeyHash);
    }
}

/// <summary>A NodeSSK for long-term storage: never holds a public key.</summary>
internal sealed class ArchiveNodeSSK : NodeSSK
{
    public ArchiveNodeSSK(byte[] pubKeyHash, byte[] encryptedHashedDocname, byte cryptoAlgorithm) : base(pubKeyHash, encryptedHashedDocname, cryptoAlgorithm) { }

    public override void SetPubKey(DSAPublicKey? pubKey2) => throw new NotSupportedException();

    public override bool GrabPubkey(IGetPubkey pubkeyCache, bool canReadClientCache, bool forULPR, BlockMetadata? meta) => throw new NotSupportedException();
}

/// <summary>A CHK block: 36 bytes of headers and 32KB of encrypted data, verified against its hash.</summary>
public class CHKBlock : IKeyBlock
{
    internal readonly byte[] data;
    internal readonly byte[] headers;
    internal readonly short hashIdentifier;
    internal readonly NodeCHK chk;
    private readonly int hashCode;

    public const int MAX_LENGTH_BEFORE_COMPRESSION = int.MaxValue;
    public const int TOTAL_HEADERS_LENGTH = 36;
    public const int DATA_LENGTH = 32768;
    /// <summary>Maximum length of compressed payload.</summary>
    public const int MAX_COMPRESSED_DATA_LENGTH = DATA_LENGTH - 4;

    public override string ToString() => Support.Loader.DotNetToJavaName(base.GetType()) + "@" + GetHashCode().ToString("x") + ": chk=" + chk;

    public byte[] GetHeaders() => headers;

    public byte[] GetData() => data;

    public static CHKBlock Construct(byte[] data, byte[] header, byte cryptoAlgorithm) => new(data, header, null, true, cryptoAlgorithm);

    public CHKBlock(byte[] data2, byte[] header2, NodeCHK key) : this(data2, header2, key, key.cryptoAlgorithm) { }

    public CHKBlock(byte[] data2, byte[] header2, NodeCHK key, byte cryptoAlgorithm) : this(data2, header2, key, true, cryptoAlgorithm) { }

    public CHKBlock(byte[] data2, byte[] header2, NodeCHK? key, bool verify, byte cryptoAlgorithm)
    {
        data = data2;
        headers = header2;
        if (headers.Length != TOTAL_HEADERS_LENGTH) throw new ArgumentException("Wrong length: " + headers.Length + " should be " + TOTAL_HEADERS_LENGTH);
        hashIdentifier = (short)(((headers[0] & 0xff) << 8) + (headers[1] & 0xff));
        if (key != null && !verify)
        {
            chk = key;
            hashCode = key.GetHashCode() ^ Fields.HashCode(data) ^ Fields.HashCode(headers) ^ cryptoAlgorithm;
            return;
        }
        // Minimal verification: the hash of headers and data is the key.
        if (hashIdentifier != IKeyBlock.HASH_SHA256) throw new CHKVerifyException("Hash not SHA-256");
        MessageDigest md = SHA256.GetMessageDigest();
        md.Update(headers);
        md.Update(data);
        byte[] hash = md.Digest();
        SHA256.ReturnMessageDigest(md);
        if (key == null)
        {
            chk = new NodeCHK(hash, cryptoAlgorithm);
        }
        else
        {
            chk = key;
            if (!hash.AsSpan().SequenceEqual(chk.routingKey)) throw new CHKVerifyException("Hash does not verify");
            // Otherwise it checks out.
        }
        hashCode = chk.GetHashCode() ^ Fields.HashCode(data) ^ Fields.HashCode(headers) ^ cryptoAlgorithm;
    }

    public NodeCHK GetKey() => chk;

    Key IKeyBlock.GetKey() => chk;

    public byte[] GetRawHeaders() => headers;

    public byte[] GetRawData() => data;

    public byte[]? GetPubkeyBytes() => null;

    public byte[] GetFullKey() => GetKey().GetFullKey();

    public byte[] GetRoutingKey() => GetKey().GetRoutingKey();

    public override int GetHashCode() => hashCode;

    public override bool Equals(object? o)
    {
        if (o is not CHKBlock block) return false;
        return chk.Equals(block.chk) && data.AsSpan().SequenceEqual(block.data) && headers.AsSpan().SequenceEqual(block.headers) &&
               hashIdentifier == block.hashIdentifier;
    }
}

/// <summary>
/// An SSK block: 1KB of data and the headers (hash and cipher ids, E(H(docname)), the encrypted
/// headers and the DSA signature), verified against the public key.
/// </summary>
public class SSKBlock : IKeyBlock
{
    private static volatile bool logMINOR;

    static SSKBlock()
    {
        Logger.RegisterLogThresholdCallback(new LogThresholdCallback(() => logMINOR = Logger.ShouldLog(LogLevel.MINOR, typeof(SSKBlock))));
    }

    // Headers up to (not including) the signature are compared by Equals.
    private const int HEADER_COMPARE_TO = 71;

    internal readonly byte[] data;
    internal readonly byte[] headers;
    /// <summary>Index of the start of the encrypted headers.</summary>
    internal readonly int headersOffset;
    internal readonly NodeSSK nodeKey;
    internal readonly DSAPublicKey pubKey;
    internal readonly short hashIdentifier;
    internal readonly short symCipherIdentifier;
    private readonly int hashCode;

    public const short DATA_LENGTH = 1024;
    /// <summary>Maximum length of compressed payload.</summary>
    public const int MAX_COMPRESSED_DATA_LENGTH = DATA_LENGTH - 2;
    internal const short SIG_R_LENGTH = 32;
    internal const short SIG_S_LENGTH = 32;
    internal const short E_H_DOCNAME_LENGTH = 32;
    public const short TOTAL_HEADERS_LENGTH = 2 + SIG_R_LENGTH + SIG_S_LENGTH + 2 + E_H_DOCNAME_LENGTH + ClientSSKBlock.DATA_DECRYPT_KEY_LENGTH + 2 + 2;
    internal const short ENCRYPTED_HEADERS_LENGTH = 36;

    public override bool Equals(object? o)
    {
        if (o is not SSKBlock block) return false;
        if (!block.pubKey.Equals(pubKey)) return false;
        if (!block.nodeKey.Equals(nodeKey)) return false;
        if (block.headersOffset != headersOffset) return false;
        if (block.hashIdentifier != hashIdentifier) return false;
        if (block.symCipherIdentifier != symCipherIdentifier) return false;
        // Only compare some of the headers (the signature may differ).
        for (int i = 0; i < HEADER_COMPARE_TO; i++)
            if (block.headers[i] != headers[i]) return false;
        return block.data.AsSpan().SequenceEqual(data);
    }

    public override int GetHashCode() => hashCode;

    /// <summary>Initialises and verifies the block (the signature is checked unless dontVerify, or always at MINOR logging).</summary>
    public SSKBlock(byte[] data, byte[] headers, NodeSSK nodeKey, bool dontVerify)
    {
        if (headers.Length != TOTAL_HEADERS_LENGTH) throw new ArgumentException("Headers.length=" + headers.Length + " should be " + TOTAL_HEADERS_LENGTH);
        this.data = data;
        this.headers = headers;
        this.nodeKey = nodeKey;
        if (data.Length != DATA_LENGTH) throw new SSKVerifyException("Data length wrong: " + data.Length + " should be " + DATA_LENGTH);
        pubKey = nodeKey.GetPubKey() ?? throw new SSKVerifyException("PubKey was null from " + nodeKey);
        // Now verify it.
        hashIdentifier = (short)(((headers[0] & 0xff) << 8) + (headers[1] & 0xff));
        if (hashIdentifier != IKeyBlock.HASH_SHA256) throw new SSKVerifyException("Hash not SHA-256");
        int x = 2;
        symCipherIdentifier = (short)(((headers[x] & 0xff) << 8) + (headers[x + 1] & 0xff));
        x += 2;
        // Then E(H(docname)).
        byte[] ehDocname = headers.AsSpan(x, E_H_DOCNAME_LENGTH).ToArray();
        x += E_H_DOCNAME_LENGTH;
        headersOffset = x; // index of the start of the encrypted headers
        x += ENCRYPTED_HEADERS_LENGTH;
        // Extract the signature.
        if (x + SIG_R_LENGTH + SIG_S_LENGTH > headers.Length)
            throw new SSKVerifyException("Headers too short: " + headers.Length + " should be at least " + x + SIG_R_LENGTH + SIG_S_LENGTH);
        if (!dontVerify || logMINOR)
        {
            // Force verification at MINOR logging.
            byte[] bufR = headers.AsSpan(x, SIG_R_LENGTH).ToArray();
            x += SIG_R_LENGTH;
            byte[] bufS = headers.AsSpan(x, SIG_S_LENGTH).ToArray();
            // Compute the hash on the data.
            MessageDigest md = SHA256.GetMessageDigest();
            md.Update(data);
            byte[] dataHash = md.Digest();
            // All headers up to and not including the signature.
            md.Update(headers, 0, headersOffset + ENCRYPTED_HEADERS_LENGTH);
            // Then the implicit data hash.
            md.Update(dataHash);
            // Makes the implicit overall hash.
            byte[] overallHash = md.Digest();
            SHA256.ReturnMessageDigest(md);
            BigInteger r = Java.PositiveBigInteger(bufR);
            BigInteger s = Java.PositiveBigInteger(bufS);
            var dsa = new DSASigner();
            dsa.InitVerify(pubKey.GetY(), Global.GetDSAgroupBigAParameters());
            // We probably don't need to try both here, but it makes the code more robust.
            if (!(dsa.VerifySignature(Global.TruncateHash(overallHash), r, s) || dsa.VerifySignature(overallHash, r, s)))
            {
                if (dontVerify) Logger.Error(this, "DSA verification failed with dontVerify!!!!");
                throw new SSKVerifyException("Signature verification failed for node-level SSK");
            }
        }
        if (!ehDocname.AsSpan().SequenceEqual(nodeKey.encryptedHashedDocname))
            throw new SSKVerifyException("E(H(docname)) wrong - wrong key?? \nfrom headers: " + HexUtil.BytesToHex(ehDocname) +
                                         "\nfrom key:     " + HexUtil.BytesToHex(nodeKey.encryptedHashedDocname));
        hashCode = Fields.HashCode(data) ^ Fields.HashCode(headers) ^ nodeKey.GetHashCode() ^ pubKey.GetHashCode() ^ hashIdentifier;
    }

    public NodeSSK GetKey() => nodeKey;

    Key IKeyBlock.GetKey() => nodeKey;

    public byte[] GetRawHeaders() => headers;

    public byte[] GetRawData() => data;

    public DSAPublicKey GetPubKey() => pubKey;

    public byte[]? GetPubkeyBytes() => pubKey.AsBytes();

    public byte[] GetFullKey() => GetKey().GetFullKey();

    public byte[] GetRoutingKey() => GetKey().GetRoutingKey();
}
