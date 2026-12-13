using Freenet.Compat;
using Freenet.Keys;
using Freenet.Support;

namespace Freenet.Client.Async;

/// <summary>
/// Keys for one splitfile segment, packed into flat byte arrays (port of
/// freenet.client.async.SplitFileSegmentKeys). Layout and read/write formats are on-wire
/// metadata formats and must not change.
/// </summary>
public class SplitFileSegmentKeys : ICloneable
{
    public readonly int dataBlocks;
    public readonly int checkBlocks;
    /// <summary>Common decryption key, if the splitfile uses a single crypto key.</summary>
    public readonly byte[]? commonDecryptKey;
    public readonly byte[]? commonExtraBytes;
    public readonly byte[] routingKeys;
    public readonly byte[]? decryptKeys;
    public readonly byte[]? extraBytesForKeys;

    internal const int EXTRA_BYTES_LENGTH = ClientCHK.EXTRA_LENGTH;

    /// <summary>Bare constructor for Metadata. It will read the actual keys later.</summary>
    public SplitFileSegmentKeys(int blocksPerSegment, int checkBlocksPerSegment, byte[]? splitfileSingleCryptoKey, byte splitfileSingleCryptoAlgorithm)
    {
        dataBlocks = blocksPerSegment;
        checkBlocks = checkBlocksPerSegment;
        routingKeys = new byte[NodeCHK.KEY_LENGTH * (dataBlocks + checkBlocks)];
        if (splitfileSingleCryptoKey != null)
        {
            commonDecryptKey = splitfileSingleCryptoKey;
            commonExtraBytes = ClientCHK.GetExtra(splitfileSingleCryptoAlgorithm, -1, false);
            decryptKeys = null;
            extraBytesForKeys = null;
        }
        else
        {
            commonDecryptKey = null;
            commonExtraBytes = null;
            decryptKeys = new byte[ClientCHK.CRYPTO_KEY_LENGTH * (dataBlocks + checkBlocks)];
            extraBytesForKeys = new byte[EXTRA_BYTES_LENGTH * (dataBlocks + checkBlocks)];
        }
    }

    protected SplitFileSegmentKeys()
    {
        routingKeys = null!;
    }

    public int GetBlockNumber(ClientCHK key, bool[]? ignoreSlots)
    {
        byte[] rkey = key.GetRoutingKey();
        byte[]? ckey = null;
        byte[]? extra = null;
        int x = 0;
        for (int i = 0; i < dataBlocks + checkBlocks; i++)
        {
            int oldX = x;
            x += NodeCHK.KEY_LENGTH;
            if (ignoreSlots != null && ignoreSlots[i]) continue;
            if (!Fields.ByteArrayEqual(routingKeys, rkey, oldX, 0, NodeCHK.KEY_LENGTH)) continue;
            ckey ??= key.GetCryptoKey();
            if (commonDecryptKey != null)
            {
                if (!commonDecryptKey.AsSpan().SequenceEqual(ckey)) continue;
            }
            else if (!Fields.ByteArrayEqual(decryptKeys!, ckey, oldX, 0, NodeCHK.KEY_LENGTH)) continue;
            extra ??= key.GetExtra();
            if (commonExtraBytes != null)
            {
                if (!commonExtraBytes.AsSpan().SequenceEqual(extra)) continue;
            }
            else if (!Fields.ByteArrayEqual(extraBytesForKeys!, extra, i * EXTRA_BYTES_LENGTH, 0, EXTRA_BYTES_LENGTH)) continue;
            return i;
        }
        return -1;
    }

    public int GetBlockNumber(NodeCHK key, bool[]? ignoreSlots)
    {
        byte[] rkey = key.GetRoutingKey();
        int x = 0;
        for (int i = 0; i < dataBlocks + checkBlocks; i++)
        {
            int oldX = x;
            x += NodeCHK.KEY_LENGTH;
            if (ignoreSlots != null && ignoreSlots[i]) continue;
            if (!Fields.ByteArrayEqual(routingKeys, rkey, oldX, 0, NodeCHK.KEY_LENGTH)) continue;
            return i;
        }
        return -1;
    }

