using Freenet.Support.Api;

namespace Freenet.Config;

public abstract class ConfigException : Exception
{
    protected ConfigException(string msg) : base(msg) { }

    protected ConfigException(Exception cause) : base(cause.ToString(), cause) { }
}

public class InvalidConfigValueException : ConfigException
{
    public InvalidConfigValueException(string msg) : base(msg) { }

    public InvalidConfigValueException(Exception cause) : base(cause) { }
}

/// <summary>The value was set but only takes effect after a restart.</summary>
public class NodeNeedRestartException : ConfigException
{
    public NodeNeedRestartException(string msg) : base(msg) { }
}

public class OptionFormatException : InvalidConfigValueException
{
    public OptionFormatException(string msg) : base(msg) { }
}

/// <summary>The type-erased view of a ConfigCallback (Java's raw ConfigCallback&lt;?&gt;).</summary>
public abstract class ConfigCallbackBase
{
    public virtual bool IsReadOnly() => false;
}

/// <summary>Gets and sets an option's live value.</summary>
public abstract class ConfigCallback<T> : ConfigCallbackBase
{
    /// <summary>The current value (read from the live object, not cached).</summary>
    public abstract T Get();

    /// <summary>Sets the value; throws InvalidConfigValueException if it is invalid, NodeNeedRestartException if it needs a restart.</summary>
    public abstract void Set(T val);
}

/// <summary>An option whose value is one of a fixed set.</summary>
public interface IEnumerableOptionCallback
{
    string[] GetPossibleValues();

    string Get();
}

public delegate void ConfigConsumer<in T>(T value);

public class NullBooleanCallback : BooleanCallback
{
    public override bool Get() => false;

    public override void Set(bool val) { }
}

public class NullIntCallback : IntCallback
{
    public override int Get() => 0;

    public override void Set(int val) { }
}

public class NullLongCallback : LongCallback
{
    public override long Get() => 0L;

    public override void Set(long val) { }
}

public class NullShortCallback : ShortCallback
{
    public override short Get() => 0;

    public override void Set(short val) { }
}

public class NullStringCallback : StringCallback
{
    public override string Get() => "";

    public override void Set(string val) { }
}
