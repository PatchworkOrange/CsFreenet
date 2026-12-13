using Freenet.Support;

namespace Freenet.Config;

/// <summary>
/// Reads and edits the Java Service Wrapper's wrapper.conf. The C# node is not run by that wrapper,
/// so properties come from overrides or from a wrapper.conf found on disk, and
/// <see cref="CanChangeProperties"/> is false unless a launcher says otherwise.
/// </summary>
public static class WrapperConfig
{
    private const int EXIT_BROKE_WRAPPER_CONF = 28; // NodeInitException.EXIT_BROKE_WRAPPER_CONF

    private static readonly Dictionary<string, string> overrides = new();
    private static readonly object sync = new();

    /// <summary>Set by a launcher that, like the Java wrapper, rereads wrapper.conf on restart.</summary>
    public static volatile bool ControlledByNativeWrapper;

    private static string? FindConf()
    {
        if (File.Exists("wrapper/wrapper.conf")) return "wrapper/wrapper.conf";
        if (File.Exists("wrapper.conf")) return "wrapper.conf";
        return null;
    }

    public static string? GetWrapperProperty(string name)
    {
        lock (sync)
        {
            if (overrides.TryGetValue(name, out string? o)) return o;
        }
        string? conf = FindConf();
        if (conf == null) return null;
        try
        {
            foreach (string line in File.ReadLines(conf))
            {
                if (line.StartsWith(name + "=", StringComparison.Ordinal)) return line.Substring(name.Length + 1);
            }
        }
        catch (IOException)
        {
        }
        return null;
    }

    public static bool CanChangeProperties()
    {
        if (!ControlledByNativeWrapper)
        {
            Logger.Normal(typeof(WrapperConfig), "Cannot alter properties: not running under wrapper");
            return false;
        }
        string? f = FindConf();
        if (f == null)
        {
            Logger.Normal(typeof(WrapperConfig), "Cannot alter properties: wrapper.conf does not exist");
            return false;
        }
        try
        {
            using (new FileStream(f, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite)) { }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Logger.Normal(typeof(WrapperConfig), "Cannot alter properties: wrapper.conf not readable/writable");
            return false;
        }
        string dir = Path.GetDirectoryName(Path.GetFullPath(f))!;
        try
        {
            string probe = Path.Combine(dir, ".freenet-write-test-" + Guid.NewGuid().ToString("N"));
            File.WriteAllBytes(probe, []);
            File.Delete(probe);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Logger.Normal(typeof(WrapperConfig), "Cannot alter properties: parent dir not writable");
            return false;
        }
        return true;
    }

    /// <summary>Sets a property in wrapper.conf (via wrapper.conf.new and renames), and asks the wrapper to reload it on restart.</summary>
    public static bool SetWrapperProperty(string name, string value)
    {
        lock (sync)
        {
            string wrapperDir = "wrapper";
            string oldConfig = wrapperDir + "/wrapper.conf";
            string newConfig = wrapperDir + "/wrapper.conf.new";
            if (!File.Exists(oldConfig))
            {
                oldConfig = "wrapper.conf";
                newConfig = "wrapper.conf.new";
                wrapperDir = ".";
            }
            try
            {
                using var br = new StreamReader(oldConfig);
                using var bw = new StreamWriter(newConfig, false) { NewLine = "\n" };
                bool written = false, writtenReload = false;
                string? line;
                while ((line = br.ReadLine()) != null)
                {
                    if (line.StartsWith(name + "=", StringComparison.Ordinal))
                    {
                        bw.Write(name + '=' + value + '\n');
                        written = true;
                    }
                    else
                    {
                        if (line.Equals("wrapper.restart.reload_configuration=TRUE", StringComparison.OrdinalIgnoreCase)) writtenReload = true;
                        bw.Write(line + '\n');
                    }
                }
                if (!written) bw.Write(name + '=' + value + '\n');
                if (!writtenReload) bw.Write("wrapper.restart.reload_configuration=TRUE\n");
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                if (File.Exists(oldConfig)) File.Delete(newConfig);
                Logger.Error(typeof(WrapperConfig), "Cannot update wrapper property name: " + e, e);
                Console.Error.WriteLine("Unable to update wrapper property " + name + " : " + e);
                return false;
            }
            if (!TryRename(newConfig, oldConfig))
            {
                string oldOldConfig = wrapperDir + "/wrapper.conf.old";
                if (File.Exists(oldOldConfig) && !TryDelete(oldOldConfig))
                    oldOldConfig = Path.Combine(".", "wrapper.conf" + Guid.NewGuid().ToString("N") + ".old.tmp");
                if (!TryRename(oldConfig, oldOldConfig))
                {
                    string error = "Unable to change property " + name + ": Could not move old config file " + oldConfig + ", so could not rename new config file " + newConfig + " over it (already tried without deleting.";
                    Logger.Error(typeof(WrapperConfig), error);
                    Console.Error.WriteLine(error);
                    return false;
                }
                if (!TryRename(newConfig, oldConfig))
                {
                    string error = "Unable to rename " + newConfig + " to " + oldConfig + " even after moving the old config file out of the way! Trying to restore previous config file so the node will start up...";
                    Logger.Error(typeof(WrapperConfig), error);
                    Console.Error.WriteLine(error);
                    if (!TryRename(oldOldConfig, oldConfig))
                    {
                        Console.Error.WriteLine("CATASTROPHIC UPDATE ERROR: Unable to rename backup copy of config file over the current config file, after failing to update config file! The node will not boot until you get a new wrapper.conf!\n" +
                                                "The old config file is saved in " + oldOldConfig + " and it should be renamed to wrapper.conf");
                        Environment.Exit(EXIT_BROKE_WRAPPER_CONF);
                    }
                }
            }
            overrides[name] = value;
            return true;
        }
    }

    private static bool TryRename(string from, string to)
    {
        try
        {
            // Like File.renameTo on Unix: replaces an existing target.
            File.Move(from, to, overwrite: !OperatingSystem.IsWindows());
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static bool TryDelete(string f)
    {
        try
        {
            File.Delete(f);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
