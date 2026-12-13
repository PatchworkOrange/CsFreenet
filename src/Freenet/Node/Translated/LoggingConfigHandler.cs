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
using IntervalParseException = Freenet.Support.FileLoggerHook.IntervalParseException;
using InvalidThresholdException = Freenet.Support.LoggerHook.InvalidThresholdException;
using System.Text;
using Freenet.Compat;
using Freenet.Support.IO;
using Freenet.L10n;
using Freenet.Support;

namespace Freenet.Node;

/* This code is part of Freenet. It is distributed under the GNU General
 * Public License, version 2 (or at your option any later version). See
 * http://www.gnu.org/ for further details of the GPL. */
public partial class LoggingConfigHandler {
	public partial class PriorityCallback : StringCallback, IEnumerableOptionCallback {
		public override string Get() {
			LoggerHookChain chain = Logger.GetChain();
			return chain.GetThresholdNew().Name();
		}
		public override void Set(string val) {
			LoggerHookChain chain = Logger.GetChain();
			try {
				chain.SetThreshold(val);
			} catch (LoggerHook.InvalidThresholdException e) {
				throw new OptionFormatException(e.Message);
			}
		}

		public virtual string[] GetPossibleValues() {
			LogLevel[] priorities = Enum.GetValues<LogLevel>();
			List<string> values = new List<string>(priorities.Length+1);
			foreach (LogLevel p in priorities)
				values.JAdd(p.Name());
			
			return values.JToArray<string>();
		}
		public string JGet() => Get();
}

	protected internal const string LOG_PREFIX = "freenet";
	private readonly SubConfig config;
	private FileLoggerHook fileLoggerHook;
	private FileInfo logDir;
	private long maxZippedLogsSize;
	private string logRotateInterval;
	private long maxCachedLogBytes;
	private int maxCachedLogLines;
	private long maxBacklogNotBusy;
	private readonly IExecutor executor;
	
	public LoggingConfigHandler(SubConfig loggingConfig, IExecutor executor) {
		this.config = loggingConfig;
		this.executor = executor;

		loggingConfig.Register("enabled", true, 1, true, false, "LogConfigHandler.enabled",
				"LogConfigHandler.enabledLong",
				new BooleanCallback_Anon1(this));
    	
		bool loggingEnabled = loggingConfig.GetBoolean("enabled");
    	
		loggingConfig.Register("dirname", "logs", 2, true, false, "LogConfigHandler.dirName",
				"LogConfigHandler.dirNameLong",
				new StringCallback_Anon1(this));
    	
		logDir = new FileInfo(config.GetString("dirname"));
		if (loggingEnabled) {
			PreSetLogDir(logDir);
		}
		// => enableLogger must run preSetLogDir
		
		// max space used by zipped logs
    	
		config.Register("maxZippedLogsSize", "10M", 3, true, true, "LogConfigHandler.maxZippedLogsSize",
				"LogConfigHandler.maxZippedLogsSizeLong",
				new LongCallback_Anon1(this), true);
    	
		maxZippedLogsSize = config.GetLong("maxZippedLogsSize");
    	
		// These two are forced below so we don't need to check them now
    	
		// priority
    	
		// Node must override this to minor on testnet.
		config.Register("priority", "warning", 4, false, false, "LogConfigHandler.minLoggingPriority",
				"LogConfigHandler.minLoggingPriorityLong",
				new PriorityCallback());
    	
		// detailed priority
    	
		config.Register("priorityDetail", "", 5, true, false, "LogConfigHandler.detaildPriorityThreshold",
				"LogConfigHandler.detaildPriorityThresholdLong",
				new StringCallback_Anon2(this));
    	
		// interval
    	
		config.Register("interval", "1HOUR", 5, true, false, "LogConfigHandler.rotationInterval",
				"LogConfigHandler.rotationIntervalLong",
				new StringCallback_Anon3(this));
    	
		logRotateInterval = config.GetString("interval");
    	
		// max cached bytes in RAM
		config.Register("maxCachedBytes", "1M", 6, true, false, "LogConfigHandler.maxCachedBytes",
				"LogConfigHandler.maxCachedBytesLong",
				new LongCallback_Anon2(this), true);
    	
		maxCachedLogBytes = config.GetLong("maxCachedBytes");
    	
		// max cached lines in RAM
		config.Register("maxCachedLines", "10k", 7, true, false, "LogConfigHandler.maxCachedLines",
				"LogConfigHandler.maxCachedLinesLong",
				new IntCallback_Anon1(this), false);
    	
		maxCachedLogLines = config.GetInt("maxCachedLines");
		
		config.Register("maxBacklogNotBusy", "60000", 8, true, false, "LogConfigHandler.maxBacklogNotBusy", 
				"LogConfigHandler.maxBacklogNotBusy", 
				new LongCallback_Anon3(this), false);
    	
		maxBacklogNotBusy = config.GetLong("maxBacklogNotBusy");
		
		if (loggingEnabled) EnableLogger();
		config.FinishedInitialization();
	}

	private readonly object enableLoggerLock = new object();
	
