using Freenet.Keys;

namespace Freenet.Node;

/// <summary>A low-level (single block) insert failed.</summary>
public class LowLevelPutException : Exception
{
    public const int INTERNAL_ERROR = 1;
    public const int ROUTE_NOT_FOUND = 2;
    public const int REJECTED_OVERLOAD = 3;
    public const int ROUTE_REALLY_NOT_FOUND = 4;
    public const int COLLISION = 5;

    public readonly int code;
    private IKeyBlock? collidedBlock;

    internal static string GetMessage(int reason) => reason switch
    {
        INTERNAL_ERROR => "Internal error - probably a bug",
        ROUTE_NOT_FOUND => "Could not store the data on enough nodes",
        REJECTED_OVERLOAD => "A node downstream either timed out or was overloaded (retry)",
        ROUTE_REALLY_NOT_FOUND => "The insert could not get off the node at all",
        COLLISION => "The insert collided with different data of the same key already on the network",
        _ => "Unknown error code: " + reason,
    };

    public LowLevelPutException(int code, string message, Exception? t) : base(message, t)
    {
        this.code = code;
    }

    public LowLevelPutException(int reason) : base(GetMessage(reason))
    {
        code = reason;
    }

    public LowLevelPutException(IKeyBlock collided) : base(GetMessage(COLLISION))
    {
        code = COLLISION;
        collidedBlock = collided;
    }

    public void SetCollidedBlock(IKeyBlock block)
    {
        lock (this) collidedBlock = block;
    }

    public IKeyBlock? GetCollidedBlock()
    {
        lock (this) return collidedBlock;
    }
}
