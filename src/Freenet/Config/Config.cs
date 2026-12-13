using Freenet.Compat;
using Freenet.Support;
using Freenet.Support.Api;
using Freenet.Support.IO;

namespace Freenet.Config;

/// <summary>Global configuration: a set of sub-configurations by prefix.</summary>
public class Config
{
    public enum RequestType
    {
        CURRENT_SETTINGS,
        DEFAULT_SETTINGS,
        SORT_ORDER,
        EXPERT_FLAG,
        FORCE_WRITE_FLAG,
        SHORT_DESCRIPTION,
        LONG_DESCRIPTION,
        DATA_TYPE,
    }

    // Insertion order matters (LinkedHashMap): sub-configs are written in registration order.
    protected readonly List<SubConfig> configs = new();
    protected readonly Dictionary<string, SubConfig> configsByPrefix = new();

    public virtual void Register(SubConfig sc)
    {
        lock (this)
        {
            if (configsByPrefix.ContainsKey(sc.prefix)) throw new ArgumentException("Already registered " + sc.prefix + ": " + sc);
            configsByPrefix[sc.prefix] = sc;
            configs.Add(sc);
        }
    }

    /// <summary>Saves the config (no-op unless persistent).</summary>
    public virtual void Store() { }

    /// <summary>Called when the node has finished initialising.</summary>
    public virtual void FinishedInit()
    {
        foreach (SubConfig config in GetConfigs())
            if (!config.HasFinishedInitialization()) Logger.Error(this, "Not finished initialization: " + config.prefix);
    }

    public virtual void OnRegister(SubConfig config, Option o) { }

    public SubConfig[] GetConfigs()
    {
        lock (this) return configs.ToArray();
    }

    public SubConfig? Get(string subConfig)
    {
        lock (this) return configsByPrefix.GetValueOrDefault(subConfig);
    }

#pragma warning disable CS0618
    public SubConfig CreateSubConfig(string subConfig) => new(subConfig, this);
#pragma warning restore CS0618
}

/// <summary>A group of options with a common prefix (e.g. "node", "fproxy").</summary>
public class SubConfig : IComparable<SubConfig>
{
    // Registration order (LinkedHashMap).
    private readonly List<Option> order = new();
    private readonly Dictionary<string, Option> map = new();
    public readonly Config config;
    internal readonly string prefix;
    private volatile bool hasInitialized;

    private static volatile bool logMINOR;

    static SubConfig()
    {
        Logger.RegisterLogThresholdCallback(new LogThresholdCallback(() => logMINOR = Logger.ShouldLog(LogLevel.MINOR, typeof(SubConfig))));
    }

    [Obsolete("Use Config.CreateSubConfig.")]
    public SubConfig(string prefix, Config config)
    {
        this.config = config;
        this.prefix = prefix;
        hasInitialized = false;
        config.Register(this);
    }

    public Option[] GetOptions()
    {
        lock (this) return order.ToArray();
    }

    public Option? GetOption(string option)
    {
        lock (this) return map.GetValueOrDefault(option);
    }

    public void Register(Option o)
    {
        lock (this)
        {
            if (o.name.IndexOf(SimpleFieldSet.MULTI_LEVEL_CHAR) != -1)
                throw new ArgumentException("Option names must not contain " + SimpleFieldSet.MULTI_LEVEL_CHAR);
            if (map.ContainsKey(o.name)) throw new ArgumentException("Already registered: " + o.name + " on " + this);
            map[o.name] = o;
            order.Add(o);
        }
        config.OnRegister(this, o);
    }

#pragma warning disable CS0618
    public void Register(string optionName, int defaultValue, int sortOrder, bool expert, bool forceWrite, string shortDesc, string longDesc, IntCallback? cb, bool isSize) =>
        Register(new IntOption(this, optionName, defaultValue, sortOrder, expert, forceWrite, shortDesc, longDesc, cb ?? new NullIntCallback(), isSize));

