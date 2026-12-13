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
public partial class RequestStarterGroup {
	private static bool logMINOR => Logger.ShouldLog(LogLevel.MINOR, typeof(RequestStarterGroup));

	private static readonly bool __staticInit1 = StaticInit1();

	private static bool StaticInit1() {
		Logger.RegisterLogThresholdCallback(new LogThresholdCallback_Anon1());
		return true;

	}

	private readonly ThrottleWindowManager throttleWindowBulk;
	private readonly ThrottleWindowManager throttleWindowRT;
	// These are for diagnostic purposes
	private readonly ThrottleWindowManager throttleWindowCHK;
	private readonly ThrottleWindowManager throttleWindowSSK;
	private readonly ThrottleWindowManager throttleWindowInsert;
	private readonly ThrottleWindowManager throttleWindowRequest;
	internal MyRequestThrottle chkRequestThrottleBulk;
	internal RequestStarter chkRequestStarterBulk;
	internal MyRequestThrottle chkInsertThrottleBulk;
	internal RequestStarter chkInsertStarterBulk;
	internal MyRequestThrottle sskRequestThrottleBulk;
	internal RequestStarter sskRequestStarterBulk;
	internal MyRequestThrottle sskInsertThrottleBulk;
	internal RequestStarter sskInsertStarterBulk;
	
	internal MyRequestThrottle chkRequestThrottleRT;
	internal RequestStarter chkRequestStarterRT;
	internal MyRequestThrottle chkInsertThrottleRT;
	internal RequestStarter chkInsertStarterRT;
	internal MyRequestThrottle sskRequestThrottleRT;
	internal RequestStarter sskRequestStarterRT;
	internal MyRequestThrottle sskInsertThrottleRT;
	internal RequestStarter sskInsertStarterRT;

	public readonly ClientRequestScheduler chkFetchSchedulerBulk;
	public readonly ClientRequestScheduler chkPutSchedulerBulk;
	public readonly ClientRequestScheduler sskFetchSchedulerBulk;
	public readonly ClientRequestScheduler sskPutSchedulerBulk;
	public readonly ClientRequestScheduler chkFetchSchedulerRT;
	public readonly ClientRequestScheduler chkPutSchedulerRT;
	public readonly ClientRequestScheduler sskFetchSchedulerRT;
	public readonly ClientRequestScheduler sskPutSchedulerRT;