	/**
	 * Turn on the logger.
	 */
	private void EnableLogger() {
		try {
			PreSetLogDir(logDir);
		} catch (InvalidConfigValueException e3) {
			Console.Error.WriteLine("Cannot set log dir: "+logDir+": "+e3);
			e3.PrintStackTrace();
		}
		lock (enableLoggerLock) {
			if(fileLoggerHook != null) return;
			Logger.SetupChain();
			try {
				config.ForceUpdate("priority");
				config.ForceUpdate("priorityDetail");
			} catch (InvalidConfigValueException e2) {
				Console.Error.WriteLine("Invalid config value for logger.priority in config file: "+config.GetString("priority"));
				// Leave it at the default.
			} catch (NodeNeedRestartException e) {
				// impossible
				Console.Error.WriteLine("impossible NodeNeedRestartException for logger.priority in config file: "
				        + config.GetString("priority"));
			}
			FileLoggerHook hook;
			try {
				hook = 
					new FileLoggerHook(true, JavaIO.NewFile(logDir, LOG_PREFIX).GetAbsolutePath(), 
				    		"d (c, t, p): m", "MMM dd, yyyy HH:mm:ss:SSS", logRotateInterval, LogLevel.DEBUG /* filtered by chain */, false, true, 
				    		maxZippedLogsSize /* 1GB of old compressed logfiles */, maxCachedLogLines);
			} catch (IOException e) {
				Console.Error.WriteLine("CANNOT START LOGGER: "+e.Message);
				return;
			} catch (IntervalParseException e) {
				Console.Error.WriteLine("INVALID LOGGING INTERVAL: "+e.Message);
				logRotateInterval = "5MINUTE";
				try {
					hook = 
						new FileLoggerHook(true, JavaIO.NewFile(logDir, LOG_PREFIX).GetAbsolutePath(), 
					    		"d (c, t, p): m", "MMM dd, yyyy HH:mm:ss:SSS", logRotateInterval, LogLevel.DEBUG /* filtered by chain */, false, true, 
					    		maxZippedLogsSize /* 1GB of old compressed logfiles */, maxCachedLogLines);
				} catch (IntervalParseException e1) {
					Console.Error.WriteLine("CANNOT START LOGGER: IMPOSSIBLE: "+e1.Message);
					return;
				} catch (IOException e1) {
					Console.Error.WriteLine("CANNOT START LOGGER: "+e1.Message);
					return;
				}
			}
			hook.SetMaxListBytes(maxCachedLogBytes);
			hook.SetMaxBacklogNotBusy(maxBacklogNotBusy);
			fileLoggerHook = hook;
			Logger.GlobalAddHook(hook);
			hook.Start();
		}
	}

	protected internal virtual void DisableLogger() {
		lock (enableLoggerLock) {
			if(fileLoggerHook == null) return;
			FileLoggerHook hook = fileLoggerHook;
			Logger.GlobalRemoveHook(hook);
			hook.Close();
			fileLoggerHook = null;
			Logger.DestroyChainIfEmpty();
		}
	}
	
	protected internal virtual void PreSetLogDir(FileInfo f) {
		bool exists = f.JExists();
		if(exists && !f.IsDirectory())
			throw new InvalidConfigValueException("Cannot overwrite a file with a log directory");
		if(!exists) {
			f.Mkdir();
			exists = f.JExists();
			if(!exists || !f.IsDirectory())
				throw new InvalidConfigValueException("Cannot create log directory");
		}
	}
	
	public partial class Deleter : IRunnable {
	internal LoggingConfigHandler outer;

		
		internal FileInfo logDir;
		
		public Deleter(LoggingConfigHandler outer, FileInfo logDir) { this.outer = outer;
			this.logDir = logDir;
		}

		internal virtual void Start() {
			outer.executor.Execute(this, "Old log directory "+logDir+" deleter");
		}
		
		public virtual void Run() {
			outer.fileLoggerHook.WaitForSwitch();
			Delete(logDir);
		}

		/** @return true if we can't delete due to presence of non-Freenet files */
		internal virtual bool Delete(FileInfo dir) {
			bool failed = false;
			FileInfo[] files = dir.ListFiles();
			foreach (FileInfo f in files) {
				string s = f.GetName();
				if(s.JStartsWith("freenet-") && s.JContains(".log")) {
					if(f.IsFile()) {
						if(!f.JDelete()) failed = true;
					} else if(f.IsDirectory()) {
						if(Delete(f)) failed = true;
					}
				} else {
					failed = true;
				}
			}
			if(!failed) {
				failed = !(dir.JDelete());
			}
			return failed;
		}
		
	}

	public virtual FileLoggerHook GetFileLoggerHook() {
		return fileLoggerHook;
	}

	public virtual void ForceEnableLogging() {
		EnableLogger();
	}

	public virtual long GetMaxZippedLogFiles() {
		return maxZippedLogsSize;
	}

	public virtual void setMaxZippedLogFiles(string maxSizeAsString) {
		config.JSet("maxZippedLogsSize", maxSizeAsString);
	}
	