    public void Register(string optionName, long defaultValue, int sortOrder, bool expert, bool forceWrite, string shortDesc, string longDesc, LongCallback? cb, bool isSize) =>
        Register(new LongOption(this, optionName, defaultValue, sortOrder, expert, forceWrite, shortDesc, longDesc, cb ?? new NullLongCallback(), isSize));

    /// <summary>A bandwidth option.</summary>
    public void Register(string optionName, int defaultValue, int sortOrder, bool expert, bool forceWrite, string shortDesc, string longDesc, IntCallback? cb) =>
        Register(new BandwidthOption(this, optionName, defaultValue, sortOrder, expert, forceWrite, shortDesc, longDesc, cb ?? new NullIntCallback()));

    public void Register(string optionName, string defaultValueString, int sortOrder, bool expert, bool forceWrite, string shortDesc, string longDesc, IntCallback? cb, Dimension dimension) =>
        Register(new IntOption(this, optionName, defaultValueString, sortOrder, expert, forceWrite, shortDesc, longDesc, cb ?? new NullIntCallback(), dimension));

    [Obsolete("Use the Dimension overload.")]
    public void Register(string optionName, string defaultValueString, int sortOrder, bool expert, bool forceWrite, string shortDesc, string longDesc, IntCallback? cb, bool isSize) =>
        Register(new IntOption(this, optionName, defaultValueString, sortOrder, expert, forceWrite, shortDesc, longDesc, cb ?? new NullIntCallback(), isSize));

    public void Register(string optionName, string defaultValueString, int sortOrder, bool expert, bool forceWrite, string shortDesc, string longDesc, LongCallback? cb, bool isSize) =>
        Register(new LongOption(this, optionName, defaultValueString, sortOrder, expert, forceWrite, shortDesc, longDesc, cb ?? new NullLongCallback(), isSize));

    /// <summary>A bandwidth option.</summary>
    public void Register(string optionName, string defaultValueString, int sortOrder, bool expert, bool forceWrite, string shortDesc, string longDesc, IntCallback? cb) =>
        Register(new BandwidthOption(this, optionName, defaultValueString, sortOrder, expert, forceWrite, shortDesc, longDesc, cb ?? new NullIntCallback()));

    public void Register(string optionName, bool defaultValue, int sortOrder, bool expert, bool forceWrite, string shortDesc, string longDesc, BooleanCallback? cb) =>
        Register(new BooleanOption(this, optionName, defaultValue, sortOrder, expert, forceWrite, shortDesc, longDesc, cb ?? new NullBooleanCallback()));

    public void Register(string optionName, string defaultValue, int sortOrder, bool expert, bool forceWrite, string shortDesc, string longDesc, StringCallback? cb) =>
        Register(new StringOption(this, optionName, defaultValue, sortOrder, expert, forceWrite, shortDesc, longDesc, cb ?? new NullStringCallback()));

    public void Register(string optionName, short defaultValue, int sortOrder, bool expert, bool forceWrite, string shortDesc, string longDesc, ShortCallback? cb, bool isSize) =>
        Register(new ShortOption(this, optionName, defaultValue, sortOrder, expert, forceWrite, shortDesc, longDesc, cb ?? new NullShortCallback(), isSize));

    public void Register(string optionName, string[]? defaultValue, int sortOrder, bool expert, bool forceWrite, string shortDesc, string longDesc, StringArrCallback cb) =>
        Register(new StringArrOption(this, optionName, defaultValue, sortOrder, expert, forceWrite, shortDesc, longDesc, cb));
#pragma warning restore CS0618

    /// <summary>Consumes an obsolete option from the config file without registering it.</summary>
    public void RegisterIgnoredOption(string optionName) => config.OnRegister(this, new IgnoredOption(this, optionName));

    private T? Lookup<T>(string optionName) where T : Option
    {
        lock (this) return (T?)map.GetValueOrDefault(optionName);
    }

    public int GetInt(string optionName) => Lookup<IntOption>(optionName)?.GetValue() ?? -1;

