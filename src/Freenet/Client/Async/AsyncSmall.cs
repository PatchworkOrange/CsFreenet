using System.Globalization;
using Freenet.Compat;
using Freenet.Crypt;
using Freenet.Keys;
using Freenet.Node;
using Freenet.Support;
using Freenet.Support.IO;
using static Freenet.Client.InsertContext;

namespace Freenet.Client.Async;

/// <summary>
/// USK date hints: small SSKs published alongside a USK edition so fetchers can find a recent
/// edition by date (port of freenet.client.async.USKDateHint). The document names are part of
/// the network format.
/// </summary>
public class USKDateHint
{
    public sealed class Type : JavaEnum<Type>
    {
        private static readonly List<Type> values = [];

        public static readonly Type YEAR = new(0, nameof(YEAR));
        public static readonly Type MONTH = new(1, nameof(MONTH));
        public static readonly Type DAY = new(2, nameof(DAY));
        public static readonly Type WEEK = new(3, nameof(WEEK));

        private Type(int ordinal, string name) : base(ordinal, name) => values.Add(this);

        public static IReadOnlyList<Type> Values() => values;

        public bool AlwaysMorePreciseThan(Type type)
        {
            if (this == type) return false;
            if (this == DAY) return true; // Day beats everything.
            if (this == MONTH) return type == YEAR; // Month and week don't beat each other as they sometimes overlap.
            if (this == WEEK) return type == YEAR;
            return false; // everything beats year
        }
    }

    private readonly DateOnly dateUtc;

    internal USKDateHint(DateOnly dateUtc) => this.dateUtc = dateUtc;

    public static USKDateHint Now() => new(DateOnly.FromDateTime(DateTime.UtcNow));

    /// <summary>
    /// java.time WeekFields.of(Locale.US): weeks start on Sunday and week 1 is the week that
    /// contains January 1st (minimal days 1).
    /// </summary>
    private static DateOnly UsWeekStart(DateOnly d) => d.AddDays(-(int)d.DayOfWeek);

    private static (int weekYear, int week) UsWeek(DateOnly d)
    {
        int y = d.Year;
        DateOnly start = UsWeekStart(d);
        DateOnly nextYearWeek1 = UsWeekStart(new DateOnly(y + 1, 1, 1));
        int weekYear = start >= nextYearWeek1 ? y + 1 : y;
        DateOnly week1 = UsWeekStart(new DateOnly(weekYear, 1, 1));
        return (weekYear, (start.DayNumber - week1.DayNumber) / 7 + 1);
    }

    public string Get(Type type)
    {
        if (type == Type.WEEK)
        {
            var (wy, w) = UsWeek(dateUtc);
            return wy.ToString(CultureInfo.InvariantCulture) + "-WEEK-" + w.ToString(CultureInfo.InvariantCulture);
        }
        string s = dateUtc.Year.ToString(CultureInfo.InvariantCulture);
        if (type == Type.YEAR) return s;
        s += "-" + (dateUtc.Month - 1).ToString(CultureInfo.InvariantCulture); // zero-indexed month
        if (type == Type.MONTH) return s;
        return s + "-" + dateUtc.Day.ToString(CultureInfo.InvariantCulture);
    }

    public string GetData(long edition) => "HINT\n" + edition.ToString(CultureInfo.InvariantCulture) + "\n" + Get(Type.DAY) + "\n";

    public FreenetURI[] GetInsertURIs(InsertableUSK key) =>
        Type.Values().Select(type => key.GetInsertableSSK(GetDocName(key, type)).GetInsertURI()).ToArray();

    public ClientSSK[] GetRequestURIs(USK key) => Type.Values().Select(type => key.GetSSK(GetDocName(key, type))).ToArray();

    private string GetDocName(USK key, Type type) => key.siteName + "-DATEHINT-" + Get(type);
}

/// <summary>Decides whether to heal (re-insert) a block (port of freenet.client.async.HealingDecisionSupplier).</summary>
public class HealingDecisionSupplier
{
    private readonly Func<double> currentNodeLocation;
    private readonly Func<bool> isOpennetEnabled;
    private readonly Func<double> randomNumberSupplier;

    public HealingDecisionSupplier(Func<double> currentNodeLocation, Func<bool> isOpennetEnabled)
        : this(currentNodeLocation, isOpennetEnabled, NodeStarter.GetGlobalSecureRandom().NextDouble) { }

    internal HealingDecisionSupplier(Func<double> currentNodeLocation, Func<bool> isOpennetEnabled, Func<double> randomNumberSupplier)
    {
        this.currentNodeLocation = currentNodeLocation;
        this.isOpennetEnabled = isOpennetEnabled;
        this.randomNumberSupplier = randomNumberSupplier;
    }

    public bool ShouldHeal(double keyLocation)
    {
        // Darknet is safer against sybil attack, so we can heal fully.
        if (!isOpennetEnabled()) return true;
        return ShouldHealBlock(currentNodeLocation(), keyLocation, randomNumberSupplier());
    }