	public partial class BooleanCallback_Anon1 : BooleanCallback {
	internal LoggingConfigHandler outer;

		internal BooleanCallback_Anon1(LoggingConfigHandler outer) : base() { this.outer = outer; }

					public override bool Get() {
						return outer.fileLoggerHook != null;
					}
					public override void Set(bool val) {
						if (val == (outer.fileLoggerHook != null)) return;
						if (!val) {
							outer.DisableLogger();
						} else {
							outer.EnableLogger();
						}
					}
				
		public bool JGet() => Get();
}

	public partial class StringCallback_Anon1 : StringCallback {
	internal LoggingConfigHandler outer;

		internal StringCallback_Anon1(LoggingConfigHandler outer) : base() { this.outer = outer; }

					public override string Get() {
						return outer.logDir.GetPath();
					}

					public override void Set(string val) {
						FileInfo f = new FileInfo(val);
						if (f.JEquals(outer.logDir)) return;
						outer.PreSetLogDir(f);
						// Still here
						if(outer.fileLoggerHook == null) {
							outer.logDir = f;
						} else {
							// Discard old data
							outer.fileLoggerHook.SwitchBaseFilename(f.GetPath()+JavaFile.separator+LOG_PREFIX);
							outer.logDir = f;
							new Deleter(outer, outer.logDir).Start();
						}
					}
				
		public string JGet() => Get();
}

	public partial class LongCallback_Anon1 : LongCallback {
	internal LoggingConfigHandler outer;

		internal LongCallback_Anon1(LoggingConfigHandler outer) : base() { this.outer = outer; }

					public override long Get() {
						return outer.maxZippedLogsSize;
					}
					public override void Set(long val) {
						if (val < 0)
					        val = 0L;
						outer.maxZippedLogsSize = val;
						if (outer.fileLoggerHook != null) {
							outer.fileLoggerHook.SetMaxOldLogsSize(val);
						}
					}
				
		public long JGet() => Get();
}

	public partial class StringCallback_Anon2 : StringCallback {
	internal LoggingConfigHandler outer;

		internal StringCallback_Anon2(LoggingConfigHandler outer) : base() { this.outer = outer; }

					public override string Get() {
						LoggerHookChain chain = Logger.GetChain();
						return chain.GetDetailedThresholds();
					}

					public override void Set(string val) {
						LoggerHookChain chain = Logger.GetChain();
						try {
							chain.SetDetailedThresholds(val);
						} catch (InvalidThresholdException e) {
							throw new InvalidConfigValueException(e.Message);
						}
					}
				
		public string JGet() => Get();
}

	public partial class StringCallback_Anon3 : StringCallback {
	internal LoggingConfigHandler outer;

		internal StringCallback_Anon3(LoggingConfigHandler outer) : base() { this.outer = outer; }

					public override string Get() {
						return outer.logRotateInterval;
					}

					public override void Set(string val) {
						if (val.JEquals(outer.logRotateInterval)) return;
						if (outer.fileLoggerHook != null) {
							try {
								outer.fileLoggerHook.SetInterval(val);
							} catch (FileLoggerHook.IntervalParseException e) {
								throw new OptionFormatException(e.Message);
							}
						}
						outer.logRotateInterval = val;
					}
				
		public string JGet() => Get();
}

	public partial class LongCallback_Anon2 : LongCallback {
	internal LoggingConfigHandler outer;

		internal LongCallback_Anon2(LoggingConfigHandler outer) : base() { this.outer = outer; }

					public override long Get() {
						return outer.maxCachedLogBytes;
					}
					public override void Set(long val) {
						if (val < 0) val = 0L;
						if (val == outer.maxCachedLogBytes) return;
						outer.maxCachedLogBytes = val;
						if (outer.fileLoggerHook != null) outer.fileLoggerHook.SetMaxListBytes(val);
					}
				
		public long JGet() => Get();
}

	public partial class IntCallback_Anon1 : IntCallback {
	internal LoggingConfigHandler outer;

		internal IntCallback_Anon1(LoggingConfigHandler outer) : base() { this.outer = outer; }

					public override int Get() {
						return outer.maxCachedLogLines;
					}
					public override void Set(int val) {
						if(val < 0) val = 0;
						if(val == outer.maxCachedLogLines) return;
						outer.maxCachedLogLines = val;
						throw new NodeNeedRestartException("logger.maxCachedLogLines");
					}
				
		public int JGet() => Get();
}

	public partial class LongCallback_Anon3 : LongCallback {
	internal LoggingConfigHandler outer;

		internal LongCallback_Anon3(LoggingConfigHandler outer) : base() { this.outer = outer; }


					public override long Get() {
						return outer.maxBacklogNotBusy;
					}

					public override void Set(long val) {
						if(val < 0) throw new InvalidConfigValueException("Must be >= 0");
						if(val == outer.maxBacklogNotBusy) return;
						outer.maxBacklogNotBusy = val;
						if(outer.fileLoggerHook != null) outer.fileLoggerHook.SetMaxBacklogNotBusy(val);
					}
			
		
		public long JGet() => Get();
}
}