    public long GetLong(string optionName) => Lookup<LongOption>(optionName)?.GetValue() ?? -1L;

    public bool GetBoolean(string optionName) => Lookup<BooleanOption>(optionName)?.GetValue() ?? false;

    public string GetString(string optionName) => Lookup<StringOption>(optionName)?.GetValue().JavaTrim() ?? "";

    public string[] GetStringArr(string optionName) => Lookup<StringArrOption>(optionName)?.GetValue() ?? [];

    public short GetShort(string optionName) => Lookup<ShortOption>(optionName)?.GetValue() ?? -1;

    public Option? RemoveOption(string optionName)
    {
        lock (this)
        {
            if (!map.Remove(optionName, out Option? o)) return null;
            order.Remove(o);
            return o;
        }
    }

    public bool HasFinishedInitialization() => hasInitialized;

    /// <summary>All options are registered: from now on values come from the callbacks.</summary>
    public void FinishedInitialization()
    {
        hasInitialized = true;
        if (logMINOR) Logger.Minor(this, "Finished initialization on " + this + " (" + prefix + ')');
    }

    /// <summary>Sets every option present in the field set (invalid values are logged).</summary>
    public void SetOptions(SimpleFieldSet sfs)
    {
        foreach (Option o in GetOptions())
        {
            string key = o.name;
            string? val = sfs.Get(key);
            if (val == null) continue;
            try
            {
                o.SetValue(val);
            }
            catch (InvalidConfigValueException e)
            {
                string msg = "Invalid config value: " + prefix + SimpleFieldSet.MULTI_LEVEL_CHAR + key + " = " + val + " : error: " + e;
                Logger.Error(this, msg, e);
                Console.Error.WriteLine(msg); // might be about logging?
            }
            catch (NodeNeedRestartException e)
            {
                string msg = "Impossible: " + prefix + SimpleFieldSet.MULTI_LEVEL_CHAR + key + " = " + val + " : error: " + e;
                Logger.Error(this, msg, e);
            }
        }
    }

    public SimpleFieldSet ExportFieldSet() => ExportFieldSet(false);

    public SimpleFieldSet ExportFieldSet(bool withDefaults) => ExportFieldSet(Config.RequestType.CURRENT_SETTINGS, withDefaults);

    public SimpleFieldSet ExportFieldSet(Config.RequestType configRequestType, bool withDefaults)
    {
        var fs = new SimpleFieldSet(true);
        Option[] entries = GetOptions();
        if (logMINOR) Logger.Minor(this, "Prefix=" + prefix);
        foreach (Option o in entries)
        {
            string key = o.name;
            if (logMINOR) Logger.Minor(this, "Key=" + key + " value=" + o.GetValueString() + " default=" + o.IsDefault());
            if (configRequestType == Config.RequestType.CURRENT_SETTINGS && !withDefaults && o.IsDefault() && !o.forceWrite)
            {
                if (logMINOR) Logger.Minor(this, "Skipping " + key + " - " + o.IsDefault());
                continue;
            }
            switch (configRequestType)
            {
                case Config.RequestType.CURRENT_SETTINGS:
                    fs.PutSingle(key, o.GetValueString()!);
                    break;
                case Config.RequestType.DEFAULT_SETTINGS:
                    fs.PutSingle(key, o.GetDefault()!);
                    break;
                case Config.RequestType.SORT_ORDER:
                    fs.Put(key, o.GetSortOrder());
                    break;
                case Config.RequestType.EXPERT_FLAG:
                    fs.Put(key, o.IsExpert());
                    break;
                case Config.RequestType.FORCE_WRITE_FLAG:
                    fs.Put(key, o.IsForcedWrite());
                    break;
                case Config.RequestType.SHORT_DESCRIPTION:
                    fs.PutSingle(key, o.GetLocalisedShortDesc());
                    break;
                case Config.RequestType.LONG_DESCRIPTION:
                    fs.PutSingle(key, o.GetLocalisedLongDesc());
                    break;
                case Config.RequestType.DATA_TYPE:
                    fs.PutSingle(key, o.GetDataTypeStr()!);
                    break;
                default:
                    Logger.Error(this, "Unknown config request type value: " + configRequestType);
                    break;
            }
            if (logMINOR) Logger.Minor(this, "Key=" + prefix + '.' + key + " value=" + o.GetValueString());
        }
        return fs;
    }

