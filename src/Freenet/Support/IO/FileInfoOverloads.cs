// java.io.File-typed overloads of hand-ported APIs that take path strings, for the translated
// code (which passes FileInfo wherever Java passes a File).
using System.Text;
using Freenet.Compat;
using Freenet.Support;
using Freenet.Support.IO;
using Freenet.Support.Api;

namespace Freenet.Support.IO
{
    public static partial class FileUtil
    {
        public static bool MoveTo(FileInfo orig, FileInfo dest) => MoveTo(orig.FullName, dest.FullName);

        public static bool MoveTo(FileInfo orig, FileInfo dest, bool overwrite) => MoveTo(orig.FullName, dest.FullName, overwrite);

        public static bool RenameTo(FileInfo orig, FileInfo dest) => MoveTo(orig.FullName, dest.FullName);

        public static bool SetOwnerRW(FileInfo f) => SetOwnerRW(f.FullName);

        public static bool SetOwnerRWX(FileInfo f) => SetOwnerRWX(f.FullName);

        public static bool RemoveAll(FileInfo wd) => RemoveAll(wd.FullName);

        public static bool SecureDeleteAll(FileInfo wd) => SecureDeleteAll(wd.FullName);

        public static void SecureDelete(FileInfo f) => SecureDelete(f.FullName);

        public static void SecureDelete(FileInfo f, JavaRandom random) => SecureDelete(f.FullName);

        public static bool IsParent(FileInfo poss, FileInfo filename) => IsParent(poss.FullName, filename.FullName);

        public static bool IsParent(FileInfo poss, string filename) => IsParent(poss.FullName, filename);

        public static FileInfo GetCanonicalFile(FileInfo f) => new(GetCanonicalFile(f.FullName));

        public static FileInfo CreateTempFile(string prefix, string suffix, FileInfo directory) => new(CreateTempFile(prefix, suffix, directory.FullName));

        public static StringBuilder ReadUTF(FileInfo file) => ReadUTF(file.FullName);

        public static StringBuilder ReadUTF(FileInfo file, long offset) => ReadUTF(file.FullName, offset);

        /// <summary>FileUtil.equals(File, File) (the translator spells it JEquals).</summary>
        public static bool JEquals(FileInfo? a, FileInfo? b) => a == null || b == null ? a == b : Equals(a.FullName, b.FullName);

        public static bool JEquals(string? a, FileInfo? b) => a == null || b == null ? (a == null && b == null) : Equals(a, b.FullName);
    }

    public partial class FileBucket
    {
        public FileBucket(FileInfo file, bool readOnly, bool createFileOnly, bool deleteOnExit, bool deleteOnFree)
            : this(file.FullName, readOnly, createFileOnly, deleteOnExit, deleteOnFree) { }
    }

    public partial class PersistentTempBucketFactory
    {
        public PersistentTempBucketFactory(FileInfo dir, string prefix, Freenet.Crypt.RandomSource strongPRNG, JavaRandom weakPRNG, bool encrypt)
            : this(dir.FullName, prefix, strongPRNG, weakPRNG, encrypt) { }
    }

    public partial class DiskSpaceCheckingRandomAccessBufferFactory
    {
        public DiskSpaceCheckingRandomAccessBufferFactory(ILockableRandomAccessBufferFactory underlying, FileInfo dir, long minDiskSpace)
            : this(underlying, dir.FullName, minDiskSpace) { }
    }

    public partial class FileRandomAccessBuffer
    {
        /// <summary>new FileRandomAccessBuffer(File, boolean readOnly): the file's current length.</summary>
        public FileRandomAccessBuffer(FileInfo file, bool readOnly)
            : this(file.FullName, new FileInfo(file.FullName).Length, readOnly) { }

        public FileRandomAccessBuffer(FileInfo file, long length, bool readOnly) : this(file.FullName, length, readOnly) { }
    }

}

namespace Freenet.Support
{
    public partial class SimpleFieldSet
    {
        public static SimpleFieldSet ReadFrom(FileInfo f, bool allowMultiple, bool shortLived) => ReadFrom(f.FullName, allowMultiple, shortLived);
    }
}

namespace Freenet.Crypt
{
    public partial class Yarrow
    {
        public Yarrow(FileInfo seed) : this(seed.FullName) { }

        public Yarrow(FileInfo seed, string digest, string cipher, bool updateSeed, bool canBlock)
            : this(seed.FullName, digest, cipher, updateSeed, canBlock) { }
    }
}

namespace Freenet.Node
{
    public partial class MasterKeys
    {
        public void ChangePassword(FileInfo masterKeysFile, string newPassword, JavaRandom hardRandom) => ChangePassword(masterKeysFile.FullName, newPassword, hardRandom);

        public static void KillMasterKeys(FileInfo masterKeysFile) => KillMasterKeys(masterKeysFile.FullName);

        public static MasterKeys Read(FileInfo? masterKeysFile, JavaRandom hardRandom, string password) => Read(masterKeysFile?.FullName, hardRandom, password);

        public static MasterKeys JRead(FileInfo? masterKeysFile, JavaRandom hardRandom, string password) => Read(masterKeysFile?.FullName, hardRandom, password);
    }
}

namespace Freenet.L10n
{
    public partial class NodeL10n
    {
        public NodeL10n(BaseL10n.LANGUAGE lang, FileInfo overrideDir) : this(lang, overrideDir.FullName) { }
    }
}
