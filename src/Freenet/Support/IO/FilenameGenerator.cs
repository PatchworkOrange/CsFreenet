using Freenet.Compat;

namespace Freenet.Support.IO;

/// <summary>
/// Generates random temp file names ("prefix" + hex id) in a directory, and can wipe old temp
/// files on startup. Converted from freenet.support.io.FilenameGenerator.
/// </summary>
public partial class FilenameGenerator
{
    private readonly JavaRandom random;
    private readonly string prefix;
    private readonly string tmpDir;

    private static volatile bool logMINOR;

    static FilenameGenerator()
    {
        Logger.RegisterLogThresholdCallback(new LogThresholdCallback(() => logMINOR = Logger.ShouldLog(LogLevel.MINOR, typeof(FilenameGenerator))));
    }

    /// <param name="wipeFiles">Delete existing files with the prefix in the directory.</param>
    /// <param name="dir">The directory (null for the system temp directory).</param>
    /// <param name="prefix">Filename prefix.</param>
    public FilenameGenerator(JavaRandom random, bool wipeFiles, string dir, string prefix)
    {
        this.random = random;
        this.prefix = prefix;
        tmpDir = FileUtil.GetCanonicalFile(dir ?? Path.GetTempPath());
        if (!Directory.Exists(tmpDir)) Directory.CreateDirectory(tmpDir);
        if (!Directory.Exists(tmpDir)) throw new IOException("Not a directory or cannot read/write: " + tmpDir);
        if (wipeFiles)
        {
            long wipedFiles = 0;
            long wipeableFiles = 0;
            long startWipe = Java.CurrentTimeMillis();
            string[] filenames = Directory.GetFileSystemEntries(tmpDir);
            for (int i = 0; i < filenames.Length; i++)
            {
                // (Java signalled the Tanuki wrapper here to extend the startup timeout.)
                if (i % 1024 == 0 && i > 0)
                    Console.Error.WriteLine("Deleted " + wipedFiles + " temp files (" + (i - wipeableFiles) + " non-temp files in temp dir)");
                string f = filenames[i];
                string name = Path.GetFileName(f);
                if ((Path.DirectorySeparatorChar == '\\' && name.ToLowerInvariant().StartsWith(prefix.ToLowerInvariant(), StringComparison.Ordinal)) ||
                    name.StartsWith(prefix, StringComparison.Ordinal))
                {
                    wipeableFiles++;
                    try { File.Delete(f); } catch (Exception) { }
                    if (File.Exists(f)) Console.Error.WriteLine("Unable to delete temporary file " + f + " - permissions problem?");
                    else wipedFiles++;
                }
            }
            long endWipe = Java.CurrentTimeMillis();
            Console.Error.WriteLine("Deleted " + wipedFiles + " of " + wipeableFiles + " temporary files (" + (filenames.Length - wipeableFiles) +
                                    " non-temp files in temp directory) in " + TimeUtil.FormatTime(endWipe - startWipe));
        }
    }

    /// <summary>Create a new, empty random temp file and return its id.</summary>
    public long MakeRandomFilename()
    {
        while (true)
        {
            long randomFilename = random.NextLong();
            if (randomFilename == -1) continue; // Disallowed as used for error reporting
            string ret = Path.Combine(tmpDir, prefix + Java.LongToHexString(randomFilename));
            try
            {
                using (new FileStream(ret, FileMode.CreateNew, FileAccess.Write)) { }
                if (logMINOR) Logger.Minor(this, "Made random filename: " + ret, new Exception("debug"));
                return randomFilename;
            }
            catch (IOException) when (File.Exists(ret))
            {
                // Collision; try again.
            }
        }
    }

    public string GetFilename(long id) => Path.Combine(tmpDir, prefix + Java.LongToHexString(id));

    public string MakeRandomFile() => GetFilename(MakeRandomFilename());

    public string GetDir() => tmpDir;

    /// <summary>getDir() as Java returns it (a File).</summary>
    public FileInfo GetDirFile() => new(tmpDir);

    protected bool Matches(string file) =>
        FileUtil.Equals(Path.GetDirectoryName(Path.GetFullPath(file)), tmpDir) && Path.GetFileName(file).StartsWith(prefix, StringComparison.Ordinal);

    /// <summary>Move the file to the canonical name for this id if it isn't there already.</summary>
    public string MaybeMove(string file, long id)
    {
        if (Matches(file)) return file;
        string newFile = GetFilename(id);
        Logger.Normal(this, "Moving tempfile " + file + " to " + newFile);
        if (FileUtil.MoveTo(file, newFile, false)) return newFile;
        Logger.Error(this, "Unable to move old temporary file " + file + " to " + newFile);
        return file;
    }
}
