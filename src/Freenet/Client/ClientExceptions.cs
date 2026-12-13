using System.Text;
using Freenet.Client.Async;
using Freenet.Client.Filter;
using Freenet.Compat;
using Freenet.Keys;
using Freenet.L10n;
using Freenet.Node;
using Freenet.Support;
using Freenet.Support.IO;

namespace Freenet.Client;

public class MetadataParseException : Exception
{
    public MetadataParseException(string message) : base(message) { }

    public MetadataParseException(string message, Exception cause) : base(message, cause) { }
}

/// <summary>Thrown when metadata can't be written because some sub-metadata is too big and must be inserted separately first.</summary>
public class MetadataUnresolvedException : Exception
{
    public readonly Metadata[] mustResolve;

    public MetadataUnresolvedException(Metadata[] mustResolve, string message) : base(message)
    {
        this.mustResolve = mustResolve;
    }
}

public class ArchiveFailureException : Exception
{
    public const string TOO_MANY_LEVELS = "Too many archive levels";
    public const string ARCHIVE_LOOP_DETECTED = "Archive loop detected";

    public ArchiveFailureException(string message) : base(message) { }

    public ArchiveFailureException(string message, Exception e) : base(message, e) { }
}

public class ArchiveRestartException : Exception
{
    public ArchiveRestartException(string msg) : base(msg) { }
}

/// <summary>An insert failed.</summary>
public class InsertException : Exception
{
    public sealed class InsertExceptionMode : JavaEnum<InsertExceptionMode>
    {
        private static readonly Dictionary<int, InsertExceptionMode> modes = new();
        private static readonly List<InsertExceptionMode> all = new();

        public static readonly InsertExceptionMode INVALID_URI = new(1, nameof(INVALID_URI));
        public static readonly InsertExceptionMode BUCKET_ERROR = new(2, nameof(BUCKET_ERROR));
        public static readonly InsertExceptionMode INTERNAL_ERROR = new(3, nameof(INTERNAL_ERROR));
        public static readonly InsertExceptionMode REJECTED_OVERLOAD = new(4, nameof(REJECTED_OVERLOAD));
        public static readonly InsertExceptionMode ROUTE_NOT_FOUND = new(5, nameof(ROUTE_NOT_FOUND));
        public static readonly InsertExceptionMode FATAL_ERRORS_IN_BLOCKS = new(6, nameof(FATAL_ERRORS_IN_BLOCKS));
        public static readonly InsertExceptionMode TOO_MANY_RETRIES_IN_BLOCKS = new(7, nameof(TOO_MANY_RETRIES_IN_BLOCKS));
        public static readonly InsertExceptionMode ROUTE_REALLY_NOT_FOUND = new(8, nameof(ROUTE_REALLY_NOT_FOUND));
        public static readonly InsertExceptionMode COLLISION = new(9, nameof(COLLISION));
        public static readonly InsertExceptionMode CANCELLED = new(10, nameof(CANCELLED));
        public static readonly InsertExceptionMode META_STRINGS_NOT_SUPPORTED = new(11, nameof(META_STRINGS_NOT_SUPPORTED));
        public static readonly InsertExceptionMode BINARY_BLOB_FORMAT_ERROR = new(12, nameof(BINARY_BLOB_FORMAT_ERROR));
        public static readonly InsertExceptionMode TOO_MANY_FILES = new(13, nameof(TOO_MANY_FILES));
        public static readonly InsertExceptionMode TOO_BIG = new(14, nameof(TOO_BIG));

        public readonly int code;

        private InsertExceptionMode(int code, string name) : base(code - 1, name)
        {
            this.code = code;
            if (code < 0 || code >= UPPER_LIMIT_ERROR_CODE) throw new ArgumentException("bad code");
            if (modes.ContainsKey(code)) throw new ArgumentException("duplicate code");
            modes[code] = this;
            all.Add(this);
        }

        public static InsertExceptionMode GetByCode(int code) => modes.TryGetValue(code, out var m) ? m : throw new ArgumentException("No such code " + code);

        public static InsertExceptionMode[] Values() => all.ToArray();
    }

    public const int UPPER_LIMIT_ERROR_CODE = 1024;

    public readonly InsertExceptionMode mode;
    public FailureCodeTracker? errorCodes;
    public FreenetURI? uri;
    public readonly string? extra;

    private static volatile bool logMINOR;

    static InsertException()
    {
        Logger.RegisterLogThresholdCallback(new LogThresholdCallback(() => logMINOR = Logger.ShouldLog(LogLevel.MINOR, typeof(InsertException))));
    }

    public InsertExceptionMode GetMode() => mode;

    private void LogCreation(object? detail)
    {
        if (mode == InsertExceptionMode.INTERNAL_ERROR) Logger.Error(this, "Internal error: " + this);
        else if (logMINOR) Logger.Minor(this, "Creating InsertException: " + GetMessage(mode) + (detail != null ? ": " + detail : ""), this);
    }

    public InsertException(InsertExceptionMode m, string? msg, FreenetURI? expectedURI) : base(GetMessage(m) + ": " + msg)
    {
        extra = msg;
        mode = m;
        uri = expectedURI;
        LogCreation(msg);
    }