	private readonly NodeStats stats;
	internal RequestStarterGroup(Freenet.Node.Node node, NodeClientCore core, int portNumber, RandomSource random, Freenet.Config.Config config, SimpleFieldSet fs, ClientContext ctx) {
		SubConfig schedulerConfig = config.CreateSubConfig("node.scheduler");
		this.stats = core.GetNodeStats();
		
		throttleWindowBulk = new ThrottleWindowManager(2.0, fs == null ? null : fs.Subset("ThrottleWindow"), node);
		throttleWindowRT = new ThrottleWindowManager(2.0, fs == null ? null : fs.Subset("ThrottleWindowRT"), node);
		
		throttleWindowCHK = new ThrottleWindowManager(2.0, fs == null ? null : fs.Subset("ThrottleWindowCHK"), node);
		throttleWindowSSK = new ThrottleWindowManager(2.0, fs == null ? null : fs.Subset("ThrottleWindowSSK"), node);
		throttleWindowInsert = new ThrottleWindowManager(2.0, fs == null ? null : fs.Subset("ThrottleWindowInsert"), node);
		throttleWindowRequest = new ThrottleWindowManager(2.0, fs == null ? null : fs.Subset("ThrottleWindowRequest"), node);
		chkRequestThrottleBulk = new MyRequestThrottle(this, 5000, "CHK Request", fs == null ? null : fs.Subset("CHKRequestThrottle"), 32768, false);
		chkRequestThrottleRT = new MyRequestThrottle(this, 5000, "CHK Request (RT)", fs == null ? null : fs.Subset("CHKRequestThrottleRT"), 32768, true);
		chkRequestStarterBulk = new RequestStarter(core, chkRequestThrottleBulk, "CHK Request starter ("+portNumber+ ')', stats.localChkFetchBytesSentAverage, stats.localChkFetchBytesReceivedAverage, false, false, false);
		chkRequestStarterRT = new RequestStarter(core, chkRequestThrottleRT, "CHK Request starter ("+portNumber+ ')', stats.localChkFetchBytesSentAverage, stats.localChkFetchBytesReceivedAverage, false, false, true);
		chkFetchSchedulerBulk = new ClientRequestScheduler(false, false, false, random, chkRequestStarterBulk, node, core, "CHKrequester", ctx);
		chkFetchSchedulerRT = new ClientRequestScheduler(false, false, true, random, chkRequestStarterRT, node, core, "CHKrequester", ctx);
		chkRequestStarterBulk.SetScheduler(chkFetchSchedulerBulk);
		chkRequestStarterRT.SetScheduler(chkFetchSchedulerRT);
		
		RegisterSchedulerConfig(schedulerConfig, "CHKrequester", chkFetchSchedulerBulk, chkFetchSchedulerRT, false, false);
		
		//insertThrottle = new ChainedRequestThrottle(10000, 2.0F, requestThrottle);
		// FIXME reenable the above
		chkInsertThrottleBulk = new MyRequestThrottle(this, 20000, "CHK Insert", fs == null ? null : fs.Subset("CHKInsertThrottle"), 32768, false);
		chkInsertThrottleRT = new MyRequestThrottle(this, 20000, "CHK Insert (RT)", fs == null ? null : fs.Subset("CHKInsertThrottleRT"), 32768, true);
		chkInsertStarterBulk = new RequestStarter(core, chkInsertThrottleBulk, "CHK Insert starter ("+portNumber+ ')', stats.localChkInsertBytesSentAverage, stats.localChkInsertBytesReceivedAverage, true, false, false);
		chkInsertStarterRT = new RequestStarter(core, chkInsertThrottleRT, "CHK Insert starter ("+portNumber+ ')', stats.localChkInsertBytesSentAverage, stats.localChkInsertBytesReceivedAverage, true, false, true);
		chkPutSchedulerBulk = new ClientRequestScheduler(true, false, false, random, chkInsertStarterBulk, node, core, "CHKinserter", ctx);
		chkPutSchedulerRT = new ClientRequestScheduler(true, false, true, random, chkInsertStarterRT, node, core, "CHKinserter", ctx);
		chkInsertStarterBulk.SetScheduler(chkPutSchedulerBulk);
		chkInsertStarterRT.SetScheduler(chkPutSchedulerRT);
		
		RegisterSchedulerConfig(schedulerConfig, "CHKinserter", chkPutSchedulerBulk, chkPutSchedulerRT, false, true);
		
		sskRequestThrottleBulk = new MyRequestThrottle(this, 5000, "SSK Request", fs == null ? null : fs.Subset("SSKRequestThrottle"), 1024, false);
		sskRequestThrottleRT = new MyRequestThrottle(this, 5000, "SSK Request (RT)", fs == null ? null : fs.Subset("SSKRequestThrottleRT"), 1024, true);
		sskRequestStarterBulk = new RequestStarter(core, sskRequestThrottleBulk, "SSK Request starter ("+portNumber+ ')', stats.localSskFetchBytesSentAverage, stats.localSskFetchBytesReceivedAverage, false, true, false);
		sskRequestStarterRT = new RequestStarter(core, sskRequestThrottleRT, "SSK Request starter ("+portNumber+ ')', stats.localSskFetchBytesSentAverage, stats.localSskFetchBytesReceivedAverage, false, true, true);
		sskFetchSchedulerBulk = new ClientRequestScheduler(false, true, false, random, sskRequestStarterBulk, node, core, "SSKrequester", ctx);
		sskFetchSchedulerRT = new ClientRequestScheduler(false, true, true, random, sskRequestStarterRT, node, core, "SSKrequester", ctx);
		sskRequestStarterBulk.SetScheduler(sskFetchSchedulerBulk);
		sskRequestStarterRT.SetScheduler(sskFetchSchedulerRT);
		
		RegisterSchedulerConfig(schedulerConfig, "SSKrequester", sskFetchSchedulerBulk, sskFetchSchedulerRT, true, false);
		
		//insertThrottle = new ChainedRequestThrottle(10000, 2.0F, requestThrottle);
		// FIXME reenable the above
		sskInsertThrottleBulk = new MyRequestThrottle(this, 20000, "SSK Insert", fs == null ? null : fs.Subset("SSKInsertThrottle"), 1024, false);
		sskInsertThrottleRT = new MyRequestThrottle(this, 20000, "SSK Insert", fs == null ? null : fs.Subset("SSKInsertThrottleRT"), 1024, true);
		sskInsertStarterBulk = new RequestStarter(core, sskInsertThrottleBulk, "SSK Insert starter ("+portNumber+ ')', stats.localSskInsertBytesSentAverage, stats.localSskFetchBytesReceivedAverage, true, true, false);
		sskInsertStarterRT = new RequestStarter(core, sskInsertThrottleRT, "SSK Insert starter ("+portNumber+ ')', stats.localSskInsertBytesSentAverage, stats.localSskFetchBytesReceivedAverage, true, true, true);
		sskPutSchedulerBulk = new ClientRequestScheduler(true, true, false, random, sskInsertStarterBulk, node, core, "SSKinserter", ctx);
		sskPutSchedulerRT = new ClientRequestScheduler(true, true, true, random, sskInsertStarterRT, node, core, "SSKinserter", ctx);
		sskInsertStarterBulk.SetScheduler(sskPutSchedulerBulk);
		sskInsertStarterRT.SetScheduler(sskPutSchedulerRT);
		
		RegisterSchedulerConfig(schedulerConfig, "SSKinserter", sskPutSchedulerBulk, sskPutSchedulerRT, true, true);
		
		schedulerConfig.FinishedInitialization();
	}
	
