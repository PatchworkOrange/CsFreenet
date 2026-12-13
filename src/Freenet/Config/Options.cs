using System.Globalization;
using Freenet.Compat;
using Freenet.L10n;
using Freenet.Pluginmanager;
using Freenet.Support;
using Freenet.Support.Api;

namespace Freenet.Config;

/// <summary>Non-generic view of an option.</summary>
public abstract class Option
{
    public enum DataType
    {
        STRING,
        NUMBER,
        BOOLEAN,
        STRING_ARRAY,
    }

    protected readonly SubConfig config;
    protected internal readonly string name;
    protected readonly int sortOrder;
    protected readonly bool expert;
    protected internal readonly bool forceWrite;
    protected readonly string? shortDesc;
    protected readonly string? longDesc;
    internal readonly DataType? dataType;

    /// <summary>The option's callback, untyped.</summary>
    public ConfigCallbackBase GetCallback() => GetCallbackUntyped();

    protected abstract ConfigCallbackBase GetCallbackUntyped();

    private protected Option(SubConfig config, string name, int sortOrder, bool expert, bool forceWrite, string? shortDesc, string? longDesc, DataType? dataType)
    {
        this.config = config;
        this.name = name;
        this.sortOrder = sortOrder;
        this.expert = expert;
        this.shortDesc = shortDesc;
        this.longDesc = longDesc;
        this.forceWrite = forceWrite;
        this.dataType = dataType;
    }

    /// <summary>Parses and sets the value through the callback.</summary>
    public abstract void SetValue(string val);

    /// <summary>The current value as a config-file string.</summary>
    public abstract string? GetValueString();

    /// <summary>The current value for display (with size/duration units).</summary>
    public abstract string? GetValueDisplayString();

    /// <summary>Sets the value read from the config file, without calling the callback.</summary>
    public abstract void SetInitialValue(string val);

    /// <summary>Re-sets the current value, so the callback acts on it again.</summary>
    public void ForceUpdate() => SetValue(GetValueString()!);

    public abstract bool IsDefault();

    public abstract void SetDefault();

    public abstract string? GetDefault();

    public string GetName() => name;

    public string? GetShortDesc() => shortDesc;

    private string? GetLongDesc() => longDesc;

    public bool IsExpert() => expert;

    public bool IsForcedWrite() => forceWrite;

    public int GetSortOrder() => sortOrder;

    public DataType? GetDataType() => dataType;

    public string? GetDataTypeStr() => dataType switch
    {
        DataType.STRING => "string",
        DataType.NUMBER => "number",
        DataType.BOOLEAN => "boolean",
        DataType.STRING_ARRAY => "stringArray",
        _ => null,
    };

    public string GetLocalisedShortDesc(BaseL10n l10n) => l10n.GetString(GetShortDesc()!, "default", GetDefault()!);

    public string GetLocalisedShortDesc() => GetLocalisedShortDesc(NodeL10n.GetBase());

    public string GetLocalisedLongDesc(BaseL10n l10n) => l10n.GetString(GetLongDesc()!, "default", GetDefault()!);

    public string GetLocalisedLongDesc() => GetLocalisedLongDesc(NodeL10n.GetBase());

    public HTMLNode GetShortDescNode(IFredPluginConfigurable? plugin) =>
        plugin == null
            ? NodeL10n.GetBase().GetHTMLNode(GetShortDesc()!, ["default"], [GetDefault()!])
            : new HTMLNode("#", plugin.GetString(GetShortDesc()!));

    public HTMLNode GetShortDescNode() => GetShortDescNode(null);

    public HTMLNode GetLongDescNode(IFredPluginConfigurable? plugin) =>
        plugin == null
            ? NodeL10n.GetBase().GetHTMLNode(GetLongDesc()!, ["default"], [GetDefault()!])
            : new HTMLNode("#", plugin.GetString(GetLongDesc()!));

    public HTMLNode GetLongDescNode() => GetLongDescNode(null);
}

