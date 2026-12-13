namespace Freenet.Tests;

/// <summary>
/// Converted from freenet.support.TestProperty. Java read system properties (-Dtest.benchmark=true);
/// here the same names are read from environment variables (TEST_BENCHMARK=true etc.).
/// </summary>
public static class TestProperty
{
    private static bool Flag(string name) =>
        string.Equals(Environment.GetEnvironmentVariable(name), "true", StringComparison.OrdinalIgnoreCase);

    public static readonly bool BENCHMARK = Flag("TEST_BENCHMARK");
    public static readonly bool VERBOSE = Flag("TEST_VERBOSE");
    public static readonly bool EXTENSIVE = Flag("TEST_EXTENSIVE");
    public static readonly string L10nPath_test = Environment.GetEnvironmentVariable("TEST_L10NPATH_TEST") ?? "test/freenet/l10n/";
    public static readonly string L10nPath_main = Environment.GetEnvironmentVariable("TEST_L10NPATH_MAIN") ?? "src/freenet/l10n/";
}

/// <summary>BouncyCastle's org.bouncycastle.util.encoders.Hex, for converted tests.</summary>
public static class Hex
{
    public static byte[] Decode(string s) => Freenet.Support.HexUtil.HexToBytes(s);
    public static string ToHexString(byte[] b) => Freenet.Support.HexUtil.BytesToHex(b);
}
