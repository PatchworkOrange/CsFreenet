using Freenet.Keys;
using Freenet.Node;
using Freenet.Client;
using Freenet.Client.Events;
using Freenet.Support.Api;
using Freenet.Support.IO;
using Freenet.Support.Mathematics;
using Freenet.Support.Transport.IP;
using Freenet.Store;
using Freenet.Crypt;
using Freenet.Client.Async;
using Freenet.IO;
using Freenet.IO.Comm;
using Freenet.IO.Xfer;
using Freenet.Config;
using Freenet.L10n;
using Freenet.Node.UserAlerts;
using Freenet.Node.Stats;
using Freenet.Node.Probe;
using Freenet.Client.Filter;
using Freenet.Store.Caching;
using Freenet.Pluginmanager;
using Freenet.Node.Diagnostics;
using Freenet.Node.Diagnostics.Threads;
using Freenet.Clients.Http;
using Freenet.Clients.Fcp;
using Freenet.Node.Updater;
using Freenet.Clients.Http.Bookmark;
using Freenet.Clients.Http.Wizardsteps;
using Freenet.Support.Compress;
using Freenet.Crypt.Ciphers;
using Freenet.Store.SaltedHash;
using Freenet.Clients.Http.Complexhtmlnodes;
using Freenet.Support.Transport.IP;
using Freenet.Store.Caching;
using Freenet.Clients.Http.Updateableelements;
using Freenet.Clients.Http.Ajaxpush;
using Freenet.Clients.Http.Geoip;
using Freenet.Clients.Http.Utils;
using static Freenet.Compat.TimeUnit;
using System.Text;
using Freenet.Compat;
using Freenet.Support.IO;
using Freenet.L10n;
using Freenet.Support;

namespace Freenet.Node;

/* This code is part of Freenet. It is distributed under the GNU General
 * Public License, version 2 (or at your option any later version). See
 * http://www.gnu.org/ for further details of the GPL. */
/**
 * A class to estimate the node's average uptime. Every 5 minutes (with a fixed offset), we write
 * an integer (the number of minutes since the epoch) to the end of a file. We rotate it when it
 * gets huge. We read it to figure out how many of the 5 minute slots in the last X period are occupied.
 *
 * @author toad
 */
public partial class UptimeEstimator : IRunnable {

	/**
	 * Five minutes in milliseconds.
	 */
	internal static readonly long PERIOD = ((long)(5) * 60000);

	internal ITicker ticker;

	/** For each 5 minute slot in the last 48 hours, were we online? */
	private bool[] wasOnline = new bool[48*12]; //48 hours * 12 5-minute slots/hour
	/** Whether the node was online for each 5 minute slot in the last week, */
	private bool[] wasOnlineWeek = new bool[7*24*12]; //7 days/week * 24 hours/day * 12 5-minute slots/hour

	/** Which slot are we up to? We rotate around the array. Slots before us are before us,
	 * slots after us are also before us (it wraps around). */
	private int slot;

	/** The file we are writing to */
	private FileInfo logFile;

	/** The previous file. We have read this. When logFile reaches 48 hours, we dump the prevFile,
	 * move the logFile over it, and write to a new logFile.
	 */
	private FileInfo prevFile;

	/** We write to disk every 5 minutes. The offset is derived from the node's identity. */
	private long timeOffset;

	public UptimeEstimator(ProgramDirectory runDir, ITicker ticker, byte[] bs) {
		this.ticker = ticker;
		logFile = runDir.File("uptime.dat");
		prevFile = runDir.File("uptime.old.dat");
		timeOffset = (int)
			((((double)(Math.Abs(Fields.HashCode(bs, bs.Length / 2, bs.Length - bs.Length / 2)))) /  int.MaxValue)
			* PERIOD);
	}

	public virtual void Start() {
		long now = Java.CurrentTimeMillis();
		int fiveMinutesSinceEpoch = (int)(now / PERIOD);
		int @base = fiveMinutesSinceEpoch - wasOnlineWeek.Length;
		// Read both files.
		ReadData(prevFile, @base);
		ReadData(logFile, @base);
		Schedule(Java.CurrentTimeMillis());
		Console.WriteLine("Created uptime estimator, time offset is "+timeOffset+" uptime at startup is "+new DecimalFormat("0.00").Format(GetUptime()));
	}

	private void ReadData(FileInfo file, int @base) {
		Stream fis = null;
		try {
			fis = JavaIO.OpenRead(file);
			DataInputStream dis = new DataInputStream(fis);
			try {
				while(true) {
					int offset = dis.ReadInt();
					if(offset < @base) continue;
					int slotNo = offset - @base;
					if(slotNo == wasOnlineWeek.Length)
						break; // Reached the end, restarted within the same timeslot.
					if(slotNo > wasOnlineWeek.Length || slotNo < 0) {
						Logger.Error(this, "Corrupt data read from uptime file "+file+": 5-minutes-from-epoch is now "+(@base+wasOnlineWeek.Length)+" but read "+slotNo);
						break;
					}
					wasOnline[slotNo % wasOnline.Length] = wasOnlineWeek[slotNo] = true;
				}
			} catch (EOFException e) {
				// Finished
			} finally {
				Closer.Close(dis);
			}
		} catch (IOException e) {
			Logger.Error(this, "Unable to read old uptime file: "+file+" - we will assume we weren't online during that period");
		} finally {
			Closer.Close(fis);
		}
	}

	public virtual void Run() {
		lock (this) {
			wasOnlineWeek[slot] = true;
			wasOnline[slot % wasOnline.Length] = true;
			slot = (slot + 1) % wasOnlineWeek.Length;
		}
		long now = Java.CurrentTimeMillis();
		if(logFile.Length > wasOnlineWeek.Length*4L) {
			prevFile.JDelete();
			logFile.RenameTo(prevFile);
		}
		Stream fos = null;
		DataOutputStream dos = null;
		int fiveMinutesSinceEpoch = (int)(now / PERIOD);
		try {
			fos = JavaIO.OpenWrite(logFile, true);
			dos = new DataOutputStream(fos);
			dos.WriteInt(fiveMinutesSinceEpoch);
		} catch (FileNotFoundException e) {
			Logger.Error(this, "Unable to create or access "+logFile+" : "+e, e);
		} catch (IOException e) {
			Logger.Error(this, "Unable to write to uptime estimator log file: "+logFile);
		} finally {
			Closer.Close(dos);
			Closer.Close(fos);
			// Schedule next time
			Schedule(now);
		}
	}

	private void Schedule(long now) {
		long nextTime = (((now / PERIOD)) * (PERIOD)) + timeOffset;
		if(nextTime < now) nextTime += PERIOD;
		ticker.QueueTimedJob(this, nextTime - Java.CurrentTimeMillis());
	}

	/**
	 * Get the node's uptime fraction over the selected uptime array.
	 * @return fraction between 0.0 and 1.0.
	 */
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] private double GetUptime(bool[] uptime) {
		int upCount = 0;
		foreach (bool sample in uptime) if(sample) upCount++;
		return ((double) upCount) / ((double) uptime.Length);
	}

	/**
	 * Get the node's uptime fraction over the past 48 hours.
	 * @return fraction between 0.0 and 1.0.
	 */
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual double GetUptime() {
		return GetUptime(wasOnline);
	}

	/**
	 * Get the node's uptime fraction over the past 168 hours.
	 * @return fraction between 0.0 and 1.0.
	 */
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual double GetUptimeWeek() {
		return GetUptime(wasOnlineWeek);
	}
}