/// <summary>A configuration option of type T, backed by a callback to the live setting.</summary>
public abstract class Option<T> : Option
{
    protected readonly ConfigCallback<T> cb;
    protected T defaultValue = default!;
    protected internal T currentValue = default!;

    private protected Option(SubConfig config, string name, ConfigCallback<T> cb, int sortOrder, bool expert, bool forceWrite,
        string? shortDesc, string? longDesc, DataType? dataType) : base(config, name, sortOrder, expert, forceWrite, shortDesc, longDesc, dataType)
    {
        this.cb = cb;
    }

    public sealed override void SetValue(string val) => Set(ParseString(val));

    protected internal abstract T ParseString(string val);

    protected internal abstract string? ToString(T val);

    protected internal virtual string? ToDisplayString(T val) => ToString(val);

    /// <summary>Sets the value through the callback. If it needs a restart, the value is still recorded.</summary>
    protected internal void Set(T val)
    {
        try
        {
            cb.Set(val);
            currentValue = val;
        }
        catch (NodeNeedRestartException)
        {
            currentValue = val;
            throw;
        }
    }

    public sealed override string? GetValueString() => ToString(currentValue);

    public sealed override string? GetValueDisplayString() => ToDisplayString(currentValue);

    public sealed override void SetInitialValue(string val) => currentValue = ParseString(val);

    /// <summary>The value: from the callback once the config has finished initialising, else the stored one.</summary>
    public T GetValue()
    {
        if (config.HasFinishedInitialization()) return currentValue = cb.Get();
        return currentValue;
    }

    public override bool IsDefault()
    {
        GetValue();
        return currentValue != null && currentValue.Equals(defaultValue);
    }

    public sealed override void SetDefault() => currentValue = defaultValue;

    public sealed override string? GetDefault() => ToString(defaultValue);

    public new ConfigCallback<T> GetCallback() => cb;

    protected override ConfigCallbackBase GetCallbackUntyped() => cb;
}

public class BooleanOption : Option<bool>
{
    public BooleanOption(SubConfig conf, string optionName, bool defaultValue, int sortOrder, bool expert, bool forceWrite,
        string shortDesc, string longDesc, BooleanCallback cb)
        : base(conf, optionName, cb, sortOrder, expert, forceWrite, shortDesc, longDesc, DataType.BOOLEAN)
    {
        this.defaultValue = defaultValue;
        currentValue = defaultValue;
    }

    protected internal override bool ParseString(string val)
    {
        if (val.Equals("true", StringComparison.OrdinalIgnoreCase) || val.Equals("yes", StringComparison.OrdinalIgnoreCase)) return true;
        if (val.Equals("false", StringComparison.OrdinalIgnoreCase) || val.Equals("no", StringComparison.OrdinalIgnoreCase)) return false;
        throw new OptionFormatException(NodeL10n.GetBase().GetString("BooleanOption.parseError", "val", val));
    }

    protected internal override string ToString(bool val) => val ? "true" : "false";
}

public class IntOption : Option<int>
{
    private readonly Dimension dimension;

    public IntOption(SubConfig conf, string optionName, string defaultValueString, int sortOrder, bool expert, bool forceWrite,
        string shortDesc, string longDesc, IntCallback cb, Dimension dimension)
        : this(conf, optionName, ParseString(defaultValueString, dimension), sortOrder, expert, forceWrite, shortDesc, longDesc, cb, dimension) { }

    [Obsolete("Use the Dimension overload.")]
    public IntOption(SubConfig conf, string optionName, string defaultValueString, int sortOrder, bool expert, bool forceWrite,
        string shortDesc, string longDesc, IntCallback cb, bool isSize)
        : this(conf, optionName, defaultValueString, sortOrder, expert, forceWrite, shortDesc, longDesc, cb, isSize ? Dimension.SIZE : Dimension.NOT) { }