    public InsertException(InsertExceptionMode m, FreenetURI? expectedURI) : base(GetMessage(m))
    {
        mode = m;
        uri = expectedURI;
        LogCreation(null);
    }

    public InsertException(InsertExceptionMode mode, Exception e, FreenetURI? expectedURI) : base(GetMessage(mode) + ": " + e.Message, e)
    {
        extra = e.Message;
        this.mode = mode;
        uri = expectedURI;
        LogCreation(e);
    }

    public InsertException(InsertExceptionMode mode, string message, Exception e, FreenetURI? expectedURI) : base(GetMessage(mode) + ": " + message + ": " + e.Message, e)
    {
        extra = e.Message;
        this.mode = mode;
        uri = expectedURI;
        LogCreation(e);
    }

    public InsertException(InsertExceptionMode mode, FailureCodeTracker? errorCodes, FreenetURI? expectedURI) : base(GetMessage(mode))
    {
        this.mode = mode;
        this.errorCodes = errorCodes;
        uri = expectedURI;
        LogCreation(null);
    }

    public InsertException(InsertExceptionMode mode, string? message, FailureCodeTracker? errorCodes, FreenetURI? expectedURI)
        : base(message == null ? GetMessage(mode) : GetMessage(mode) + ": " + message)
    {
        extra = message;
        this.mode = mode;
        this.errorCodes = errorCodes;
        uri = expectedURI;
        LogCreation(null);
    }

    public InsertException(InsertExceptionMode mode) : base(GetMessage(mode))
    {
        this.mode = mode;
        LogCreation(null);
    }

    public InsertException(InsertException e) : base(e.Message)
    {
        extra = e.extra;
        mode = e.mode;
        errorCodes = e.errorCodes?.Clone();
        uri = e.uri;
    }

    public InsertException(TooManyFilesInsertException e) : this(InsertExceptionMode.TOO_MANY_FILES, (string?)null, (FreenetURI?)null) { }

    public static InsertException ConstructFrom(LowLevelPutException e)
    {
        switch (e.code)
        {
            case LowLevelPutException.COLLISION: return new InsertException(InsertExceptionMode.COLLISION);
            case LowLevelPutException.INTERNAL_ERROR: return new InsertException(InsertExceptionMode.INTERNAL_ERROR);
            case LowLevelPutException.REJECTED_OVERLOAD: return new InsertException(InsertExceptionMode.REJECTED_OVERLOAD);
            case LowLevelPutException.ROUTE_NOT_FOUND: return new InsertException(InsertExceptionMode.ROUTE_NOT_FOUND);
            case LowLevelPutException.ROUTE_REALLY_NOT_FOUND: return new InsertException(InsertExceptionMode.ROUTE_REALLY_NOT_FOUND);
            default:
                Logger.Error(typeof(InsertException), "Unknown LowLevelPutException: " + e + " code " + e.code, new Exception("error"));
                return new InsertException(InsertExceptionMode.INTERNAL_ERROR, "Unknown error " + e.code, (FreenetURI?)null);
        }
    }

    public static string GetMessage(InsertExceptionMode mode) =>
        NodeL10n.GetBase().GetString("InsertException.longError." + mode.code) ?? "Unknown error " + mode;

    public static string GetShortMessage(InsertExceptionMode mode) =>
        NodeL10n.GetBase().GetString("InsertException.shortError." + mode.code) ?? "Unknown error " + mode;

    public bool IsFatal() => IsFatal(mode);

    public static bool IsFatal(InsertExceptionMode mode)
    {
        if (mode == InsertExceptionMode.INVALID_URI || mode == InsertExceptionMode.FATAL_ERRORS_IN_BLOCKS || mode == InsertExceptionMode.COLLISION ||
            mode == InsertExceptionMode.CANCELLED || mode == InsertExceptionMode.META_STRINGS_NOT_SUPPORTED ||
            mode == InsertExceptionMode.BINARY_BLOB_FORMAT_ERROR || mode == InsertExceptionMode.TOO_BIG ||
            mode == InsertExceptionMode.BUCKET_ERROR || mode == InsertExceptionMode.INTERNAL_ERROR) // maybe; no point retrying
            return true;
        if (mode == InsertExceptionMode.REJECTED_OVERLOAD || mode == InsertExceptionMode.TOO_MANY_RETRIES_IN_BLOCKS ||
            mode == InsertExceptionMode.ROUTE_NOT_FOUND || mode == InsertExceptionMode.ROUTE_REALLY_NOT_FOUND)
            return false;
        Logger.Error(typeof(InsertException), "Error unknown to isFatal(): " + GetMessage(mode));
        return false;
    }

    public static InsertException? Construct(FailureCodeTracker? errors)
    {
        if (errors == null || errors.IsEmpty()) return null;
        if (errors.IsOneCodeOnly()) return new InsertException(errors.GetFirstCodeInsert());
        InsertExceptionMode mode = errors.IsFatal(true) ? InsertExceptionMode.FATAL_ERRORS_IN_BLOCKS : InsertExceptionMode.TOO_MANY_RETRIES_IN_BLOCKS;
        return new InsertException(mode, errors, (FreenetURI?)null);
    }

