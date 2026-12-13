using Freenet.Compat;
using Freenet.Crypt;
using Freenet.Support.Api;

namespace Freenet.Support.IO;

/// <summary>
/// Handles persistent temp files: creates them (optionally encrypted), keeps track of which files
/// are in use after a restart (deleting the rest once init completes), and delays freeing until
/// after the next commit. Converted from freenet.support.io.PersistentTempBucketFactory.
/// </summary>
public partial class PersistentTempBucketFactory : IBucketFactory, IPersistentFileTracker
{
    /// <summary>Original contents of the directory: files are removed as they are registered; whatever remains when init completes is deleted.</summary>
    private HashSet<string> originalFiles;

    /// <summary>Filename generator.</summary>
    public readonly FilenameGenerator fg;

    private readonly RandomSource strongPRNG;
    private readonly JavaRandom weakPRNG;

    /// <summary>Buckets to free.</summary>
    private readonly List<IDelayedFree> bucketsToFree;

    private readonly object encryptLock = new();

    /// <summary>Should we encrypt temporary files?</summary>
    private bool encrypt;

    private MasterSecret secret;
    private IDiskSpaceChecker checker;
    private long commitID;

    /// <summary>CHKBlock.DATA_LENGTH.</summary>
    internal const int BLOB_SIZE = 32768;

    private static volatile bool logMINOR;

    static PersistentTempBucketFactory()
    {
        Logger.RegisterLogThresholdCallback(new LogThresholdCallback(() => logMINOR = Logger.ShouldLog(LogLevel.MINOR, typeof(PersistentTempBucketFactory))));
    }

    public PersistentTempBucketFactory(string dir, string prefix, RandomSource strongPRNG, JavaRandom weakPRNG, bool encrypt)
    {
        this.strongPRNG = strongPRNG;
        this.weakPRNG = weakPRNG;
        this.encrypt = encrypt;
        fg = new FilenameGenerator(weakPRNG, false, dir, prefix);
        if (!Directory.Exists(dir))
        {
            try { Directory.CreateDirectory(dir); } catch (Exception) { }
            if (!Directory.Exists(dir)) throw new IOException("Directory does not exist and cannot be created: " + dir);
        }
        originalFiles = [];
        foreach (string f0 in Directory.GetFiles(dir))
        {
            if (!Path.GetFileName(f0).StartsWith(prefix, StringComparison.Ordinal)) continue;
            string f = FileUtil.GetCanonicalFile(f0);
            if (logMINOR) Logger.Minor(this, "Found " + f);
            originalFiles.Add(f);
        }
        bucketsToFree = [];
        commitID = 1; // Must start > 0.
    }

    public void SetDiskSpaceChecker(IDiskSpaceChecker checker) => this.checker = checker;

    public void SetMasterSecret(MasterSecret secret)
    {
        lock (encryptLock) this.secret = secret;
    }

    /// <summary>Notify the bucket factory that a file is a temporary file, and not to be deleted.</summary>
    public void Register(string file)
    {
        lock (this)
        {
            if (originalFiles == null) throw new InvalidOperationException("completed Init has already been called!");
            file = FileUtil.GetCanonicalFile(file);
            if (logMINOR) Logger.Minor(this, "Preserving " + file, new Exception("debug"));
            if (!originalFiles.Remove(file)) Logger.Error(this, "Preserving " + file + " but it wasn't found!", new Exception("error"));
        }
    }

    /// <summary>Deletes any old temp files still unclaimed.</summary>
    public void CompletedInit()
    {
        lock (this)
        {
            if (originalFiles == null)
            {
                Logger.Error(this, "Completed init called twice", new Exception("error"));
                return;
            }
            foreach (string f in originalFiles)
            {
                if (Logger.ShouldLog(LogLevel.MINOR, this)) Logger.Minor(this, "Deleting old tempfile " + f);
                JavaFile.Delete(f);
            }
            originalFiles = null;
        }
    }

    public IRandomAccessBucket MakeBucket(long size)
    {
        IRandomAccessBucket rawBucket = new PersistentTempFileBucket(fg.MakeRandomFilename(), fg, this);
        lock (encryptLock)
        {
            if (encrypt)
            {
                rawBucket = new PaddedRandomAccessBucket(rawBucket);
                rawBucket = new EncryptedRandomAccessBucket(TempBucketFactory.CRYPT_TYPE, rawBucket, secret);
            }
        }
        return new DelayedFreeRandomAccessBucket(this, rawBucket);
    }

    /// <summary>Free an allocated bucket, but only after the change has been written to disk.</summary>
    public void DelayedFree(IDelayedFree b, long createdCommitID)
    {
        lock (this)
        {
            if (createdCommitID != commitID)
            {
                bucketsToFree.Add(b);
                return;
            }
        }
        // Created and freed in the same commit: can free immediately.
        b.RealFree();
    }

    /// <summary>The buckets to free after the commit (null if none); also starts a new commit.</summary>
    public IDelayedFree[] GrabBucketsToFree()
    {
        lock (this)
        {
            if (bucketsToFree.Count == 0) return null;
            IDelayedFree[] buckets = bucketsToFree.ToArray();
            bucketsToFree.Clear();
            commitID++;
            return buckets;
        }
    }

    public long CommitID()
    {
        lock (this) return commitID;
    }

    public string GetDir() => fg.GetDir();

    public FilenameGenerator GetGenerator() => fg;

    public bool IsEncrypting()
    {
        lock (encryptLock) return encrypt;
    }

    public void SetEncryption(bool encrypt)
    {
        lock (encryptLock) this.encrypt = encrypt;
    }

    public void FinishDelayedFree(IDelayedFree[] buckets)
    {
        if (buckets == null) return;
        foreach (IDelayedFree bucket in buckets)
        {
            try
            {
                if (bucket.ToFree()) bucket.RealFree();
            }
            catch (Exception t)
            {
                Logger.Error(this, "Caught " + t + " freeing bucket " + bucket + " after transaction commit", t);
            }
        }
    }

    public bool CheckDiskSpace(string file, int toWrite, int bufferSize) => checker.CheckDiskSpace(file, toWrite, bufferSize);
}