    private static bool ShouldHealBlock(double nodeLocation, double keyLocation, double randomBetweenZeroAndOne)
    {
        double distanceToNodeLocation = Location.Distance(nodeLocation, keyLocation);
        // If the key is inside "our" 20% of the keyspace, heal it with 50% probability
        // (specialised to our own location; 70% for short distance peers).
        if (distanceToNodeLocation < 0.1) return distanceToNodeLocation < Math.Pow(randomBetweenZeroAndOne, 4);
        // A long distance key: heal with 10% probability. 0 could amplify a keyspace takeover attack.
        return randomBetweenZeroAndOne > 0.9;
    }
}

/// <summary>Accumulates what we know about the compatibility mode of a download (port of freenet.client.async.CompatibilityAnalyser).</summary>
public class CompatibilityAnalyser
{
    internal CompatibilityMode min;
    internal CompatibilityMode max;
    internal byte[]? cryptoKey;
    internal bool dontCompress;
    internal bool definitive;

    public CompatibilityAnalyser()
    {
        min = CompatibilityMode.COMPAT_UNKNOWN;
        max = CompatibilityMode.COMPAT_UNKNOWN;
        dontCompress = true;
    }

    public void Merge(CompatibilityMode min, CompatibilityMode max, byte[]? cryptoKey, bool dontCompress, bool definitive)
    {
        if (this.definitive)
        {
            Logger.Warning(this, "merge() after definitive", new Exception("debug"));
            return;
        }
        if (definitive) this.definitive = true;
        if (!dontCompress) this.dontCompress = false;
        if (min.Ordinal() > this.min.Ordinal()) this.min = min;
        if (max.Ordinal() < this.max.Ordinal() || this.max == CompatibilityMode.COMPAT_UNKNOWN) this.max = max;
        if (this.cryptoKey == null) this.cryptoKey = cryptoKey;
        else if (cryptoKey != null && !this.cryptoKey.AsSpan().SequenceEqual(cryptoKey))
        {
            Logger.Error(this, "Two different crypto keys!");
            this.cryptoKey = null;
        }
    }

    public CompatibilityMode Min() => min;

    public CompatibilityMode Max() => max;

    public byte[]? GetCryptoKey() => cryptoKey;

    public bool DontCompress() => dontCompress;

    public bool Definitive() => definitive;

    public CompatibilityMode[] GetModes() => [Min(), Max()];

    internal const int VERSION = 2;

    public void WriteTo(IDataOutput dos)
    {
        dos.WriteInt(VERSION);
        dos.WriteShort(min.code);
        dos.WriteShort(max.code);
        if (cryptoKey == null) dos.WriteBoolean(false);
        else
        {
            dos.WriteBoolean(true);
            dos.Write(cryptoKey);
        }
        dos.WriteBoolean(dontCompress);
        dos.WriteBoolean(definitive);
    }

    /// <exception cref="StorageFormatException"/>
    public CompatibilityAnalyser(IDataInput dis)
    {
        int ver = dis.ReadInt();
        if (ver != VERSION) throw new StorageFormatException("Unknown version for CompatibilityAnalyser");
        try
        {
            min = CompatibilityMode.ByCode(dis.ReadShort());
            max = CompatibilityMode.ByCode(dis.ReadShort());
        }
        catch (Exception e) when (e is ArgumentException || e is KeyNotFoundException)
        {
            throw new StorageFormatException("Bad min value");
        }
        if (dis.ReadBoolean())
        {
            cryptoKey = new byte[32];
            dis.ReadFully(cryptoKey);
        }
        dontCompress = dis.ReadBoolean();
        definitive = dis.ReadBoolean();
    }
}

public class BinaryBlobFormatException : Exception
{
    public BinaryBlobFormatException(string message) : base(message) { }

    public BinaryBlobFormatException(string message, Exception cause) : base(message, cause) { }
}

/// <summary>
/// Binary blobs: a file of blocks (with keys) that makes a fetch reproducible offline (port of
/// freenet.client.async.BinaryBlob). The format is shared with fred.
/// </summary>
public static class BinaryBlob
{
    public const long BINARY_BLOB_MAGIC = 0x6d58249f72d67ed9L;
    public const short BINARY_BLOB_OVERALL_VERSION = 0;

    public static void WriteBinaryBlobHeader(IDataOutput binaryBlobStream)
    {
        binaryBlobStream.WriteLong(BINARY_BLOB_MAGIC);
        binaryBlobStream.WriteShort(BINARY_BLOB_OVERALL_VERSION);
    }

