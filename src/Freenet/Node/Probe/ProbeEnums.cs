using Freenet.Compat;

namespace Freenet.Node.Probe;

/// <summary>freenet.node.probe.Error (renamed: "Error" and "Type" read badly in C#). Codes go on the wire.</summary>
public sealed class ProbeError : JavaEnum<ProbeError>
{
    private static readonly List<ProbeError> all = [];

    public static readonly ProbeError DISCONNECTED = new(0, nameof(DISCONNECTED));
    public static readonly ProbeError OVERLOAD = new(1, nameof(OVERLOAD));
    public static readonly ProbeError TIMEOUT = new(2, nameof(TIMEOUT));
    public static readonly ProbeError UNKNOWN = new(3, nameof(UNKNOWN));
    public static readonly ProbeError UNRECOGNIZED_TYPE = new(4, nameof(UNRECOGNIZED_TYPE));
    public static readonly ProbeError CANNOT_FORWARD = new(5, nameof(CANNOT_FORWARD));

    public readonly byte code;

    private ProbeError(byte code, string name) : base(code, name)
    {
        this.code = code;
        all.Add(this);
    }

    public static IReadOnlyList<ProbeError> Values() => all;

    /// <summary>Codes are consecutive, start at zero, and all are valid.</summary>
    public static bool IsValid(byte code) => code < all.Count;

    public static ProbeError ValueOf(byte code) =>
        code < all.Count ? all[code] : throw new ArgumentException("There is no ProbeError with code " + code + ".");
}

/// <summary>freenet.node.probe.Type. Codes go on the wire.</summary>
public sealed class ProbeType : JavaEnum<ProbeType>
{
    private static readonly List<ProbeType> all = [];

    public static readonly ProbeType BANDWIDTH = new(0, nameof(BANDWIDTH));
    public static readonly ProbeType BUILD = new(1, nameof(BUILD));
    public static readonly ProbeType IDENTIFIER = new(2, nameof(IDENTIFIER));
    public static readonly ProbeType LINK_LENGTHS = new(3, nameof(LINK_LENGTHS));
    public static readonly ProbeType LOCATION = new(4, nameof(LOCATION));
    public static readonly ProbeType STORE_SIZE = new(5, nameof(STORE_SIZE));
    public static readonly ProbeType UPTIME_48H = new(6, nameof(UPTIME_48H));
    public static readonly ProbeType UPTIME_7D = new(7, nameof(UPTIME_7D));
    public static readonly ProbeType REJECT_STATS = new(8, nameof(REJECT_STATS));
    public static readonly ProbeType OVERALL_BULK_OUTPUT_CAPACITY_USAGE = new(9, nameof(OVERALL_BULK_OUTPUT_CAPACITY_USAGE));

    public readonly byte code;

    private ProbeType(byte code, string name) : base(code, name)
    {
        this.code = code;
        all.Add(this);
    }

    public static IReadOnlyList<ProbeType> Values() => all;

    public static bool IsValid(byte code) => code < all.Count;

    public static ProbeType ValueOf(byte code) =>
        code < all.Count ? all[code] : throw new ArgumentException("There is no ProbeType with code " + code + ".");
}