    public void ForceUpdate(string optionName) => GetOption(optionName)!.ForceUpdate();

    public void Set(string name, string value) => GetOption(name)!.SetValue(value);

    public void Set(string name, bool value) => ((BooleanOption)GetOption(name)!).Set(value);

    /// <summary>If the option still has an old default value, reset it to the new default.</summary>
    public void FixOldDefault(string name, string value)
    {
        Option o = GetOption(name)!;
        if (o.GetValueString() == value) o.SetDefault();
    }

    /// <summary>As FixOldDefault, matching the whole value against a regex.</summary>
    public void FixOldDefaultRegex(string name, string value)
    {
        Option o = GetOption(name)!;
        if (System.Text.RegularExpressions.Regex.IsMatch(o.GetValueString() ?? "", "^(?:" + value + ")$")) o.SetDefault();
    }

    public string GetPrefix() => prefix;

    public int CompareTo(SubConfig? second) => string.CompareOrdinal(GetPrefix(), second!.GetPrefix()) > 0 ? 1 : -1;

    /// <summary>The raw config-file value of an option, before initialisation has finished.</summary>
    public string? GetRawOption(string name)
    {
        if (config is not PersistentConfig pc) return null;
        if (pc.finishedInit) throw new InvalidOperationException("getRawOption(" + name + ") on " + this + " but persistent config has been finishedInit() already!");
        SimpleFieldSet? fs = pc.origConfigFileContents;
        return fs?.Get(prefix + SimpleFieldSet.MULTI_LEVEL_CHAR + name);
    }

    private sealed class NullObjectCallback : ConfigCallback<object?>
    {
        public override object? Get() => null;

        public override void Set(object? value) { }
    }

    private sealed class IgnoredOption(SubConfig sc, string optionName)
        : Option<object?>(sc, optionName, new NullObjectCallback(), -1, false, false, null, null, null)
    {
        protected internal override object? ParseString(string val) => null;

        protected internal override string? ToString(object? val) => null;
    }
}

/// <summary>A config initialised from a field set; unknown options are reported when initialisation finishes.</summary>
public class PersistentConfig : Config
{
    protected internal SimpleFieldSet? origConfigFileContents;
    protected internal volatile bool finishedInit;

    public PersistentConfig(SimpleFieldSet? initialContents)
    {
        origConfigFileContents = initialContents;
    }

    public override void FinishedInit()
    {
        lock (this)
        {
            finishedInit = true;
            if (origConfigFileContents == null) return;
            foreach (string key in origConfigFileContents.KeyIterator())
                Logger.Error(this, "Unknown option: " + key + " (value=" + origConfigFileContents.Get(key) + ')');
            origConfigFileContents = null;
            base.FinishedInit();
        }
    }

    public SimpleFieldSet ExportFieldSet() => ExportFieldSet(false);

    public SimpleFieldSet ExportFieldSet(bool withDefaults) => ExportFieldSet(RequestType.CURRENT_SETTINGS, withDefaults);

    public SimpleFieldSet ExportFieldSet(RequestType configRequestType, bool withDefaults)
    {
        var fs = new SimpleFieldSet(true);
        foreach (SubConfig current in GetConfigs()) fs.Tput(current.prefix, current.ExportFieldSet(configRequestType, withDefaults));
        return fs;
    }

