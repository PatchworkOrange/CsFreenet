namespace Freenet.Compat;

/// <summary>Base for converted Java enums: keeps ordinal() and name().</summary>
public abstract class JavaEnum<T> where T : JavaEnum<T>
{
    private readonly int ordinal;
    private readonly string name;

    private static readonly List<T> registry = new();

    protected JavaEnum(int ordinal, string name)
    {
        this.ordinal = ordinal;
        this.name = name;
        lock (registry) registry.Add((T)this);
    }

    private static List<T> All()
    {
        System.Runtime.CompilerServices.RuntimeHelpers.RunClassConstructor(typeof(T).TypeHandle);
        lock (registry) return registry.OrderBy(e => e.ordinal).ToList();
    }

    /// <summary>Enum.values(): the constants in declaration order.</summary>
    public static T[] Values() => All().ToArray();

    /// <summary>Enum.valueOf(String): throws ArgumentException (Java's IllegalArgumentException) for an unknown name.</summary>
    public static T ValueOf(string name) =>
        All().FirstOrDefault(e => e.name == name) ?? throw new ArgumentException("No enum constant " + typeof(T).Name + "." + name);

    public int CompareTo(T other) => ordinal.CompareTo(other.ordinal);

    public int Ordinal() => ordinal;

    public string Name() => name;

    public override string ToString() => name;
}
