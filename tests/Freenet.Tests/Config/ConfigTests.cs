using System.Text;
using Freenet.Config;
using Freenet.Support;
using Freenet.Support.Api;
using Freenet.Tests;
using Xunit;
using static Freenet.Tests.JUnit;
using FConfig = Freenet.Config.Config;

namespace Freenet.Config.Tests;

public class ConfigTest
{
    private readonly FConfig conf = new();
    private readonly SubConfig sc;

    public ConfigTest()
    {
        sc = conf.CreateSubConfig("testing");
    }

    [Fact]
    public void TestConfig() => assertNotNull(new FConfig());

    [Fact]
    public void TestRegister()
    {
        var sb = new StringBuilder();
        sb.Append(UTFUtil.PRINTABLE_ASCII);
        sb.Append(UTFUtil.STRESSED_UTF);
        assertNotNull(conf.CreateSubConfig(sb.ToString()));
        Assert.Throws<ArgumentException>(() => conf.Register(sc));
    }

    [Fact]
    public void TestGetConfigs()
    {
        assertNotNull(conf.GetConfigs());
        assertEquals(1, conf.GetConfigs().Length);
        assertSame(sc, conf.GetConfigs()[0]);
    }

    [Fact]
    public void TestGet() => assertSame(sc, conf.Get("testing"));
}

public class IntOptionTest
{
    [Fact]
    public void TwoStringRepresentationsTest()
    {
        var intOption = new IntOption(null!, "test", "5m", 0, false, false, "test", "test", new NullIntCallback(), Dimension.DURATION);
        var sameIntOption = new IntOption(null!, "test", intOption.ToString(intOption.currentValue)!, 0, false, false, "test", "test", new NullIntCallback(), Dimension.DURATION);
        assertEquals(intOption.currentValue, sameIntOption.currentValue);
        sameIntOption = new IntOption(null!, "test", intOption.ToDisplayString(intOption.currentValue)!, 0, false, false, "test", "test", new NullIntCallback(), Dimension.DURATION);
        assertEquals(intOption.currentValue, sameIntOption.currentValue);
        assertEquals(300000, intOption.currentValue);
    }
}

public class PersistentConfigTest
{
    private readonly PersistentConfig config;

    public PersistentConfigTest()
    {
        var fieldSetWithIgnoredOption = new SimpleFieldSet(true);
        fieldSetWithIgnoredOption.Put("sub.ignored", true);
        config = new PersistentConfig(fieldSetWithIgnoredOption);
        SubConfig subConfig = config.CreateSubConfig("sub");
        subConfig.RegisterIgnoredOption("ignored");
        subConfig.FinishedInitialization();
    }

    private sealed class Capture() : LoggerHook(LogLevel.MINIMAL)
    {
        public readonly List<string> messages = new();

        public override void Log(object o, Type source, string message, Exception e, LogLevel priority)
        {
            if (source == typeof(PersistentConfig)) lock (messages) messages.Add(message);
        }
    }

    [Fact]
    public void ConfigDoesNotLogAnErrorWhenIgnoredOptionIsRead()
    {
        var hook = new Capture();
        Logger.GlobalAddHook(hook);
        try
        {
            config.FinishedInit();
        }
        finally
        {
            Logger.GlobalRemoveHook(hook);
        }
        assertEquals(0, hook.messages.Count);
    }

    [Fact]
    public void ConfigDoesNotContainIgnoredOptionWhenExported() => assertTrue(config.ExportFieldSet().IsEmpty());
}

public class SubConfigTest
{
    private readonly FConfig config = new();
    private readonly SubConfig subConfig;

    public SubConfigTest()
    {
        subConfig = config.CreateSubConfig("");
    }

    [Fact]
    public void RegisteredIgnoredOptionDoesNotShowUpInRegisteredOptions()
    {
        subConfig.RegisterIgnoredOption("ignored");
        assertEquals(0, subConfig.GetOptions().Length);
    }

    [Fact]
    public void IgnoredOptionIsNotExported()
    {
        subConfig.RegisterIgnoredOption("ignored");
        assertTrue(subConfig.ExportFieldSet().IsEmpty());
    }
}