    public int[] GetBlockNumbers(NodeCHK key, bool[]? ignoreSlots)
    {
        List<int>? results = null;
        byte[] rkey = key.GetRoutingKey();
        int x = 0;
        for (int i = 0; i < dataBlocks + checkBlocks; i++)
        {
            int oldX = x;
            x += NodeCHK.KEY_LENGTH;
            if (ignoreSlots != null && ignoreSlots[i]) continue;
            if (!Fields.ByteArrayEqual(routingKeys, rkey, oldX, 0, NodeCHK.KEY_LENGTH)) continue;
            (results ??= new List<int>()).Add(i);
        }
        return results == null ? Array.Empty<int>() : results.ToArray();
    }

    public NodeCHK? GetNodeKey(int x, bool[]? ignoreSlots, bool copy)
    {
        if (ignoreSlots != null && ignoreSlots[x]) return null;
        return GetNodeKey(x, copy);
    }

    public ClientCHK? GetKey(int x, bool[]? ignoreSlots, bool copy)
    {
        if (ignoreSlots != null && ignoreSlots[x]) return null;
        return GetKey(x, copy);
    }

    private ClientCHK GetKey(int x, bool copy)
    {
        byte[] routingKey = new byte[32];
        Array.Copy(routingKeys, x * NodeCHK.KEY_LENGTH, routingKey, 0, NodeCHK.KEY_LENGTH);
        byte[] decryptKey;
        if (commonDecryptKey != null)
            decryptKey = copy ? (byte[])commonDecryptKey.Clone() : commonDecryptKey;
        else
        {
            int offset = x * ClientCHK.CRYPTO_KEY_LENGTH;
            decryptKey = decryptKeys.AsSpan(offset, ClientCHK.CRYPTO_KEY_LENGTH).ToArray();
        }
        byte[] extra;
        if (commonExtraBytes != null)
            extra = copy ? (byte[])commonExtraBytes.Clone() : commonExtraBytes;
        else
        {
            int offset = x * EXTRA_BYTES_LENGTH;
            extra = extraBytesForKeys.AsSpan(offset, EXTRA_BYTES_LENGTH).ToArray();
        }
        try
        {
            return new ClientCHK(routingKey, decryptKey, extra);
        }
        catch (MalformedURLException e)
        {
            Logger.Error(this, "Impossible: " + e);
            throw new InvalidOperationException(e.Message, e);
        }
    }

    private NodeCHK GetNodeKey(int x, bool copy)
    {
        int xr = x * NodeCHK.KEY_LENGTH;
        byte[] routingKey = routingKeys.AsSpan(xr, NodeCHK.KEY_LENGTH).ToArray();
        byte[] extra;
        if (commonExtraBytes != null) extra = commonExtraBytes;
        else
        {
            int xe = x * EXTRA_BYTES_LENGTH;
            extra = extraBytesForKeys.AsSpan(xe, EXTRA_BYTES_LENGTH).ToArray();
        }
        byte cryptoAlgorithm = ClientCHK.GetCryptoAlgorithmFromExtra(extra);
        return new NodeCHK(routingKey, cryptoAlgorithm);
    }

    public void ReadKeys(IDataInput dis, bool check)
    {
        int count = check ? checkBlocks : dataBlocks;
        int offset = check ? dataBlocks : 0;
        int rkOffset = offset * NodeCHK.KEY_LENGTH;
        if (commonDecryptKey != null)
        {
            for (int i = 0; i < count; i++)
            {
                dis.ReadFully(routingKeys, rkOffset, NodeCHK.KEY_LENGTH);
                rkOffset += NodeCHK.KEY_LENGTH;
            }
        }
        else
        {
            int extraOffset = offset * EXTRA_BYTES_LENGTH;
            for (int i = 0; i < count; i++)
            {
                var key = new ClientCHK(dis);
                Array.Copy(key.GetRoutingKey(), 0, routingKeys, rkOffset, NodeCHK.KEY_LENGTH);
                Array.Copy(key.GetCryptoKey(), 0, decryptKeys!, rkOffset, NodeCHK.KEY_LENGTH);
                rkOffset += NodeCHK.KEY_LENGTH;
                Array.Copy(key.GetExtra(), 0, extraBytesForKeys!, extraOffset, EXTRA_BYTES_LENGTH);
                extraOffset += EXTRA_BYTES_LENGTH;
            }
        }
    }

