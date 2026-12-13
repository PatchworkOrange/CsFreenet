using System.Globalization;
using System.Text.RegularExpressions;

namespace Freenet.Support;

/// <summary>
/// Java version checks. The C# node runs on .NET, not a JVM, so the checks of the running
/// runtime report "not end-of-life, no legacy updater, no Java modules"; the version-comparison
/// helpers are kept for the update/compatibility logic that compares Java versions of peers and
/// update packages.
/// </summary>
public static class JVMVersion
{
    public const string EOL_THRESHOLD = "17";
    public const string UPDATER_THRESHOLD_JAVA17 = "17";
    public const string UPDATER_THRESHOLD = "1.8";
    public const string SUPPORTS_MODULES_THRESHOLD = "1.9";

    private static readonly Regex VERSION_PATTERN = new(@"^0*(\d+)(?:\.0*(\d+)(?:\.0*(\d+)(?:[_.]0*(\d+))?)?)?.*$", RegexOptions.Singleline | RegexOptions.CultureInvariant);

    /// <summary>Never true on .NET (the .NET runtime's support life is not a Java EOL).</summary>
    public static bool IsEOL() => false;

    public static bool NeedsLegacyUpdaterJava8() => false;

    public static bool NeedsLegacyUpdater() => false;

    /// <summary>The runtime version, for display.</summary>
    public static string GetCurrent() => ".NET " + Environment.Version;

    internal static bool IsEOL(string? version) => version != null && CompareVersion(version, EOL_THRESHOLD) < 0;

    internal static bool NeedsLegacyUpdaterJava8(string? version) => version != null && CompareVersion(version, UPDATER_THRESHOLD_JAVA17) < 0;

    internal static bool NeedsLegacyUpdater(string? version) => version != null && CompareVersion(version, UPDATER_THRESHOLD) < 0;

    public static bool Is32Bit() => !Environment.Is64BitProcess;

    /// <summary>Java module flags (--add-opens) do not apply to .NET.</summary>
    public static bool SupportsModules() => false;

    internal static int[] Parse(string? version)
    {
        var parsed = new int[4];
        if (version == null) return parsed;
        Match m = VERSION_PATTERN.Match(version);
        if (m.Success)
        {
            for (int i = 0; i < 4; i++)
            {
                Group g = m.Groups[i + 1];
                if (g.Success) parsed[i] = int.Parse(g.Value, CultureInfo.InvariantCulture);
            }
        }
        return parsed;
    }

    internal static int CompareVersion(string? version1, string? version2)
    {
        int[] parsed1 = Parse(version1);
        int[] parsed2 = Parse(version2);
        for (int i = 0; i < 4; i++)
        {
            if (parsed1[i] < parsed2[i]) return -1;
            if (parsed1[i] > parsed2[i]) return 1;
        }
        return 0;
    }
}