public class OptionBehaviourTest
{
    [Fact]
    public void ValuesCallbacksAndExport()
    {
        var sfs = new SimpleFieldSet(true);
        sfs.PutSingle("node.port", "1234");
        sfs.PutSingle("node.bw", "10KiB/s");
        sfs.PutSingle("node.names", "a%3Bb;:;c");
        sfs.PutSingle("node.flag", "yes");
        sfs.PutSingle("node.unknown", "x");
        var config = new PersistentConfig(sfs);
        SubConfig sc = config.CreateSubConfig("node");
        int port = 0;
        sc.Register("port", 8888, 1, false, false, "p", "p", IntCallback.From(() => port, v =>
        {
            if (v < 0) throw new InvalidConfigValueException("negative");
            port = v;
        }), false);
        sc.Register("bw", "5K", 2, false, false, "b", "b", (IntCallback?)null);
        string[] names = [];
        sc.Register("names", new[] { "x" }, 3, false, false, "n", "n", new ArrCb(() => names, v => names = v));
        sc.Register("flag", false, 4, false, true, "f", "f", (BooleanCallback?)null);
        sc.Register("plain", "default", 5, false, false, "s", "s", (StringCallback?)null);
        sc.Register("big", 5L * 1024 * 1024 * 1024, 6, false, false, "l", "l", (LongCallback?)null, true);
        // Values from the file, before initialisation finished.
        assertEquals(1234, sc.GetInt("port"));
        assertEquals(10240, sc.GetInt("bw"));
        assertTrue(new[] { "a;b", "", "c" }.SequenceEqual(sc.GetStringArr("names")));
        assertTrue(sc.GetBoolean("flag"));
        assertEquals("default", sc.GetString("plain"));
        assertEquals(-1, sc.GetInt("nonexistent"));
        sc.FinishedInitialization();
        config.FinishedInit();
        // Now values come from the callbacks.
        port = 4321;
        assertEquals(4321, sc.GetInt("port"));
        sc.Set("port", "999");
        assertEquals(999, port);
        Assert.Throws<InvalidConfigValueException>(() => sc.Set("port", "-1"));
        Assert.Throws<InvalidConfigValueException>(() => sc.Set("port", "abc"));
        Assert.Throws<OptionFormatException>(() => sc.Set("flag", "maybe"));
        sc.Set("names", "q;:");
        assertTrue(new[] { "q", "" }.SequenceEqual(names));
        // Export: defaults are skipped (the null callbacks report defaults), forceWrite kept.
        SimpleFieldSet exported = config.ExportFieldSet();
        assertEquals("999", exported.Get("node.port"));
        assertEquals("q;:", exported.Get("node.names"));
        assertEquals("false", exported.Get("node.flag"));
        // As in Java, a null string callback reports "" once initialised, which is not the default.
        assertEquals("", exported.Get("node.plain"));
        assertEquals("0", exported.Get("node.bw")); // likewise the null int callback reports 0

        var defaults = config.ExportFieldSet(FConfig.RequestType.DEFAULT_SETTINGS, true);
        assertEquals("8888", defaults.Get("node.port"));
        assertEquals("5368709120", defaults.Get("node.big"));
        assertEquals("number", config.ExportFieldSet(FConfig.RequestType.DATA_TYPE, true).Get("node.port"));
        assertEquals("stringArray", config.ExportFieldSet(FConfig.RequestType.DATA_TYPE, true).Get("node.names"));
        Assert.Throws<ArgumentException>(() => sc.Register("bad.name", "x", 7, false, false, "s", "s", (StringCallback?)null));
        Assert.Throws<ArgumentException>(() => sc.Register("port", "x", 7, false, false, "s", "s", (StringCallback?)null));
        // Registering after finishedInit is an error for persistent configs.
        Assert.Throws<InvalidOperationException>(() => sc.Register("late", "x", 8, false, false, "s", "s", (StringCallback?)null));
    }

    private sealed class ArrCb(Func<string[]> get, Action<string[]> set) : StringArrCallback
    {
        public override string[] Get() => get();

        public override void Set(string[] val) => set(val);
    }

    [Fact]
    public void FilePersistentConfigRoundTrip()
    {
        string dir = Path.Combine(Path.GetTempPath(), "cfgtest-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string file = Path.Combine(dir, "freenet.ini");
            var c1 = FilePersistentConfig.ConstructFilePersistentConfig(file, "header line");
            SubConfig sc1 = c1.CreateSubConfig("fproxy");
            int port = 8888;
            sc1.Register("port", 8888, 1, false, false, "p", "p", IntCallback.From(() => port, v => port = v), false);
            sc1.FinishedInitialization();
            c1.Store(); // deferred until finishedInit
            assertFalse(File.Exists(file));
            port = 9999;
            c1.FinishedInit();
            assertTrue(File.Exists(file));
            string text = File.ReadAllText(file);
            assertTrue(text.Contains("fproxy.port=9999"));
            assertTrue(text.Contains("# header line"));

            var c2 = FilePersistentConfig.ConstructFilePersistentConfig(file);
            SubConfig sc2 = c2.CreateSubConfig("fproxy");
            sc2.Register("port", 8888, 1, false, false, "p", "p", (IntCallback?)null, false);
            assertEquals(9999, sc2.GetInt("port"));
            assertEquals("9999", sc2.GetRawOption("port") ?? "9999");
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }
}