    public InsertException Clone() => new(this);
}

/// <summary>A fetch failed.</summary>
public class FetchException : Exception
{
    public sealed class FetchExceptionMode : JavaEnum<FetchExceptionMode>
    {
        private static readonly Dictionary<int, FetchExceptionMode> modes = new();
        private static readonly List<FetchExceptionMode> all = new();
        internal static int MAX_ERROR_CODE;

        [Obsolete("not used")] public static readonly FetchExceptionMode TOO_DEEP_ARCHIVE_RECURSION = new(1, nameof(TOO_DEEP_ARCHIVE_RECURSION));
        [Obsolete("not used")] public static readonly FetchExceptionMode UNKNOWN_SPLITFILE_METADATA = new(2, nameof(UNKNOWN_SPLITFILE_METADATA));
        public static readonly FetchExceptionMode UNKNOWN_METADATA = new(3, nameof(UNKNOWN_METADATA));
        public static readonly FetchExceptionMode INVALID_METADATA = new(4, nameof(INVALID_METADATA));
        public static readonly FetchExceptionMode ARCHIVE_FAILURE = new(5, nameof(ARCHIVE_FAILURE));
        public static readonly FetchExceptionMode BLOCK_DECODE_ERROR = new(6, nameof(BLOCK_DECODE_ERROR));
        [Obsolete("not used")] public static readonly FetchExceptionMode TOO_MANY_METADATA_LEVELS = new(7, nameof(TOO_MANY_METADATA_LEVELS));
        public static readonly FetchExceptionMode TOO_MANY_ARCHIVE_RESTARTS = new(8, nameof(TOO_MANY_ARCHIVE_RESTARTS));
        public static readonly FetchExceptionMode TOO_MUCH_RECURSION = new(9, nameof(TOO_MUCH_RECURSION));
        public static readonly FetchExceptionMode NOT_IN_ARCHIVE = new(10, nameof(NOT_IN_ARCHIVE));
        public static readonly FetchExceptionMode TOO_MANY_PATH_COMPONENTS = new(11, nameof(TOO_MANY_PATH_COMPONENTS));
        public static readonly FetchExceptionMode BUCKET_ERROR = new(12, nameof(BUCKET_ERROR));
        public static readonly FetchExceptionMode DATA_NOT_FOUND = new(13, nameof(DATA_NOT_FOUND));
        public static readonly FetchExceptionMode ROUTE_NOT_FOUND = new(14, nameof(ROUTE_NOT_FOUND));
        public static readonly FetchExceptionMode REJECTED_OVERLOAD = new(15, nameof(REJECTED_OVERLOAD));
        [Obsolete("not used")] public static readonly FetchExceptionMode TOO_MANY_REDIRECTS = new(16, nameof(TOO_MANY_REDIRECTS));
        public static readonly FetchExceptionMode INTERNAL_ERROR = new(17, nameof(INTERNAL_ERROR));
        public static readonly FetchExceptionMode TRANSFER_FAILED = new(18, nameof(TRANSFER_FAILED));
        public static readonly FetchExceptionMode SPLITFILE_ERROR = new(19, nameof(SPLITFILE_ERROR));
        public static readonly FetchExceptionMode INVALID_URI = new(20, nameof(INVALID_URI));
        public static readonly FetchExceptionMode TOO_BIG = new(21, nameof(TOO_BIG));
        public static readonly FetchExceptionMode TOO_BIG_METADATA = new(22, nameof(TOO_BIG_METADATA));
        public static readonly FetchExceptionMode TOO_MANY_BLOCKS_PER_SEGMENT = new(23, nameof(TOO_MANY_BLOCKS_PER_SEGMENT));
        public static readonly FetchExceptionMode NOT_ENOUGH_PATH_COMPONENTS = new(24, nameof(NOT_ENOUGH_PATH_COMPONENTS));
        public static readonly FetchExceptionMode CANCELLED = new(25, nameof(CANCELLED));
        public static readonly FetchExceptionMode ARCHIVE_RESTART = new(26, nameof(ARCHIVE_RESTART));
        public static readonly FetchExceptionMode PERMANENT_REDIRECT = new(27, nameof(PERMANENT_REDIRECT));
        public static readonly FetchExceptionMode ALL_DATA_NOT_FOUND = new(28, nameof(ALL_DATA_NOT_FOUND));
        public static readonly FetchExceptionMode WRONG_MIME_TYPE = new(29, nameof(WRONG_MIME_TYPE));
        public static readonly FetchExceptionMode RECENTLY_FAILED = new(30, nameof(RECENTLY_FAILED));
        public static readonly FetchExceptionMode CONTENT_VALIDATION_FAILED = new(31, nameof(CONTENT_VALIDATION_FAILED));
        public static readonly FetchExceptionMode CONTENT_VALIDATION_UNKNOWN_MIME = new(32, nameof(CONTENT_VALIDATION_UNKNOWN_MIME));
        public static readonly FetchExceptionMode CONTENT_VALIDATION_BAD_MIME = new(33, nameof(CONTENT_VALIDATION_BAD_MIME));
        public static readonly FetchExceptionMode CONTENT_HASH_FAILED = new(34, nameof(CONTENT_HASH_FAILED));
        public static readonly FetchExceptionMode SPLITFILE_DECODE_ERROR = new(35, nameof(SPLITFILE_DECODE_ERROR));
        public static readonly FetchExceptionMode MIME_INCOMPATIBLE_WITH_EXTENSION = new(36, nameof(MIME_INCOMPATIBLE_WITH_EXTENSION));
        public static readonly FetchExceptionMode NOT_ENOUGH_DISK_SPACE = new(37, nameof(NOT_ENOUGH_DISK_SPACE));

