using System.Globalization;
using Freenet.Compat;
using Freenet.Support;

namespace Freenet.Node;

/// <summary>
/// Location of a node in the circular keyspace. Any number between 0.0 and 1.0 (inclusive) is a
/// valid location.
/// </summary>
public static class Location
{
    public const double LOCATION_INVALID = -1.0;

    /// <summary>Parses a location; LOCATION_INVALID for invalid locations and parse errors.</summary>
    public static double GetLocation(string? init)
    {
        if (init == null) return LOCATION_INVALID;
        double d;
        try
        {
            d = Java.ParseDouble(init);
        }
        catch (FormatException)
        {
            return LOCATION_INVALID;
        }
        return IsValid(d) ? d : LOCATION_INVALID;
    }

    // distance(PeerNode, double) is added with PeerNode (phase 4).

    /// <summary>Distance between two valid locations, in the circular keyspace.</summary>
    /// <summary>Distance from a peer's location to loc.</summary>
    public static double Distance(PeerNode p, double loc) => Distance(p.GetLocation(), loc);

    public static double Distance(double a, double b)
    {
        if (!IsValid(a) || !IsValid(b))
        {
            string errMsg = "Invalid Location ! a = " + Java.DoubleToString(a) + " b = " + Java.DoubleToString(b) + " Please report this bug!";
            Logger.Error(typeof(Location), errMsg, new Exception("error"));
            throw new ArgumentException(errMsg);
        }
        return SimpleDistance(a, b);
    }

    /// <summary>Distance between two possibly invalid locations; invalid locations count as 2.0.</summary>
    public static double DistanceAllowInvalid(double a, double b)
    {
        if (!IsValid(a) && !IsValid(b)) return 0.0; // Both out of range, so equal.
        if (!IsValid(a)) return 2.0 - b;
        if (!IsValid(b)) return 2.0 - a;
        return SimpleDistance(a, b);
    }

    private static double SimpleDistance(double a, double b) => System.Math.Abs(Change(a, b));

    /// <summary>
    /// Signed distance from one location to another in the circular keyspace. Opposite ends
    /// give +0.5. Undefined for invalid locations.
    /// </summary>
    public static double Change(double from, double to)
    {
        double change = to - from;
        if (change > 0.5) return change - 1.0;
        if (change <= -0.5) return change + 1.0;
        return change;
    }

    /// <summary>Wraps any double into [0.0, 1.0).</summary>
    public static double Normalize(double rough)
    {
        double normal = rough % 1.0;
        if (normal < 0) return 1.0 + normal;
        return normal;
    }

    /// <summary>Two locations are equal if their distance is (almost) zero, or both are invalid.</summary>
    public static bool Equals(double a, double b) => DistanceAllowInvalid(a, b) < double.Epsilon * 2; // Java Double.MIN_VALUE

    /// <summary>Whether a location is within [0.0, 1.0].</summary>
    public static bool IsValid(double loc) => loc >= 0.0 && loc <= 1.0;
}

/// <summary>Tells the node that a time skew has been detected, so it can warn the user.</summary>
public interface ITimeSkewDetectorCallback
{
    void SetTimeSkewDetectedUserAlert();
}
