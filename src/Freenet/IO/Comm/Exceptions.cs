using Freenet.Support;

namespace Freenet.IO.Comm;

public class IncomingPacketFilterException : LightweightException
{
    public IncomingPacketFilterException(string message) : base(message) { }

    public IncomingPacketFilterException() { }
}