    public IntOption(SubConfig conf, string optionName, int defaultValue, int sortOrder, bool expert, bool forceWrite,
        string shortDesc, string longDesc, IntCallback cb, Dimension dimension)
        : base(conf, optionName, cb, sortOrder, expert, forceWrite, shortDesc, longDesc, DataType.NUMBER)
    {
        this.defaultValue = defaultValue;
        currentValue = defaultValue;
        this.dimension = dimension;
    }

    [Obsolete("Use the Dimension overload.")]
    public IntOption(SubConfig conf, string optionName, int defaultValue, int sortOrder, bool expert, bool forceWrite,
        string shortDesc, string longDesc, IntCallback cb, bool isSize)
        : this(conf, optionName, defaultValue, sortOrder, expert, forceWrite, shortDesc, longDesc, cb, isSize ? Dimension.SIZE : Dimension.NOT) { }

    protected internal override int ParseString(string val)
    {
        try
        {
            return ParseString(val, dimension);
        }
        catch (Exception e) when (IsNumberFormat(e))
        {
            throw new InvalidConfigValueException(NodeL10n.GetBase().GetString("IntOption.parseError", "val", val));
        }
    }

    internal static bool IsNumberFormat(Exception e) => e is FormatException or OverflowException or ArgumentException or InvalidOperationException;

    private static int ParseString(string val, Dimension dimension)
    {
        try
        {
            return Fields.ParseInt(val, dimension);
        }
        catch (Exception e) when (IsNumberFormat(e))
        {
            return Fields.ParseInt(val, Dimension.NOT);
        }
    }

    protected internal override string ToDisplayString(int val) => Fields.IntToString(val, dimension);

    protected internal override string ToString(int val) => Fields.IntToString(val, Dimension.NOT);
}

/// <summary>A bandwidth limit: an int size option that also accepts "/s"-style suffixes.</summary>
public class BandwidthOption : IntOption
{
    public BandwidthOption(SubConfig conf, string optionName, string defaultValueString, int sortOrder, bool expert, bool forceWrite,
        string shortDesc, string longDesc, IntCallback cb)
        : this(conf, optionName, Fields.ParseInt(defaultValueString), sortOrder, expert, forceWrite, shortDesc, longDesc, cb) { }

#pragma warning disable CS0618
    public BandwidthOption(SubConfig conf, string optionName, int defaultValue, int sortOrder, bool expert, bool forceWrite,
        string shortDesc, string longDesc, IntCallback cb)
        : base(conf, optionName, defaultValue, sortOrder, expert, forceWrite, shortDesc, longDesc, cb, true) { }
#pragma warning restore CS0618

    protected internal override int ParseString(string val) => base.ParseString(Fields.TrimPerSecond(val));
}

public class LongOption : Option<long>
{
    protected readonly bool isSize;

    public LongOption(SubConfig conf, string optionName, string defaultValueString, int sortOrder, bool expert, bool forceWrite,
        string shortDesc, string longDesc, LongCallback cb, bool isSize)
        : this(conf, optionName, Fields.ParseLong(defaultValueString), sortOrder, expert, forceWrite, shortDesc, longDesc, cb, isSize) { }

    public LongOption(SubConfig conf, string optionName, long defaultValue, int sortOrder, bool expert, bool forceWrite,
        string shortDesc, string longDesc, LongCallback cb, bool isSize)
        : base(conf, optionName, cb, sortOrder, expert, forceWrite, shortDesc, longDesc, DataType.NUMBER)
    {
        this.defaultValue = defaultValue;
        currentValue = defaultValue;
        this.isSize = isSize;
    }

    protected internal override long ParseString(string val)
    {
        try
        {
            return Fields.ParseLong(val);
        }
        catch (Exception e) when (IntOption.IsNumberFormat(e))
        {
            throw new InvalidConfigValueException(NodeL10n.GetBase().GetString("LongOption.parseError", "val", val));
        }
    }

    protected internal override string ToDisplayString(long val) => Fields.LongToString(val, isSize);

