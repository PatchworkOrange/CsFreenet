using Freenet.Keys;
using Freenet.Support.Api;
using Freenet.Support.IO;

namespace Freenet.Client;

/// <summary>Data to insert, with its client metadata and desired URI.</summary>
public class InsertBlock
{
    private IRandomAccessBucket? data;
    private bool isFreed;
    public FreenetURI? desiredURI;
    public ClientMetadata? clientMetadata;

    public InsertBlock(IRandomAccessBucket data, ClientMetadata? metadata, FreenetURI? desiredURI)
    {
        this.data = data ?? throw new NullReferenceException();
        isFreed = false;
        clientMetadata = metadata ?? new ClientMetadata();
        this.desiredURI = desiredURI;
    }

    public IRandomAccessBucket? GetData() => isFreed ? null : data;

    public void Free()
    {
        IRandomAccessBucket? d;
        lock (this)
        {
            if (isFreed) return;
            isFreed = true;
            d = data;
            if (d == null) return;
        }
        d.Free();
    }

    /// <summary>Null out the data; call when the data becomes somebody else's problem.</summary>
    public void NullData() => data = null;

    /// <summary>Null out the URI; call when the URI becomes somebody else's problem.</summary>
    public void NullURI() => desiredURI = null;

    public void NullMetadata() => clientMetadata = null;
}

/// <summary>Class to contain the result of a key fetch.</summary>
public class FetchResult
{
    /// <summary>The ClientMetadata, i.e. MIME type. Must not be null.</summary>
    internal readonly ClientMetadata metadata;
    /// <summary>The data.</summary>
    internal readonly IBucket data;

    public FetchResult(ClientMetadata dm, IBucket fetched)
    {
        metadata = dm ?? throw new ArgumentException();
        System.Diagnostics.Debug.Assert(fetched != null);
        data = fetched;
    }

    /// <summary>Create a FetchResult with a new Bucket of data, but everything else the same as the old one.</summary>
    public FetchResult(FetchResult fr, IBucket output)
    {
        data = output;
        metadata = fr.metadata;
    }

    /// <summary>Get the MIME type of the fetched data. If unknown, returns application/octet-stream.</summary>
    public string GetMimeType() => metadata.GetMIMEType();

    public ClientMetadata GetMetadata() => metadata;

    /// <summary>The size of the data fetched, in bytes.</summary>
    public long Size() => data.Size();

    /// <summary>Get the result as a simple byte array.</summary>
    /// <exception cref="IOException">If it was not possible to read the data.</exception>
    public byte[] AsByteArray() => BucketTools.ToByteArray(data);

    /// <summary>Get the result as a Bucket. The caller must free it.</summary>
    public IBucket AsBucket() => data;
}