        public readonly int code;

        private FetchExceptionMode(int code, string name) : base(code - 1, name)
        {
            this.code = code;
            if (code < 0 || code >= UPPER_LIMIT_ERROR_CODE) throw new ArgumentException("bad code");
            if (modes.ContainsKey(code)) throw new ArgumentException("duplicate code");
            modes[code] = this;
            all.Add(this);
            if (code > MAX_ERROR_CODE) MAX_ERROR_CODE = code;
        }

        public static FetchExceptionMode GetByCode(int code) => modes.TryGetValue(code, out var m) ? m : throw new ArgumentException("No such code " + code);

        public static FetchExceptionMode[] Values() => all.ToArray();
    }

    public const int UPPER_LIMIT_ERROR_CODE = 1024;

    private static volatile bool logMINOR;

    static FetchException()
    {
        Logger.RegisterLogThresholdCallback(new LogThresholdCallback(() => logMINOR = Logger.ShouldLog(LogLevel.MINOR, typeof(FetchException))));
    }

    public readonly FetchExceptionMode mode;
    public readonly FreenetURI? newURI;
    public long expectedSize;
    internal string? expectedMimeType;
    internal bool finalizedSizeAndMimeType;
    public readonly FailureCodeTracker? errorCodes;
    public readonly string? extraMessage;

    public string? GetExpectedMimeType() => expectedMimeType;

    public bool FinalizedSize() => finalizedSizeAndMimeType;

    public FetchExceptionMode GetMode() => mode;

    private void LogCreation()
    {
        if (mode == FetchExceptionMode.INTERNAL_ERROR) Logger.Error(this, "Internal error: " + this);
        else if (logMINOR) Logger.Minor(this, "FetchException(" + GetMessage(mode) + ')', this);
    }

    public FetchException(FetchExceptionMode m) : base(GetMessage(m))
    {
        mode = m;
        expectedSize = -1;
        LogCreation();
    }

    public FetchException(FetchExceptionMode m, long expectedSize, bool finalizedSize, string? expectedMimeType) : this(m, expectedSize, finalizedSize, expectedMimeType, null) { }

    public FetchException(FetchExceptionMode m, long expectedSize, bool finalizedSize, string? expectedMimeType, FreenetURI? uri) : base(GetMessage(m))
    {
        finalizedSizeAndMimeType = finalizedSize;
        mode = m;
        newURI = uri;
        this.expectedSize = expectedSize;
        this.expectedMimeType = expectedMimeType;
        LogCreation();
    }

    public FetchException(MetadataParseException e) : base(GetMessage(FetchExceptionMode.INVALID_METADATA) + ": " + e.Message, e)
    {
        extraMessage = e.Message;
        mode = FetchExceptionMode.INVALID_METADATA;
        expectedSize = -1;
        LogCreation();
    }

    public FetchException(ArchiveFailureException e) : base(GetMessage(FetchExceptionMode.ARCHIVE_FAILURE) + ": " + e.Message, e)
    {
        extraMessage = e.Message;
        mode = FetchExceptionMode.ARCHIVE_FAILURE;
        expectedSize = -1;
        LogCreation();
    }

    /// <summary>As in Java, the mode is ARCHIVE_FAILURE though the message is ARCHIVE_RESTART's.</summary>
    public FetchException(ArchiveRestartException e) : base(GetMessage(FetchExceptionMode.ARCHIVE_RESTART) + ": " + e.Message, e)
    {
        extraMessage = e.Message;
        mode = FetchExceptionMode.ARCHIVE_FAILURE;
        expectedSize = -1;
        LogCreation();
    }

    public FetchException(FetchExceptionMode mode, Exception t) : base(GetMessage(mode) + ": " + t.Message, t)
    {
        extraMessage = t.Message;
        this.mode = mode;
        expectedSize = -1;
        LogCreation();
    }

    public FetchException(FetchExceptionMode mode, string reason, Exception t) : base(reason + " : " + GetMessage(mode) + ": " + t.Message, t)
    {
        extraMessage = t.Message;
        this.mode = mode;
        expectedSize = -1;
        LogCreation();
    }

    public FetchException(FetchExceptionMode mode, long expectedSize, string reason, Exception t, string? expectedMimeType)
        : base(reason + " : " + GetMessage(mode) + ": " + t.Message, t)
    {
        extraMessage = t.Message;
        this.mode = mode;
        this.expectedSize = expectedSize;
        this.expectedMimeType = expectedMimeType;
        LogCreation();
    }

