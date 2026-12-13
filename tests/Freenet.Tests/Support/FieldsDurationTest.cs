using Freenet.Compat;
using Freenet.Tests;
using Freenet.Compat;
using Freenet.Support;
using Xunit;
using static Freenet.Tests.JUnit;

namespace Freenet.Support.Tests;

/**
 * Tests parsing of duration value.
 */
public class FieldsDurationTest {

    /**
     * Duration input with and without various d|h|min|s.
     * With correct result in millis
     */
    private static readonly Dictionary<string, int> durations = new()
    {
        ["2d"] = 172_800_000,
        ["3h"] = 10_800_000,
        ["20m"] = 1_200_000,
        ["56s"] = 56_000,
        ["1h30m"] = 5_400_000,
    };

    [Fact]
    public void Test() {
        foreach (var (duration, millis) in durations) {
            int parsed = Fields.ParseInt(Fields.TrimPerSecond(duration), Freenet.Config.Dimension.DURATION);
            assertEquals($"Input: {duration}; Intended: {millis}; Parsed: {parsed}", millis, parsed);

            string packed = Fields.IntToString(millis, Freenet.Config.Dimension.DURATION);
            assertEquals($"Input: {millis}; Intended: {duration}; Packed: {packed}", duration, packed);
        }
    }
}