	private void RegisterSchedulerConfig(SubConfig schedulerConfig,
			string name, ClientRequestScheduler csBulk,
			ClientRequestScheduler csRT, bool forSSKs, bool forInserts) {
		PrioritySchedulerCallback callback = new PrioritySchedulerCallback();
		schedulerConfig.Register(name+"_priority_policy", ClientRequestScheduler.PRIORITY_SOFT, name.GetHashCode(), true, false,
				"RequestStarterGroup.scheduler"+(forSSKs?"SSK" : "CHK")+(forInserts?"Inserts":"Requests"),
				"RequestStarterGroup.schedulerLong",
				callback);
		callback.Init(csRT, csBulk, schedulerConfig.GetString(name+"_priority_policy"));
	}

	public virtual void Start() {
		chkRequestStarterRT.Start();
		chkInsertStarterRT.Start();
		sskRequestStarterRT.Start();
		sskInsertStarterRT.Start();
		chkRequestStarterBulk.Start();
		chkInsertStarterBulk.Start();
		sskRequestStarterBulk.Start();
		sskInsertStarterBulk.Start();
	}
	
	public partial class MyRequestThrottle : IBaseRequestThrottle {
	internal RequestStarterGroup outer;

		internal readonly BootstrappingDecayingRunningAverage roundTripTime;
		/** Data size for purposes of getRate() */
		internal readonly int size;
		internal readonly bool realTime;

		public MyRequestThrottle(RequestStarterGroup outer, int rtt, string @string, SimpleFieldSet fs, int size, bool realTime) { this.outer = outer;
			roundTripTime = new BootstrappingDecayingRunningAverage(rtt, 10, ((long)(5) * 60000), 10, fs == null ? null : fs.Subset("RoundTripTime"));
			this.size = size;
			this.realTime = realTime;
		}

		[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual long GetDelay() {
			double rtt = roundTripTime.CurrentValue();
			double winSizeForMinPacketDelay = rtt / IBaseRequestThrottle.MIN_DELAY;
			double _simulatedWindowSize = GetThrottleWindow().CurrentValue(realTime);
			if (_simulatedWindowSize > winSizeForMinPacketDelay) {
				_simulatedWindowSize = winSizeForMinPacketDelay;
			}
			if (_simulatedWindowSize < 1.0) {
				_simulatedWindowSize = 1.0F;
			}
			// return (long) (_roundTripTime / _simulatedWindowSize);
			return Math.Max(IBaseRequestThrottle.MIN_DELAY, Math.Min((long) (rtt / _simulatedWindowSize), IBaseRequestThrottle.MAX_DELAY));
		}

		internal virtual ThrottleWindowManager GetThrottleWindow() {
			return outer.GetThrottleWindow(realTime);
		}

		[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] public virtual void SuccessfulCompletion(long rtt) {
			roundTripTime.Report(Math.Max(rtt, 10));
			if(logMINOR)
				Logger.Minor(this, "Reported successful completion: "+rtt+" on "+this+" avg "+roundTripTime.CurrentValue());
		}
		
		public override string ToString() {
			return "rtt: "+roundTripTime.CurrentValue()+" _s="+GetThrottleWindow().CurrentValue(realTime)+" RT="+realTime;
		}

		public virtual SimpleFieldSet ExportFieldSet() {
			SimpleFieldSet fs = new SimpleFieldSet(false);
			fs.JPut("RoundTripTime", roundTripTime.ExportFieldSet(false));
			return fs;
		}

		public virtual double GetRTT() {
			return roundTripTime.CurrentValue();
		}

		public virtual long GetRate() {
			return (long) ((1000.0 / GetDelay()) * size);
		}
	}