    public FetchException(long expectedSize, DataFilterException t, string? expectedMimeType)
        : base(GetMessage(FetchExceptionMode.CONTENT_VALIDATION_FAILED) + " " + NodeL10n.GetBase().GetString("FetchException.unsafeContentDetails") + " " + t.Message, t)
    {
        extraMessage = t.Message;
        mode = FetchExceptionMode.CONTENT_VALIDATION_FAILED;
        this.expectedSize = expectedSize;
        this.expectedMimeType = expectedMimeType;
        LogCreation();
    }

    public FetchException(FetchExceptionMode mode, long expectedSize, Exception t, string? expectedMimeType) : base(GetMessage(mode) + ": " + t.Message, t)
    {
        extraMessage = t.Message;
        this.mode = mode;
        this.expectedSize = expectedSize;
        this.expectedMimeType = expectedMimeType;
        LogCreation();
    }

    public FetchException(FetchExceptionMode mode, FailureCodeTracker errorCodes) : base(GetMessage(mode))
    {
        if (errorCodes.IsEmpty()) Logger.Error(this, "Failing with no error codes?!", new Exception("error"));
        this.mode = mode;
        this.errorCodes = errorCodes;
        expectedSize = -1;
        LogCreation();
    }

    public FetchException(FetchExceptionMode mode, FailureCodeTracker errorCodes, string msg) : base(GetMessage(mode) + ": " + msg)
    {
        if (errorCodes.IsEmpty()) Logger.Error(this, "Failing with no error codes?!", new Exception("error"));
        extraMessage = msg;
        this.mode = mode;
        this.errorCodes = errorCodes;
        expectedSize = -1;
        LogCreation();
    }

    public FetchException(FetchExceptionMode mode, string msg) : base(GetMessage(mode) + ": " + msg)
    {
        extraMessage = msg;
        this.mode = mode;
        expectedSize = -1;
        LogCreation();
    }

    public FetchException(FetchExceptionMode mode, FreenetURI newURI) : base(GetMessage(mode))
    {
        this.mode = mode;
        this.newURI = newURI;
        expectedSize = -1;
        LogCreation();
    }

    public FetchException(FetchExceptionMode mode, string msg, FreenetURI uri) : base(GetMessage(mode) + ": " + msg)
    {
        extraMessage = msg;
        this.mode = mode;
        newURI = uri;
        expectedSize = -1;
        LogCreation();
    }

    public FetchException(FetchException e, FetchExceptionMode newMode) : base(GetMessage(newMode) + (e.extraMessage != null ? ": " + e.extraMessage : ""))
    {
        mode = newMode;
        newURI = e.newURI;
        errorCodes = e.errorCodes;
        expectedMimeType = e.expectedMimeType;
        expectedSize = e.expectedSize;
        extraMessage = e.extraMessage;
        finalizedSizeAndMimeType = e.finalizedSizeAndMimeType;
        LogCreation();
    }

    public FetchException(FetchException e, FreenetURI uri) : base(e.Message, e.InnerException)
    {
        mode = e.mode;
        newURI = uri;
        errorCodes = e.errorCodes;
        expectedMimeType = e.expectedMimeType;
        expectedSize = e.expectedSize;
        extraMessage = e.extraMessage;
        finalizedSizeAndMimeType = e.finalizedSizeAndMimeType;
        LogCreation();
    }

    public FetchException(FetchException e) : base(e.Message, e)
    {
        mode = e.mode;
        newURI = e.newURI;
        errorCodes = e.errorCodes?.Clone();
        expectedMimeType = e.expectedMimeType;
        expectedSize = e.expectedSize;
        extraMessage = e.extraMessage;
        finalizedSizeAndMimeType = e.finalizedSizeAndMimeType;
        LogCreation();
    }

    public string GetShortMessage() => InnerException == null ? GetShortMessage(mode) : InnerException.ToString();

    public static string GetShortMessage(FetchExceptionMode mode)
    {
        string? ret = NodeL10n.GetBase().GetString("FetchException.shortError." + mode.code);
        return string.IsNullOrEmpty(ret) ? "Unknown code " + mode : ret;
    }

    public override string ToString()
    {
        var sb = new StringBuilder(200);
        sb.Append("FetchException:").Append(GetMessage(mode)).Append(':')
            .Append(newURI?.ToString() ?? "null").Append(':')
            .Append(expectedSize).Append(':')
            .Append(expectedMimeType ?? "null").Append(':')
            .Append(finalizedSizeAndMimeType ? "true" : "false").Append(':')
            .Append(errorCodes?.ToString() ?? "null").Append(':')
            .Append(extraMessage ?? "null");
        return sb.ToString();
    }

    public string ToUserFriendlyString() => extraMessage == null ? GetShortMessage(mode) : GetShortMessage(mode) + " : " + extraMessage;

