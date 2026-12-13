using Freenet.Support;
using Buffer = Freenet.Support.Buffer;

namespace Freenet.IO.Xfer;

public class AbortedException : Exception
{
    public AbortedException(string msg) : base(msg) { }
}

public class WaitedTooLongException : Exception
{
}

/// <summary>A block (e.g. a 32KiB CHK) received in packets, possibly out of order, with listeners for each packet.</summary>
public class PartiallyReceivedBlock
{
    private static volatile bool logMINOR;
    private static volatile bool logDEBUG;

    static PartiallyReceivedBlock()
    {
        Logger.RegisterLogThresholdCallback(new LogThresholdCallback(() =>
        {
            logMINOR = Logger.ShouldLog(LogLevel.MINOR, typeof(PartiallyReceivedBlock));
            logDEBUG = Logger.ShouldLog(LogLevel.DEBUG, typeof(PartiallyReceivedBlock));
        }));
    }

    internal readonly byte[] _data;
    internal readonly bool[] _received;
    internal int _receivedCount;
    public readonly int _packets, _packetSize;
    internal bool _aborted;
    internal bool _abortedLocally;
    internal int _abortReason;
    internal string? _abortDescription;
    internal readonly List<IPacketReceivedListener> _packetReceivedListeners = [];

    /// <summary>A complete block.</summary>
    public PartiallyReceivedBlock(int packets, int packetSize, byte[] data)
    {
        if (data.Length != packets * packetSize)
            throw new InvalidOperationException("Length of data (" + data.Length + ") doesn't match packet number and size");
        _data = data;
        _received = new bool[packets];
        Array.Fill(_received, true);
        _receivedCount = packets;
        _packets = packets;
        _packetSize = packetSize;
    }

    public PartiallyReceivedBlock(int packets, int packetSize)
    {
        _data = new byte[packets * packetSize];
        _received = new bool[packets];
        _packets = packets;
        _packetSize = packetSize;
    }

    /// <summary>Adds a listener; returns the packets already received.</summary>
    public LinkedList<int> AddListener(IPacketReceivedListener listener)
    {
        lock (this)
        {
            if (_aborted) throw new AbortedException("Adding listener to aborted PRB");
            _packetReceivedListeners.Add(listener);
            var ret = new LinkedList<int>();
            for (int x = 0; x < _packets; x++)
                if (_received[x]) ret.AddLast(x);
            return ret;
        }
    }

    public bool IsReceived(int packetNo)
    {
        lock (this)
        {
            if (_aborted) throw new AbortedException("PRB is aborted");
            return _received[packetNo];
        }
    }

    public int GetNumPackets()
    {
        lock (this)
        {
            if (_aborted) throw new AbortedException("PRB is aborted");
            return _packets;
        }
    }

    public int GetPacketSize()
    {
        lock (this)
        {
            if (_aborted) throw new AbortedException("PRB is aborted");
            return _packetSize;
        }
    }

    public void AddPacket(int position, Buffer packet)
    {
        IPacketReceivedListener[] prls;
        lock (this)
        {
            if (_aborted) throw new AbortedException("PRB is aborted");
            if (packet.GetLength() != _packetSize)
                throw new InvalidOperationException("New packet size " + packet.GetLength() + " but expecting packet of size " + _packetSize);
            if (_received[position]) return;
            _receivedCount++;
            packet.CopyTo(_data, position * _packetSize);
            _received[position] = true;
            prls = _packetReceivedListeners.ToArray();
        }
        foreach (IPacketReceivedListener prl in prls) prl.PacketReceived(position);
    }

    public bool AllReceivedAndNotAborted()
    {
        lock (this) return _receivedCount == _packets && !_aborted;
    }

    public bool AllReceived()
    {
        lock (this)
        {
            if (_receivedCount == _packets)
            {
                if (logDEBUG) Logger.Debug(this, "Received " + _receivedCount + " of " + _packets + " on " + this);
                return true;
            }
            if (_aborted)
                throw new AbortedException("PRB is aborted: " + _abortReason + " : " + _abortDescription + " received " + _receivedCount + " of " + _packets + " on " + this);
            return false;
        }
    }

    public byte[] GetBlock()
    {
        lock (this)
        {
            if (AllReceived()) return _data;
            throw new InvalidOperationException("Tried to get block before all packets received");
        }
    }

    public Buffer GetPacket(int x)
    {
        lock (this)
        {
            if (_aborted) throw new AbortedException("PRB is aborted");
            if (!_received[x]) throw new InvalidOperationException("that packet is not received");
            return new Buffer(_data, x * _packetSize, _packetSize);
        }
    }

    public void RemoveListener(IPacketReceivedListener listener)
    {
        lock (this) _packetReceivedListeners.Remove(listener);
    }

    /// <summary>Aborts the transfer. Returns the data if it has all been received already, otherwise null.</summary>
    public byte[]? Abort(int reason, string description, bool cancelledLocally)
    {
        IPacketReceivedListener[] listeners;
        lock (this)
        {
            if (_aborted)
            {
                if (logMINOR) Logger.Minor(this, "Already aborted " + this + " : reason=" + _abortReason + " description=" + _abortDescription);
                return null;
            }
            if (_receivedCount == _packets)
            {
                if (logMINOR) Logger.Minor(this, "Already received");
                return _data;
            }
            Logger.Normal(this, "Aborting PRB: " + reason + " : " + description + " on " + this, new Exception("debug"));
            _aborted = true;
            _abortedLocally = cancelledLocally;
            _abortReason = reason;
            _abortDescription = description;
            listeners = _packetReceivedListeners.ToArray();
            _packetReceivedListeners.Clear();
        }
        foreach (IPacketReceivedListener prl in listeners) prl.ReceiveAborted(reason, description);
        return null;
    }

    public bool IsAborted()
    {
        lock (this) return _aborted;
    }

    public int GetAbortReason()
    {
        lock (this) return _abortReason;
    }

    public string? GetAbortDescription()
    {
        lock (this) return _abortDescription;
    }

    public interface IPacketReceivedListener
    {
        void PacketReceived(int packetNo);

        void ReceiveAborted(int reason, string description);
    }

    public bool AbortedLocally() => _abortedLocally;
}
