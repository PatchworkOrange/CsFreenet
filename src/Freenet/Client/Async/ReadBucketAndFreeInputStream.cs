using Freenet.Compat;
using Freenet.Support.Api;

namespace Freenet.Client.Async;

/// <summary>Reads a bucket and frees it when closed.</summary>
public class ReadBucketAndFreeInputStream : FilterInputStream
{
    private readonly IBucket data;

    public static Stream Create(IBucket data) => new ReadBucketAndFreeInputStream(data.GetInputStream(), data);

    private ReadBucketAndFreeInputStream(Stream @in, IBucket data) : base(@in)
    {
        this.data = data;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            @in.Dispose();
            data.Free();
        }
        base.Dispose(disposing);
    }
}