    public static string GetMessage(FetchExceptionMode mode)
    {
        ArgumentNullException.ThrowIfNull(mode);
        return NodeL10n.GetBase().GetString("FetchException.longError." + mode.code) ?? "Unknown fetch error code: " + mode;
    }

#pragma warning disable CS0618
    private static readonly HashSet<FetchExceptionMode> FatalModes =
    [
        FetchExceptionMode.ARCHIVE_FAILURE, FetchExceptionMode.BLOCK_DECODE_ERROR, FetchExceptionMode.TOO_MANY_PATH_COMPONENTS,
        FetchExceptionMode.NOT_ENOUGH_PATH_COMPONENTS, FetchExceptionMode.INVALID_METADATA, FetchExceptionMode.NOT_IN_ARCHIVE,
        FetchExceptionMode.TOO_DEEP_ARCHIVE_RECURSION, FetchExceptionMode.TOO_MANY_ARCHIVE_RESTARTS, FetchExceptionMode.TOO_MANY_METADATA_LEVELS,
        FetchExceptionMode.TOO_MANY_REDIRECTS, FetchExceptionMode.TOO_MUCH_RECURSION, FetchExceptionMode.UNKNOWN_METADATA,
        FetchExceptionMode.UNKNOWN_SPLITFILE_METADATA, FetchExceptionMode.INVALID_URI, FetchExceptionMode.TOO_BIG,
        FetchExceptionMode.TOO_BIG_METADATA, FetchExceptionMode.TOO_MANY_BLOCKS_PER_SEGMENT, FetchExceptionMode.CONTENT_HASH_FAILED,
        FetchExceptionMode.SPLITFILE_DECODE_ERROR,
        FetchExceptionMode.CONTENT_VALIDATION_FAILED, FetchExceptionMode.CONTENT_VALIDATION_UNKNOWN_MIME,
        FetchExceptionMode.CONTENT_VALIDATION_BAD_MIME, FetchExceptionMode.MIME_INCOMPATIBLE_WITH_EXTENSION,
        FetchExceptionMode.ARCHIVE_RESTART, FetchExceptionMode.PERMANENT_REDIRECT, FetchExceptionMode.WRONG_MIME_TYPE,
    ];

    private static readonly HashSet<FetchExceptionMode> NonFatalModes =
    [
        FetchExceptionMode.DATA_NOT_FOUND, FetchExceptionMode.ROUTE_NOT_FOUND, FetchExceptionMode.REJECTED_OVERLOAD,
        FetchExceptionMode.TRANSFER_FAILED, FetchExceptionMode.ALL_DATA_NOT_FOUND, FetchExceptionMode.RECENTLY_FAILED,
        FetchExceptionMode.SPLITFILE_ERROR,
    ];

    // Fatal for IsFatal, but not definitely fatal (might work later).
    private static readonly HashSet<FetchExceptionMode> MaybeFatalModes =
    [
        FetchExceptionMode.BUCKET_ERROR, FetchExceptionMode.INTERNAL_ERROR, FetchExceptionMode.NOT_ENOUGH_DISK_SPACE, FetchExceptionMode.CANCELLED,
    ];

    private static readonly HashSet<FetchExceptionMode> DataFoundModes =
    [
        FetchExceptionMode.TOO_DEEP_ARCHIVE_RECURSION, FetchExceptionMode.UNKNOWN_SPLITFILE_METADATA, FetchExceptionMode.TOO_MANY_REDIRECTS,
        FetchExceptionMode.UNKNOWN_METADATA, FetchExceptionMode.INVALID_METADATA, FetchExceptionMode.ARCHIVE_FAILURE,
        FetchExceptionMode.BLOCK_DECODE_ERROR, FetchExceptionMode.TOO_MANY_METADATA_LEVELS, FetchExceptionMode.TOO_MANY_ARCHIVE_RESTARTS,
        FetchExceptionMode.TOO_MUCH_RECURSION, FetchExceptionMode.NOT_IN_ARCHIVE, FetchExceptionMode.TOO_MANY_PATH_COMPONENTS,
        FetchExceptionMode.TOO_BIG, FetchExceptionMode.TOO_BIG_METADATA, FetchExceptionMode.TOO_MANY_BLOCKS_PER_SEGMENT,
        FetchExceptionMode.NOT_ENOUGH_PATH_COMPONENTS, FetchExceptionMode.ARCHIVE_RESTART, FetchExceptionMode.CONTENT_VALIDATION_FAILED,
        FetchExceptionMode.CONTENT_VALIDATION_UNKNOWN_MIME, FetchExceptionMode.CONTENT_VALIDATION_BAD_MIME,
        FetchExceptionMode.CONTENT_HASH_FAILED, FetchExceptionMode.SPLITFILE_DECODE_ERROR, FetchExceptionMode.NOT_ENOUGH_DISK_SPACE,
    ];
#pragma warning restore CS0618

    public bool IsFatal() => IsFatal(mode);

    public static bool IsFatal(FetchExceptionMode mode)
    {
        if (FatalModes.Contains(mode) || MaybeFatalModes.Contains(mode)) return true;
        if (NonFatalModes.Contains(mode)) return false;
        Logger.Error(typeof(FetchException), "Do not know if error code is fatal: " + GetMessage(mode));
        return false; // assume it isn't
    }

    public bool IsDefinitelyFatal() => IsDefinitelyFatal(mode);