    public static void WriteKey(IDataOutput binaryBlobStream, IKeyBlock block, Key key)
    {
        byte[] keyData = key.GetKeyBytes();
        byte[] headers = block.GetRawHeaders();
        byte[] data = block.GetRawData();
        byte[]? pubkey = block.GetPubkeyBytes();
        WriteBlobHeader(binaryBlobStream, BLOB_BLOCK, BLOB_BLOCK_VERSION, 9 + keyData.Length + headers.Length + data.Length + (pubkey?.Length ?? 0));
        binaryBlobStream.WriteShort(block.GetKey().GetType());
        binaryBlobStream.WriteByte(keyData.Length);
        binaryBlobStream.WriteShort(headers.Length);
        binaryBlobStream.WriteShort(data.Length);
        binaryBlobStream.WriteShort(pubkey?.Length ?? 0);
        binaryBlobStream.Write(keyData);
        binaryBlobStream.Write(headers);
        binaryBlobStream.Write(data);
        if (pubkey != null) binaryBlobStream.Write(pubkey);
    }

    internal const short BLOB_BLOCK = 1;
    internal const short BLOB_BLOCK_VERSION = 0;
    internal const short BLOB_END = 2;
    internal const short BLOB_END_VERSION = 0;

    public const string MIME_TYPE = "application/x-freenet-binary-blob";

    internal static void WriteBlobHeader(IDataOutput binaryBlobStream, short type, short version, int length)
    {
        binaryBlobStream.WriteInt(length);
        binaryBlobStream.WriteShort(type);
        binaryBlobStream.WriteShort(version);
    }

    public static void WriteEndBlob(IDataOutput binaryBlobStream) => WriteBlobHeader(binaryBlobStream, BLOB_END, BLOB_END_VERSION, 0);

    /// <exception cref="BinaryBlobFormatException"/>
    public static void ReadBinaryBlob(DataInputStream dis, IBlockSet blocks, bool tolerant)
    {
        long magic = dis.ReadLong();
        if (magic != BINARY_BLOB_MAGIC) throw new BinaryBlobFormatException("Bad magic");
        short version = dis.ReadShort();
        if (version != BINARY_BLOB_OVERALL_VERSION) throw new BinaryBlobFormatException("Unknown overall version");
        while (true)
        {
            long blobLength;
            try
            {
                blobLength = dis.ReadInt() & 0xFFFFFFFFL;
            }
            catch (EOFException)
            {
                // End of file
                dis.Dispose();
                break;
            }
            short blobType = dis.ReadShort();
            short blobVer = dis.ReadShort();
            if (blobType == BLOB_END)
            {
                dis.Dispose();
                break;
            }
            if (blobType == BLOB_BLOCK)
            {
                // Even if tolerant, if we can't read a blob there probably isn't much we can do.
                if (blobVer != BLOB_BLOCK_VERSION) throw new BinaryBlobFormatException("Unknown block blob version");
                if (blobLength < 9) throw new BinaryBlobFormatException("Block blob too short");
                short keyType = dis.ReadShort();
                int keyLen = dis.ReadUnsignedByte();
                int headersLen = dis.ReadUnsignedShort();
                int dataLen = dis.ReadUnsignedShort();
                int pubkeyLen = dis.ReadUnsignedShort();
                int total = 9 + keyLen + headersLen + dataLen + pubkeyLen;
                if (blobLength != total)
                    throw new BinaryBlobFormatException("Binary blob not same length as data: blobLength=" + blobLength + " total=" + total);
                byte[] keyBytes = new byte[keyLen];
                byte[] headersBytes = new byte[headersLen];
                byte[] dataBytes = new byte[dataLen];
                byte[] pubkeyBytes = new byte[pubkeyLen];
                dis.ReadFully(keyBytes);
                dis.ReadFully(headersBytes);
                dis.ReadFully(dataBytes);
                dis.ReadFully(pubkeyBytes);
                IKeyBlock block;
                try
                {
                    block = Key.CreateBlock(keyType, keyBytes, headersBytes, dataBytes, pubkeyBytes);
                }
                catch (KeyVerifyException e)
                {
                    throw new BinaryBlobFormatException("Invalid key: " + e.Message, e);
                }
                blocks.Add(block);
            }
            else if (tolerant) FileUtil.SkipFully(dis, blobLength);
            else throw new BinaryBlobFormatException("Unknown blob type: " + blobType);
        }
    }
}

/// <summary>A simple in-memory BlockSet (port of freenet.client.async.SimpleBlockSet).</summary>
public class SimpleBlockSet : IBlockSet
{
    private readonly Dictionary<Key, IKeyBlock> blocksByKey = new();

    public void Add(IKeyBlock block)
    {
        lock (this) blocksByKey[block.GetKey()] = block;
    }

    public IKeyBlock? Get(Key key)
    {
        lock (this) return blocksByKey.GetValueOrDefault(key);
    }

    public ISet<Key> Keys()
    {
        lock (this) return new HashSet<Key>(blocksByKey.Keys);
    }

    public IClientKeyBlock? Get(ClientKey key)
    {
        IKeyBlock? block = Get(key.GetNodeKey(false));
        if (block == null) return null;
        try
        {
            return Key.CreateKeyBlock(key, block);
        }
        catch (KeyVerifyException e)
        {
            Logger.Error(this, "Caught decoding block with " + key + " : " + e, e);
            return null;
        }
    }
}