    public override void OnRegister(SubConfig config, Option o)
    {
        string? val;
        string name;
        lock (this)
        {
            if (finishedInit) throw new InvalidOperationException("onRegister(" + config + ':' + o + ") called after finishedInit() !!");
            if (origConfigFileContents == null) return;
            name = config.prefix + SimpleFieldSet.MULTI_LEVEL_CHAR + o.name;
            val = origConfigFileContents.Get(name);
            origConfigFileContents.RemoveValue(name);
            if (val == null) return;
        }
        try
        {
            o.SetInitialValue(val.JavaTrim());
        }
        catch (InvalidConfigValueException e)
        {
            Logger.Error(this, "Could not parse config option " + name + ": " + e, e);
        }
    }

    public SimpleFieldSet? GetSimpleFieldSet()
    {
        lock (this) return origConfigFileContents == null ? null : new SimpleFieldSet(origConfigFileContents);
    }
}

/// <summary>A config stored in a file (written to a .tmp file then renamed over it).</summary>
public class FilePersistentConfig : PersistentConfig
{
    internal readonly string filename;
    internal readonly string tempFilename;
    protected readonly string? header;
    protected readonly object storeSync = new();
    protected bool writeOnFinished;

    private static volatile bool logMINOR;

    static FilePersistentConfig()
    {
        Logger.RegisterLogThresholdCallback(new LogThresholdCallback(() => logMINOR = Logger.ShouldLog(LogLevel.MINOR, typeof(FilePersistentConfig))));
    }

    public static FilePersistentConfig ConstructFilePersistentConfig(string f) => ConstructFilePersistentConfig(f, null);

    public static FilePersistentConfig ConstructFilePersistentConfig(string f, string? header)
    {
        string tempFilename = f + ".tmp";
        return new FilePersistentConfig(Load(f, tempFilename), f, tempFilename, header);
    }

    private static bool CanWrite(string f)
    {
        try
        {
            return (new FileInfo(f).Attributes & FileAttributes.ReadOnly) == 0;
        }
        catch (IOException)
        {
            return false;
        }
    }

    /// <summary>Loads the config file, falling back to the temp file; null if neither exists.</summary>
    internal static SimpleFieldSet? Load(string filename, string tempFilename)
    {
        bool filenameExists = File.Exists(filename);
        bool tempFilenameExists = File.Exists(tempFilename);
        if (filenameExists && !CanWrite(filename))
        {
            Logger.Error(typeof(FilePersistentConfig), "Warning: Cannot write to config file: " + filename);
            Console.Error.WriteLine("Warning: Cannot write to config file: " + filename);
        }
        if (tempFilenameExists && !CanWrite(tempFilename))
        {
            Logger.Error(typeof(FilePersistentConfig), "Warning: Cannot write to config tempfile: " + tempFilename);
            Console.Error.WriteLine("Warning: Cannot write to config tempfile: " + tempFilename);
        }
        if (filenameExists)
        {
            if (new FileInfo(filename).Length > 0)
            {
                try
                {
                    return InitialLoad(filename);
                }
                catch (Exception e) when (e is FileNotFoundException or UnauthorizedAccessException)
                {
                    Console.Error.WriteLine("Cannot open config file " + filename + " : " + e + " - checking for temp file " + tempFilename);
                }
                catch (EOFException)
                {
                    Console.Error.WriteLine("Empty config file " + filename + " (end of file)");
                }
            }
            else
            {
                Console.Error.WriteLine("Cannot read config file " + filename);
            }
        }
        if (File.Exists(tempFilename))
        {
            if (new FileInfo(tempFilename).Length > 0)
            {
                try
                {
                    return InitialLoad(tempFilename);
                }
                catch (Exception e) when (e is FileNotFoundException or UnauthorizedAccessException)
                {
                    Console.Error.WriteLine("Cannot open temp config file either: " + tempFilename + " : " + e);
                }
            }
            else
            {
                Console.Error.WriteLine("Cannot read (temp) config file " + tempFilename);
                throw new IOException("Cannot read (temp) config file " + tempFilename);
            }
        }
        Console.Error.WriteLine("No config file found, creating new: " + filename);
        return null;
    }

    protected FilePersistentConfig(SimpleFieldSet? origFS, string fnam, string temp) : this(origFS, fnam, temp, null) { }