    protected internal override string ToString(long val) => Fields.LongToString(val, false);
}

public class ShortOption : Option<short>
{
    protected readonly bool isSize;

    public ShortOption(SubConfig conf, string optionName, short defaultValue, int sortOrder, bool expert, bool forceWrite,
        string shortDesc, string longDesc, ShortCallback cb, bool isSize)
        : base(conf, optionName, cb, sortOrder, expert, forceWrite, shortDesc, longDesc, DataType.NUMBER)
    {
        this.defaultValue = defaultValue;
        currentValue = defaultValue;
        this.isSize = isSize;
    }

    protected internal override short ParseString(string val)
    {
        try
        {
            return Fields.ParseShort(val);
        }
        catch (Exception e) when (IntOption.IsNumberFormat(e))
        {
            throw new InvalidConfigValueException(NodeL10n.GetBase().GetString("ShortOption.unrecognisedShort", "val", val));
        }
    }

    protected internal override string ToDisplayString(short val) => Fields.ShortToString(val, isSize);

    protected internal override string ToString(short val) => Fields.ShortToString(val, false);
}

public class StringOption : Option<string>
{
    public StringOption(SubConfig conf, string optionName, string defaultValue, int sortOrder, bool expert, bool forceWrite,
        string shortDesc, string longDesc, StringCallback cb)
        : base(conf, optionName, cb, sortOrder, expert, forceWrite, shortDesc, longDesc, DataType.STRING)
    {
        this.defaultValue = defaultValue;
        currentValue = defaultValue;
    }

    protected internal override string ParseString(string val) => val;

    protected internal override string ToString(string val) => val;
}

/// <summary>A list of strings, stored URL-encoded and ';'-separated (":" stands for an empty string).</summary>
public class StringArrOption : Option<string[]>
{
    public const string delimiter = ";";

    public StringArrOption(SubConfig conf, string optionName, string[]? defaultValue, int sortOrder, bool expert, bool forceWrite,
        string shortDesc, string longDesc, StringArrCallback cb)
        : base(conf, optionName, cb, sortOrder, expert, forceWrite, shortDesc, longDesc, DataType.STRING_ARRAY)
    {
        this.defaultValue = defaultValue ?? [];
        currentValue = defaultValue ?? [];
    }

    protected internal override string[] ParseString(string val)
    {
        if (val.Length == 0) return [];
        string[] @out = val.JavaSplit(';');
        try
        {
            for (int i = 0; i < @out.Length; i++)
                @out[i] = @out[i] == ":" ? "" : URLDecoder.Decode(@out[i], true /* FIXME false */);
        }
        catch (URLEncodedFormatException e)
        {
            throw new InvalidConfigValueException(NodeL10n.GetBase().GetString("StringArrOption.parseError", "error", e.Message));
        }
        return @out;
    }

    public void SetInitialValue(string[] val) => currentValue = val;

    protected internal override string? ToString(string[]? arr)
    {
        if (arr == null) return null;
        var sb = new System.Text.StringBuilder();
        foreach (string val in arr)
        {
            if (val.Length == 0) sb.Append(':').Append(delimiter);
            else sb.Append(URLEncoder.Encode(val, false)).Append(delimiter);
        }
        if (sb.Length > 0) sb.Length--; // drop the surplus delimiter
        return sb.ToString();
    }

    /// <summary>Encodes an array as stored in the config file (public in Java).</summary>
    public string? ArrayToString(string[]? arr) => ToString(arr!);

    /// <summary>Parses a stored value into an array (public in Java).</summary>
    public string[] ParseArray(string val) => ParseString(val);

    public static string? Decode(string s)
    {
        try
        {
            return URLDecoder.Decode(s, false);
        }
        catch (URLEncodedFormatException)
        {
            return null;
        }
    }

    public override bool IsDefault()
    {
        GetValue();
        return currentValue != null && currentValue.AsSpan().SequenceEqual(defaultValue);
    }
}