	public partial class PrioritySchedulerCallback : StringCallback, IEnumerableOptionCallback {
		internal ClientRequestScheduler csRT;
		internal ClientRequestScheduler csBulk;
		internal readonly string[] possibleValues = new string[]{ ClientRequestScheduler.PRIORITY_HARD, ClientRequestScheduler.PRIORITY_SOFT };
		
		public virtual void Init(ClientRequestScheduler csRT, ClientRequestScheduler csBulk, string config) {
			this.csRT = csRT;
			this.csBulk = csBulk;
			Set(config);
		}
		
		public override string Get(){
			if(csBulk != null)
				return csBulk.GetChoosenPriorityScheduler();
			else
				return ClientRequestScheduler.PRIORITY_SOFT;
		}
		
		public override void Set(string val) {
			string value;
			if(val == null || val.JEqualsIgnoreCase(Get())) return;
			if(val.JEqualsIgnoreCase(ClientRequestScheduler.PRIORITY_HARD)){
				value = ClientRequestScheduler.PRIORITY_HARD;
			}else if(val.JEqualsIgnoreCase(ClientRequestScheduler.PRIORITY_SOFT)){
				value = ClientRequestScheduler.PRIORITY_SOFT;
			}else{
				throw new InvalidConfigValueException("Invalid priority scheme");
			}
			csBulk.SetPriorityScheduler(value);
			csRT.SetPriorityScheduler(value);
		}
		
		public virtual string[] GetPossibleValues() {
			return possibleValues;
		}
		public string JGet() => Get();
}

	public virtual ThrottleWindowManager GetThrottleWindow(bool realTime) {
		if(realTime) return throttleWindowRT;
		else return throttleWindowBulk;
	}

	public virtual void RequestCompleted(bool isSSK, bool isInsert, Key key, bool realTime) {
		GetThrottleWindow(realTime).RequestCompleted();
		(isSSK ? throttleWindowSSK : throttleWindowCHK).RequestCompleted();
		(isInsert ? throttleWindowInsert : throttleWindowRequest).RequestCompleted();
		stats.ReportOutgoingRequestLocation(key.ToNormalizedDouble());
	}
	
	public virtual void RejectedOverload(bool isSSK, bool isInsert, bool realTime) {
		GetThrottleWindow(realTime).RejectedOverload();
		(isSSK ? throttleWindowSSK : throttleWindowCHK).RejectedOverload();
		(isInsert ? throttleWindowInsert : throttleWindowRequest).RejectedOverload();
	}
	
	/**
	 * Persist the throttle data to a SimpleFieldSet.
	 */
	internal virtual SimpleFieldSet PersistToFieldSet() {
		SimpleFieldSet fs = new SimpleFieldSet(false);
		fs.JPut("ThrottleWindow", throttleWindowBulk.ExportFieldSet(false));
		fs.JPut("ThrottleWindowRT", throttleWindowRT.ExportFieldSet(false));
		fs.JPut("ThrottleWindowCHK", throttleWindowCHK.ExportFieldSet(false));
		fs.JPut("ThrottleWindowSSK", throttleWindowCHK.ExportFieldSet(false));
		fs.JPut("CHKRequestThrottle", chkRequestThrottleBulk.ExportFieldSet());
		fs.JPut("SSKRequestThrottle", sskRequestThrottleBulk.ExportFieldSet());
		fs.JPut("CHKInsertThrottle", chkInsertThrottleBulk.ExportFieldSet());
		fs.JPut("SSKInsertThrottle", sskInsertThrottleBulk.ExportFieldSet());
		fs.JPut("CHKRequestThrottleRT", chkRequestThrottleRT.ExportFieldSet());
		fs.JPut("SSKRequestThrottleRT", sskRequestThrottleRT.ExportFieldSet());
		fs.JPut("CHKInsertThrottleRT", chkInsertThrottleRT.ExportFieldSet());
		fs.JPut("SSKInsertThrottleRT", sskInsertThrottleRT.ExportFieldSet());
		return fs;
	}
	
	public virtual double GetWindow(bool realTime) {
		return GetThrottleWindow(realTime).CurrentValue(realTime);
	}

