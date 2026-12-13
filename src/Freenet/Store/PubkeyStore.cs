using Freenet.Crypt;

namespace Freenet.Store;

/// <summary>Looks up and caches public keys by the SHA-256 of their bytes.</summary>
public interface IGetPubkey
{
    /// <summary>The cached key with that hash, or null.</summary>
    DSAPublicKey? GetKey(byte[] hash, bool canReadClientCache, bool forULPR, BlockMetadata? meta);

    void CacheKey(byte[] hash, DSAPublicKey key, bool deep, bool canWriteClientCache, bool canWriteDatastore, bool forULPR, bool writeLocalToDatastore);
}

/// <summary>Metadata about a block read from the store.</summary>
public sealed class BlockMetadata
{
    private bool oldBlock;

    public void Reset() => oldBlock = false;

    /// <summary>The block was added before build 1224 (or otherwise should not be cached).</summary>
    public bool IsOldBlock() => oldBlock;

    public void SetOldBlock() => oldBlock = true;
}