    public static bool IsDefinitelyFatal(FetchExceptionMode mode)
    {
        if (FatalModes.Contains(mode)) return true;
        if (NonFatalModes.Contains(mode) || MaybeFatalModes.Contains(mode)) return false;
        Logger.Error(typeof(FetchException), "Do not know if error code is fatal: " + GetMessage(mode));
        return false;
    }

    public void SetNotFinalizedSize() => finalizedSizeAndMimeType = false;

    public FetchException Clone() => new(this);

    public bool IsDataFound() => IsDataFound(mode, errorCodes);

    public static bool IsDataFound(FetchExceptionMode mode, FailureCodeTracker? errorCodes)
    {
        if (DataFoundModes.Contains(mode)) return true;
        if (mode == FetchExceptionMode.SPLITFILE_ERROR) return errorCodes!.IsDataFound();
        return false;
    }

    public bool IsDNF() => mode == FetchExceptionMode.DATA_NOT_FOUND || mode == FetchExceptionMode.ALL_DATA_NOT_FOUND || mode == FetchExceptionMode.RECENTLY_FAILED;

    public static bool IsErrorCode(int code)
    {
        _ = FetchExceptionMode.DATA_NOT_FOUND; // ensure the modes (and MAX_ERROR_CODE) are initialised
        return code >= 0 && code <= FetchExceptionMode.MAX_ERROR_CODE && code < UPPER_LIMIT_ERROR_CODE;
    }
}

/// <summary>Counts the failure codes of the blocks of a request.</summary>
public class FailureCodeTracker
{
    public readonly bool insert;
    private int total;
    // Java's HashMap iterates small int keys in ascending order; a sorted map keeps that.
    private SortedDictionary<int, int>? map;

    private const int MAGIC = unchecked((int)0xb605aa08);
    private const int VERSION = 1;

    public FailureCodeTracker(bool insert)
    {
        this.insert = insert;
    }

    public FailureCodeTracker(bool isInsert, SimpleFieldSet fs)
    {
        insert = isInsert;
        // (Java never allocated the map here, so this constructor always threw.)
        map = new SortedDictionary<int, int>();
        foreach (string name in fs.DirectSubsetNameIterator())
        {
            SimpleFieldSet f = fs.Subset(name)!;
            int num = int.Parse(name, System.Globalization.CultureInfo.InvariantCulture);
            int count = int.Parse(f.Get("Count")!, System.Globalization.CultureInfo.InvariantCulture);
            if (count < 0) throw new ArgumentException("Count < 0");
            map[num] = count;
            total += count;
        }
    }

    public void Inc(FetchException.FetchExceptionMode k)
    {
        if (insert) throw new InvalidOperationException();
        Inc(k.code);
    }

    public void Inc(InsertException.InsertExceptionMode k)
    {
        if (!insert) throw new InvalidOperationException();
        Inc(k.code);
    }

    public void Inc(int k) => Inc(k, 1);

    public void Inc(FetchException.FetchExceptionMode k, int val)
    {
        if (insert) throw new InvalidOperationException();
        Inc(k.code, val);
    }

    public void Inc(InsertException.InsertExceptionMode k, int val)
    {
        if (!insert) throw new InvalidOperationException();
        Inc(k.code, val);
    }

    public void Inc(int k, int val)
    {
        lock (this)
        {
            if (k == 0) Logger.Error(this, "Can't increment 0, not a valid failure mode", new Exception("error"));
            map ??= new SortedDictionary<int, int>();
            // (Java stored 1 instead of val for a new code while adding val to the total.)
            map[k] = map.TryGetValue(k, out int i) ? i + val : val;
            total += val;
        }
    }

    public string ToVerboseString()
    {
        lock (this)
        {
            if (map == null) return Atomic.ObjectToString(this) + ":empty";
            var sb = new StringBuilder();
            foreach (var e in map) sb.Append(e.Value).Append('\t').Append(GetMessage(e.Key)).Append('\n');
            return sb.ToString();
        }
    }

    public string GetMessage(int x) => insert
        ? InsertException.GetMessage(InsertException.InsertExceptionMode.GetByCode(x))
        : FetchException.GetMessage(FetchException.FetchExceptionMode.GetByCode(x));

    public override string ToString()
    {
        lock (this)
        {
            if (map == null) return Atomic.ObjectToString(this) + ":empty";
            var sb = new StringBuilder(Atomic.ObjectToString(this));
            sb.Append(':');
            if (map.Count == 0)
            {
                sb.Append("empty");
            }
            else if (map.Count == 1)
            {
                var only = map.First();
                sb.Append("one:").Append(only.Key).Append('=').Append(only.Value);
            }
            else if (map.Count < 10)
            {
                sb.Append(string.Join(",", map.Select(e => e.Key + "=" + e.Value)));
            }
            else
            {
                sb.Append(map.Count);
            }
            return sb.ToString();
        }
    }

    public FailureCodeTracker Merge(FailureCodeTracker source)
    {
        KeyValuePair<int, int>[] entries;
        lock (source)
        {
            if (source.map == null) return this;
            entries = source.map.ToArray();
        }
        lock (this)
        {
            map ??= new SortedDictionary<int, int>();
            foreach (var e in entries) Inc(e.Key, e.Value);
        }
        return this;
    }

