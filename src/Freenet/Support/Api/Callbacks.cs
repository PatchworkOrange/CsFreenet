using Freenet.Config;

namespace Freenet.Support.Api;

public abstract class BooleanCallback : ConfigCallback<bool>
{
    public static BooleanCallback From(Func<bool> get, ConfigConsumer<bool> set) => new Lambda(get, set);

    private sealed class Lambda(Func<bool> get, ConfigConsumer<bool> set) : BooleanCallback
    {
        public override bool Get() => get();

        public override void Set(bool value) => set(value);
    }
}

public abstract class IntCallback : ConfigCallback<int>
{
    public static IntCallback From(Func<int> get, ConfigConsumer<int> set) => new Lambda(get, set);

    private sealed class Lambda(Func<int> get, ConfigConsumer<int> set) : IntCallback
    {
        public override int Get() => get();

        public override void Set(int value) => set(value);
    }
}

public abstract class LongCallback : ConfigCallback<long>
{
    public static LongCallback From(Func<long> get, ConfigConsumer<long> set) => new Lambda(get, set);

    private sealed class Lambda(Func<long> get, ConfigConsumer<long> set) : LongCallback
    {
        public override long Get() => get();

        public override void Set(long value) => set(value);
    }
}

public abstract class ShortCallback : ConfigCallback<short>
{
}

public abstract class StringCallback : ConfigCallback<string>
{
    public static StringCallback From(Func<string> get, ConfigConsumer<string> set) => new Lambda(get, set);

    private sealed class Lambda(Func<string> get, ConfigConsumer<string> set) : StringCallback
    {
        public override string Get() => get();

        public override void Set(string value) => set(value);
    }
}

public abstract class StringArrCallback : ConfigCallback<string[]>
{
}