    public void WriteKeys(IDataOutput dos, bool check)
    {
        int count = check ? checkBlocks : dataBlocks;
        int offset = check ? dataBlocks : 0;
        int rkOffset = offset * NodeCHK.KEY_LENGTH;
        if (commonDecryptKey != null)
        {
            for (int i = 0; i < count; i++)
            {
                dos.Write(routingKeys, rkOffset, NodeCHK.KEY_LENGTH);
                rkOffset += NodeCHK.KEY_LENGTH;
            }
        }
        else
        {
            int extraOffset = offset * EXTRA_BYTES_LENGTH;
            for (int i = 0; i < count; i++)
            {
                dos.Write(extraBytesForKeys!, extraOffset, EXTRA_BYTES_LENGTH);
                extraOffset += EXTRA_BYTES_LENGTH;
                dos.Write(routingKeys, rkOffset, NodeCHK.KEY_LENGTH);
                dos.Write(decryptKeys!, rkOffset, NodeCHK.KEY_LENGTH);
                rkOffset += NodeCHK.KEY_LENGTH;
            }
        }
    }

    public static int StoredKeysLength(int dataBlocks, int checkBlocks, bool commonDecryptKey)
    {
        int blocks = dataBlocks + checkBlocks;
        return commonDecryptKey ? blocks * NodeCHK.KEY_LENGTH : blocks * (EXTRA_BYTES_LENGTH + NodeCHK.KEY_LENGTH * 2);
    }

    public int GetDataBlocks() => dataBlocks;

    public int GetCheckBlocks() => checkBlocks;

    public void SetKey(int i, ClientCHK key)
    {
        Array.Copy(key.GetRoutingKey(), 0, routingKeys, i * NodeCHK.KEY_LENGTH, NodeCHK.KEY_LENGTH);
        if (decryptKeys != null)
            Array.Copy(key.GetCryptoKey(), 0, decryptKeys, i * ClientCHK.CRYPTO_KEY_LENGTH, ClientCHK.CRYPTO_KEY_LENGTH);
        if (extraBytesForKeys != null)
            Array.Copy(key.GetExtra(), 0, extraBytesForKeys, i * EXTRA_BYTES_LENGTH, EXTRA_BYTES_LENGTH);
    }

    public NodeCHK[] ListNodeKeys(bool[]? foundKeys, bool copy)
    {
        var list = new List<NodeCHK>();
        for (int i = 0; i < dataBlocks + checkBlocks; i++)
        {
            NodeCHK? k = GetNodeKey(i, foundKeys, copy);
            if (k != null) list.Add(k);
        }
        return list.ToArray();
    }

    /// <summary>Shallow clone, like Java's Object.clone() (arrays are shared).</summary>
    public SplitFileSegmentKeys Clone() => (SplitFileSegmentKeys)MemberwiseClone();

    object ICloneable.Clone() => Clone();

    public override int GetHashCode()
    {
        const int prime = 31;
        int result = 1;
        unchecked
        {
            result = prime * result + checkBlocks;
            result = prime * result + Java.ArraysHashCode(commonDecryptKey);
            result = prime * result + Java.ArraysHashCode(commonExtraBytes);
            result = prime * result + dataBlocks;
            result = prime * result + Java.ArraysHashCode(decryptKeys);
            result = prime * result + Java.ArraysHashCode(extraBytesForKeys);
            result = prime * result + Java.ArraysHashCode(routingKeys);
        }
        return result;
    }

    public override bool Equals(object? obj)
    {
        if (ReferenceEquals(this, obj)) return true;
        if (obj == null || obj.GetType() != GetType()) return false;
        var other = (SplitFileSegmentKeys)obj;
        return checkBlocks == other.checkBlocks && dataBlocks == other.dataBlocks
            && ArrEq(commonDecryptKey, other.commonDecryptKey) && ArrEq(commonExtraBytes, other.commonExtraBytes)
            && ArrEq(decryptKeys, other.decryptKeys) && ArrEq(extraBytesForKeys, other.extraBytesForKeys)
            && ArrEq(routingKeys, other.routingKeys);
    }

    private static bool ArrEq(byte[]? a, byte[]? b) => a == null ? b == null : b != null && a.AsSpan().SequenceEqual(b);

    public int TotalKeys() => checkBlocks + dataBlocks;
}
