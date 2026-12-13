using Freenet.Config;
using Freenet.L10n;
using Freenet.Support.Api;

namespace Freenet.Node;

/// <summary>A directory the node uses (run, store, user data, ...), set from the config.</summary>
public class ProgramDirectory
{
    protected internal string? dir;
    protected readonly HashSet<string> files = [];
    private readonly StringCallback callback;
    private readonly string? moveErrMsg;
    private static int sortOrder;

    public static int NextOrder() => Interlocked.Increment(ref sortOrder) - 1;

    public ProgramDirectory() : this(null) { }

    public ProgramDirectory(string? moveErrMsg)
    {
        this.moveErrMsg = moveErrMsg;
        callback = moveErrMsg != null ? new RWDirectoryCallback(this) : new DirectoryCallback(this);
    }

    /// <summary>Sets the directory, creating it if needed. Moving it once set is not supported.</summary>
    public void Move(string file)
    {
        if (dir != null && !SamePath(file, dir)) throw new IOException("move not implemented");
        if (!Directory.Exists(file))
        {
            try
            {
                Directory.CreateDirectory(file);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                throw new IOException("Could not find or make a directory called: " + L10n(file));
            }
        }
        dir = file;
    }

    // java.io.File.equals compares the abstract paths.
    private static bool SamePath(string a, string b) =>
        string.Equals(a, b, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

    public StringCallback GetStringCallback() => callback;

    public class DirectoryCallback : StringCallback
    {
        protected readonly ProgramDirectory owner;

        public DirectoryCallback(ProgramDirectory owner)
        {
            this.owner = owner;
        }

        public override string Get() => owner.dir!;

        public override void Set(string val)
        {
            if (owner.dir == null)
            {
                owner.dir = val;
                return;
            }
            if (SamePath(owner.dir, val)) return;
            throw new InvalidConfigValueException("Moving program directory on the fly not supported at present");
        }

        public override bool IsReadOnly() => true;
    }

    public class RWDirectoryCallback : DirectoryCallback
    {
        public RWDirectoryCallback(ProgramDirectory owner) : base(owner) { }

        public override void Set(string val)
        {
            if (owner.dir == null)
            {
                owner.dir = val;
                return;
            }
            if (SamePath(owner.dir, val)) return;
            if (!Directory.Exists(val))
            {
                try
                {
                    Directory.CreateDirectory(val);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    throw new InvalidConfigValueException(L10n(owner.moveErrMsg!));
                }
            }
            owner.dir = val;
        }

        public override bool IsReadOnly() => false;
    }

    /// <summary>A file in this directory.</summary>
    public FileInfo File(string @base)
    {
        lock (files) files.Add(@base);
        return new FileInfo(dir == null ? @base : Path.Combine(dir, @base));
    }

    /// <summary>The directory (null if unset), as Java's File.</summary>
    public FileInfo? Dir() => dir == null ? null : new FileInfo(dir);

    /// <summary>The directory path (null if unset).</summary>
    public string? DirPath() => dir;

    private static string L10n(string key) => NodeL10n.GetBase().GetString(key);
}