	public virtual double GetRTT(bool isSSK, bool isInsert, bool realTime) {
		return GetThrottle(isSSK, isInsert, realTime).GetRTT();
	}

	public virtual double GetDelay(bool isSSK, bool isInsert, bool realTime) {
		return GetThrottle(isSSK, isInsert, realTime).GetDelay();
	}
	
	internal virtual MyRequestThrottle GetThrottle(bool isSSK, bool isInsert, bool realTime) {
		if(realTime) {
			if(isSSK) {
				if(isInsert) return sskInsertThrottleRT;
				else return sskRequestThrottleRT;
			} else {
				if(isInsert) return chkInsertThrottleRT;
				else return chkRequestThrottleRT;
			}
		} else {
			if(isSSK) {
				if(isInsert) return sskInsertThrottleBulk;
				else return sskRequestThrottleBulk;
			} else {
				if(isInsert) return chkInsertThrottleBulk;
				else return chkRequestThrottleBulk;
			}
		}
	}

	public virtual string StatsPageLine(bool isSSK, bool isInsert, bool realTime) {
		StringBuilder sb = new StringBuilder(100);
		sb.Append(isSSK ? "SSK" : "CHK");
		sb.Append(' ');
		sb.Append(isInsert ? "Insert" : "Request");
		sb.Append(' ');
		sb.Append(realTime ? "RealTime" : "Bulk");
		sb.Append(" RTT=");
		MyRequestThrottle throttle = GetThrottle(isSSK, isInsert, realTime);
		sb.Append(TimeUtil.FormatTime((long)throttle.GetRTT(), 2, true));
		sb.Append(" delay=");
		sb.Append(TimeUtil.FormatTime(throttle.GetDelay(), 2, true));
		sb.Append(" bw=");
		sb.Append(throttle.GetRate());
		sb.Append("B/sec");
		return sb.ToString();
	}

	public virtual string DiagnosticThrottlesLine(bool mode) {
		StringBuilder sb = new StringBuilder();
		if(mode) {
			sb.Append("Request window: ");
			sb.Append(throttleWindowRequest.ToString());
			sb.Append(", Insert window: ");
			sb.Append(throttleWindowInsert.ToString());
		} else {
			sb.Append("CHK window: ");
			sb.Append(throttleWindowCHK.ToString());
			sb.Append(", SSK window: ");
			sb.Append(throttleWindowSSK.ToString());
		}
		return sb.ToString();
	}

	public virtual double GetRealWindow(bool realTime) {
		return GetThrottleWindow(realTime).RealCurrentValue();
	}

	public virtual long CountQueuedRequests() {
		return chkFetchSchedulerBulk.CountQueuedRequests() +
			sskFetchSchedulerBulk.CountQueuedRequests() +
			chkPutSchedulerBulk.CountQueuedRequests() +
			sskPutSchedulerBulk.CountQueuedRequests() +
			chkFetchSchedulerRT.CountQueuedRequests() +
			sskFetchSchedulerRT.CountQueuedRequests() +
			chkPutSchedulerRT.CountQueuedRequests() +
			sskPutSchedulerRT.CountQueuedRequests();
	}

	public virtual ClientRequestScheduler GetScheduler(bool ssk, bool insert,
			bool realTime) {
		if(realTime) {
			if(insert) {
				return ssk ? sskPutSchedulerRT : chkPutSchedulerRT;
			} else {
				return ssk ? sskFetchSchedulerRT : chkFetchSchedulerRT;
			}
		} else {
			if(insert) {
				return ssk ? sskPutSchedulerBulk : chkPutSchedulerBulk;
			} else {
				return ssk ? sskFetchSchedulerBulk : chkFetchSchedulerBulk;
			}
		}
	}

    public virtual void SetGlobalSalt(byte[] salt) {
        chkFetchSchedulerBulk.StartCore(salt);
        sskFetchSchedulerBulk.StartCore(salt);
        chkPutSchedulerBulk.StartCore(salt);
        sskPutSchedulerBulk.StartCore(salt);
        chkFetchSchedulerRT.StartCore(salt);
        sskFetchSchedulerRT.StartCore(salt);
        chkPutSchedulerRT.StartCore(salt);
        sskPutSchedulerRT.StartCore(salt);
    }


	public partial class LogThresholdCallback_Anon1 : LogThresholdCallback {
		internal LogThresholdCallback_Anon1() : base() { }

			public override void ShouldUpdate(){
			}
		
	}
}
