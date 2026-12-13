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

public partial class Persister : IRunnable {
        private static bool logMINOR => Logger.ShouldLog(LogLevel.MINOR, typeof(Persister));


        internal static readonly long PERIOD = ((long)(15) * 60000);

	internal Persister(IPersistable t, FileInfo persistTemp, FileInfo persistTarget, ITicker ps) {
		this.persistable = t;
		this.persistTemp = persistTemp;
		this.persistTarget = persistTarget;
		this.ps = ps;
	}
	
	// Subclass must set the others later
	protected internal Persister(IPersistable t, ITicker ps) {
		this.persistable = t;
		this.ps = ps;
	}
	
	internal IPersistable persistable;
	private readonly ITicker ps;
	internal FileInfo persistTemp;
	internal FileInfo persistTarget;
	private bool started;
	
	internal virtual void Interrupt() {
		lock (this) {
			Monitor.PulseAll(this);
		}
	}

	public virtual void Run() {
		try {
			PersistThrottle();
		} catch (Exception t) {
			Logger.Error(this, "Caught in ThrottlePersister: "+t, t);
			Console.Error.WriteLine("Caught in ThrottlePersister: "+t);
			t.PrintStackTrace();
			Console.Error.WriteLine("Will restart ThrottlePersister...");
		}
		ps.QueueTimedJob(this, PERIOD);
	}
	
	private void PersistThrottle() {
		if (logMINOR) {
			Logger.Minor(this, "Trying to persist throttles...");
		}
		SimpleFieldSet fs = persistable.PersistThrottlesToFieldSet();
		Stream fos = null;
		try {
			fos = JavaIO.OpenWrite(persistTemp);
			fs.WriteToBigBuffer(fos);
			fos.Close();
			FileUtil.MoveTo(persistTemp, persistTarget);
		} catch (FileNotFoundException e) {
			Logger.Error(this, "Could not store throttle data to disk: " + e, e);
		} catch (IOException e) {
			persistTemp.JDelete();
		} finally {
			Closer.Close(fos);
		}
	}

	public virtual SimpleFieldSet Read() {
		SimpleFieldSet throttleFS = null;
		try {
			throttleFS = SimpleFieldSet.ReadFrom(persistTarget, false, true);
		} catch (IOException e) {
			try {
				throttleFS = SimpleFieldSet.ReadFrom(persistTemp, false, true);
			} catch (FileNotFoundException e1) {
				// Ignore
			} catch (IOException e1) {
				if(persistTarget.Length > 0 || persistTemp.Length > 0)
					Logger.Error(this, "Could not read "+persistTarget+" ("+e+") and could not read "+persistTemp+" either ("+e1+ ')');
			}
		}
		return throttleFS;
	}

	public virtual void Start() {
		lock (this) {
			if(started) {
				Logger.Error(this, "Already started: "+this, new Exception("debug"));
				return;
			}
			started = true;
		}
		SemiOrderedShutdownHook.Get().AddEarlyJob(new Thread_Anon1(this));
		Run();
	}


	public partial class Thread_Anon1 : JavaThread {
	internal Persister outer;

		internal Thread_Anon1(Persister outer) : base() { this.outer = outer; }

			
			public override void Run() {
				Console.WriteLine("Writing "+outer.persistTarget+" on shutdown");
				outer.PersistThrottle();
			}
			
		
	}
	public SimpleFieldSet JRead() => Read();
}