    protected FilePersistentConfig(SimpleFieldSet? origFS, string fnam, string temp, string? header) : base(origFS)
    {
        filename = fnam;
        tempFilename = temp;
        this.header = header;
    }

    private static SimpleFieldSet InitialLoad(string toRead)
    {
        using var fis = new FileStream(toRead, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var bis = new BufferedStream(fis);
        var lis = new LineReadingInputStream(bis);
        // Advanced users may edit the config file, hence allowMultiple and base64.
        return new SimpleFieldSet(lis, 1024 * 1024, 128, true, true, true);
    }

    /// <summary>Writes the config now, or once initialisation finishes.</summary>
    public override void Store()
    {
        if (!finishedInit)
        {
            writeOnFinished = true;
            return;
        }
        try
        {
            lock (storeSync) InnerStore();
        }
        catch (IOException e)
        {
            string err = "Cannot store config: " + e;
            Logger.Error(this, err, e);
            Console.Error.WriteLine(err);
        }
    }

    protected void InnerStore()
    {
        if (!finishedInit) throw new InvalidOperationException("SHOULD NOT HAPPEN!!");
        SimpleFieldSet fs = ExportFieldSet();
        if (logMINOR) Logger.Minor(this, "fs = " + fs);
        using (var fos = new FileStream(tempFilename, FileMode.Create, FileAccess.Write))
        {
            lock (this)
            {
                if (header != null) fs.SetHeader(header);
                fs.WriteToBigBuffer(fos);
            }
        }
        FileUtil.MoveTo(tempFilename, filename);
    }

    public override void FinishedInit()
    {
        base.FinishedInit();
        if (writeOnFinished)
        {
            writeOnFinished = false;
            Store();
        }
    }
}

/// <summary>The node's config file: written on the ticker once the node has started.</summary>
public class FreenetFilePersistentConfig : FilePersistentConfig
{
    protected const string DEFAULT_HEADER = "This file is overwritten whenever Freenet shuts down, so only edit it when the node is not running.";

    private volatile bool isWritingConfig;
    private volatile bool hasNodeStarted;
    private ITicker? ticker;
    private readonly object startedSync = new();
    public readonly IRunnable thread;

    public FreenetFilePersistentConfig(SimpleFieldSet? set, string filename, string tempFilename) : base(set, filename, tempFilename, DEFAULT_HEADER)
    {
        thread = new Runnable(WriteJob, "Write config");
    }

    private void WriteJob()
    {
        lock (startedSync)
            while (!hasNodeStarted) Monitor.Wait(startedSync, 1000);
        try
        {
            InnerStore();
        }
        catch (IOException e)
        {
            string err = "Cannot store config: " + e;
            Logger.Error(this, err, e);
            Console.Error.WriteLine(err);
        }
        lock (storeSync) isWritingConfig = false;
    }

    public static FreenetFilePersistentConfig ConstructFreenetFilePersistentConfig(string f)
    {
        string tempFilename = f + ".tmp";
        return new FreenetFilePersistentConfig(Load(f, tempFilename), f, tempFilename);
    }

    public override void Store()
    {
        lock (this)
        {
            if (!finishedInit)
            {
                writeOnFinished = true;
                return;
            }
        }
        lock (storeSync)
        {
            if (isWritingConfig || ticker == null)
            {
                Logger.Normal(this, "Already writing the config file to disk or the node object hasn't been set : refusing to proceed");
                return;
            }
            isWritingConfig = true;
            ticker.QueueTimedJob(thread, 0);
        }
    }

    public void FinishedInit(ITicker ticker)
    {
        this.ticker = ticker;
        base.FinishedInit();
    }

    public void SetHasNodeStarted()
    {
        lock (startedSync)
        {
            if (hasNodeStarted) Logger.Error(this, "It has already been called! that shouldn't happen!");
            hasNodeStarted = true;
            Monitor.PulseAll(startedSync);
        }
    }
}
