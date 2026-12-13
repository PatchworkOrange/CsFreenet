using Freenet.Compat;
using Freenet.Support;

namespace Freenet.IO.Xfer;

/// <summary>A TCP-like congestion window for a peer: AIMD with slow start.</summary>
public class PacketThrottle
{
    private static volatile bool logMINOR;

    static PacketThrottle()
    {
        Logger.RegisterLogThresholdCallback(new LogThresholdCallback(() => logMINOR = Logger.ShouldLog(LogLevel.MINOR, typeof(PacketThrottle))));
    }

    protected const double PACKET_DROP_DECREASE_MULTIPLE = 0.875;
    protected const double PACKET_TRANSMIT_INCREMENT = (4 * (1 - (PACKET_DROP_DECREASE_MULTIPLE * PACKET_DROP_DECREASE_MULTIPLE))) / 3;
    protected const double SLOW_START_DIVISOR = 3.0;
    protected const long MAX_DELAY = 1000;
    protected const long MIN_DELAY = 1;
    public const long DEFAULT_DELAY = 200;

    private long _roundTripTime = 500, _totalPackets, _droppedPackets;
    private float _windowSize = 2;
    private readonly int PACKET_SIZE;
    private bool slowStart = true;

    public PacketThrottle(int packetSize)
    {
        PACKET_SIZE = packetSize;
    }

    public void SetRoundTripTime(long rtt)
    {
        lock (this)
        {
            _roundTripTime = Math.Max(rtt, 10);
            if (logMINOR) Logger.Minor(this, "Set round trip time to " + rtt + " on " + this);
        }
    }

    public void NotifyOfPacketsLost(int numPackets)
    {
        lock (this)
        {
            if (numPackets <= 0) throw new ArgumentException("Reported loss is zero or negative");
            _droppedPackets += numPackets;
            _totalPackets += numPackets;
            _windowSize *= (float)Math.Pow(PACKET_DROP_DECREASE_MULTIPLE, numPackets);
            if (_windowSize < 1.0F) _windowSize = 1.0F;
            slowStart = false;
            if (logMINOR) Logger.Minor(this, "notifyOfPacketsLost(): " + this);
        }
    }

    public void NotifyOfPacketAcknowledged(double maxWindowSize)
    {
        lock (this)
        {
            _totalPackets++;
            // If we didn't use the whole window, shrink the window a bit.
            int windowSize = (int)GetWindowSize();
            if (slowStart)
            {
                if (logMINOR) Logger.Minor(this, "Still in slow start");
                _windowSize += (float)(_windowSize / SLOW_START_DIVISOR);
                // Avoid craziness if the window size is very small.
                if (_windowSize > maxWindowSize) slowStart = false;
                if (_windowSize < 1.0F) _windowSize = 1.0F;
            }
            else
            {
                _windowSize += (float)(PACKET_TRANSMIT_INCREMENT / _windowSize);
            }
            if (_windowSize > maxWindowSize) _windowSize = (float)maxWindowSize;
            if (_windowSize > windowSize + 1) Monitor.PulseAll(this);
            if (logMINOR) Logger.Minor(this, "notifyOfPacketAcked(): " + this);
        }
    }

    public long GetDelay()
    {
        lock (this) return Math.Max(MIN_DELAY, (long)(_roundTripTime / _windowSize));
    }

    public override string ToString()
    {
        lock (this)
        {
            return Java.DoubleToString(GetBandwidth()) + " k/sec, (w: " + Java.FloatToString(_windowSize) + ", r:" + _roundTripTime + ", d:"
                + Java.FloatToString((float)_droppedPackets / _totalPackets) + ") total=" + _totalPackets + " : " + Atomic.ObjectToString(this);
        }
    }

    public long GetRoundTripTime()
    {
        lock (this) return _roundTripTime;
    }

    public double GetWindowSize()
    {
        lock (this) return Math.Max(1.0, _windowSize);
    }

    public double GetBandwidth()
    {
        lock (this) return PACKET_SIZE * 1000.0 / GetDelay();
    }

    public void MaybeDisconnected()
    {
        lock (this) Monitor.PulseAll(this);
    }
}