    public void Merge(FetchException e)
    {
        if (insert) throw new InvalidOperationException("Merging a FetchException in an insert!");
        if (e.errorCodes != null) Merge(e.errorCodes);
        Inc(e.mode.code);
    }

    public void Merge(InsertException e)
    {
        if (!insert) throw new ArgumentException("This is not an insert yet merge(" + e + ") called!");
        if (e.errorCodes != null) Merge(e.errorCodes);
        Inc(e.GetMode());
    }

    public int TotalCount()
    {
        lock (this) return total;
    }

    public SimpleFieldSet ToFieldSet(bool verbose)
    {
        lock (this)
        {
            var sfs = new SimpleFieldSet(false);
            if (map != null)
            {
                foreach (var e in map)
                {
                    if (verbose) sfs.PutSingle(e.Key + ".Description", GetMessage(e.Key));
                    sfs.Put(e.Key + ".Count", e.Value);
                }
            }
            return sfs;
        }
    }

    public bool IsOneCodeOnly()
    {
        lock (this) return map == null || map.Count == 1;
    }

    public FetchException.FetchExceptionMode GetFirstCodeFetch()
    {
        if (insert) throw new InvalidOperationException();
        return FetchException.FetchExceptionMode.GetByCode(GetFirstCode());
    }

    public InsertException.InsertExceptionMode GetFirstCodeInsert()
    {
        if (!insert) throw new InvalidOperationException();
        return InsertException.InsertExceptionMode.GetByCode(GetFirstCode());
    }

    public int GetFirstCode()
    {
        lock (this) return map!.First().Key;
    }

    public bool IsFatal(bool insert)
    {
        lock (this)
        {
            if (map == null) return false;
            foreach (var e in map)
            {
                if (e.Value == 0) continue;
                if (insert)
                {
                    if (InsertException.IsFatal(InsertException.InsertExceptionMode.GetByCode(e.Key))) return true;
                }
                else if (FetchException.IsFatal(FetchException.FetchExceptionMode.GetByCode(e.Key)))
                {
                    return true;
                }
            }
            return false;
        }
    }

    public bool IsEmpty()
    {
        lock (this) return map == null || map.Count == 0;
    }

    public FailureCodeTracker Clone()
    {
        var tracker = new FailureCodeTracker(insert);
        tracker.Merge(this);
        return tracker;
    }

    /// <summary>As in Java: only valid for inserts, though it checks fetch codes.</summary>
    public bool IsDataFound()
    {
        lock (this)
        {
            if (!insert) throw new InvalidOperationException();
            foreach (var e in map!)
            {
                if (e.Value <= 0) continue;
                if (FetchException.IsDataFound(FetchException.FetchExceptionMode.GetByCode(e.Key), null)) return true;
            }
            return false;
        }
    }

    public static int GetFixedLength(bool insert)
    {
        int upperLimit = insert ? InsertException.UPPER_LIMIT_ERROR_CODE : FetchException.UPPER_LIMIT_ERROR_CODE;
        return 4 + 4 + 4 + 4 * upperLimit;
    }

    public void WriteFixedLengthTo(DataOutputStream dos)
    {
        lock (this)
        {
            int upperLimit = insert ? InsertException.UPPER_LIMIT_ERROR_CODE : FetchException.UPPER_LIMIT_ERROR_CODE;
            dos.WriteInt(MAGIC);
            dos.WriteInt(VERSION);
            dos.WriteInt(upperLimit);
            for (int i = 0; i < upperLimit; i++) dos.WriteInt(GetErrorCount(i));
        }
    }

    public int GetErrorCount(int mode)
    {
        lock (this) return map != null && map.TryGetValue(mode, out int item) ? item : 0;
    }

    public int GetErrorCount(InsertException.InsertExceptionMode mode)
    {
        if (!insert) throw new InvalidOperationException();
        return GetErrorCount(mode.code);
    }

    public int GetErrorCount(FetchException.FetchExceptionMode mode)
    {
        if (insert) throw new InvalidOperationException();
        return GetErrorCount(mode.code);
    }

    public FailureCodeTracker(bool insert, DataInputStream dis)
    {
        this.insert = insert;
        if (dis.ReadInt() != MAGIC) throw new StorageFormatException("Bad magic for FailureCodeTracker");
        if (dis.ReadInt() != VERSION) throw new StorageFormatException("Bad version for FailureCodeTracker");
        int upperLimit = insert ? InsertException.UPPER_LIMIT_ERROR_CODE : FetchException.UPPER_LIMIT_ERROR_CODE;
        if (dis.ReadInt() != upperLimit) throw new StorageFormatException("Bad upper limit for FailureCodeTracker");
        for (int i = 0; i < upperLimit; i++)
        {
            int x = dis.ReadInt();
            if (x < 0) throw new StorageFormatException("Negative error counts");
            if (x == 0) continue;
            map ??= new SortedDictionary<int, int>();
            total += x;
            map[i] = x;
        }
    }
}
