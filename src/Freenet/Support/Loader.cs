using System.Collections.Concurrent;
using System.Reflection;

namespace Freenet.Support;

/// <summary>
/// Loads classes by name and instantiates them. Converted from freenet.support.Loader.
/// Java class names ("freenet.crypt.ciphers.Rijndael") are mapped to the C# namespaces
/// ("Freenet.Crypt.Ciphers.Rijndael") so stored names keep working.
/// </summary>
public static class Loader
{
    private static readonly ConcurrentDictionary<string, Type> classes = new();

    /// <summary>Returns the Type for the given (Java or .NET) class name.</summary>
    /// <exception cref="TypeLoadException">If no such class exists (Java: ClassNotFoundException).</exception>
    public static Type Load(string name) => classes.GetOrAdd(name, Resolve);

    /// <summary>The java.lang types that have direct .NET equivalents.</summary>
    private static readonly Dictionary<string, Type> JavaLang = new()
    {
        ["java.lang.String"] = typeof(string),
        ["java.lang.Object"] = typeof(object),
        ["java.lang.Integer"] = typeof(int),
        ["java.lang.Long"] = typeof(long),
        ["java.lang.Short"] = typeof(short),
        ["java.lang.Byte"] = typeof(sbyte),
        ["java.lang.Boolean"] = typeof(bool),
        ["java.lang.Double"] = typeof(double),
        ["java.lang.Float"] = typeof(float),
        ["java.lang.Character"] = typeof(char),
    };

    private static Type Resolve(string name)
    {
        if (JavaLang.TryGetValue(name, out Type? jt)) return jt;
        var t = Type.GetType(name) ?? typeof(Loader).Assembly.GetType(name) ?? typeof(Loader).Assembly.GetType(JavaToDotNetName(name));
        if (t == null)
        {
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                t = asm.GetType(name) ?? asm.GetType(JavaToDotNetName(name));
                if (t != null) break;
            }
        }
        if (t == null)
        {
            // Java interfaces are converted with an I prefix: freenet.support.api.Bucket -> IBucket.
            string dn = JavaToDotNetName(name);
            int dot = dn.LastIndexOf('.');
            t = typeof(Loader).Assembly.GetType(dn.Substring(0, dot + 1) + "I" + dn.Substring(dot + 1));
        }
        return t ?? throw new TypeLoadException("Class not found: " + name);
    }

    /// <summary>Maps "freenet.support.math.Foo" to "Freenet.Support.Mathematics.Foo" etc.</summary>
    internal static string JavaToDotNetName(string javaName)
    {
        string[] parts = javaName.Split('.');
        for (int i = 0; i < parts.Length - 1; i++)
        {
            parts[i] = parts[i] switch
            {
                "math" => "Mathematics",
                "io" => "IO",
                "l10n" => "L10n",
                "fcp" => "Fcp",
                _ => parts[i].Length == 0 ? parts[i] : char.ToUpperInvariant(parts[i][0]) + parts[i].Substring(1),
            };
        }
        // Java nested classes use '$', which .NET reflection uses '+' for.
        parts[^1] = parts[^1].Replace('$', '+');
        return string.Join('.', parts);
    }

    /// <summary>
    /// The Java class name of a converted type: "Freenet.Crypt.MasterSecret" → "freenet.crypt.MasterSecret".
    /// Used wherever Java wrote class names into persistent data or key derivation strings.
    /// </summary>
    public static string DotNetToJavaName(Type t)
    {
        string full = t.FullName ?? t.Name;
        string[] parts = full.Split('.');
        for (int i = 0; i < parts.Length - 1; i++)
        {
            parts[i] = parts[i] switch
            {
                "Mathematics" => "math",
                _ => parts[i].ToLowerInvariant(),
            };
        }
        parts[^1] = parts[^1].Replace('+', '$');
        return string.Join('.', parts);
    }

    /// <summary>Returns a new object of the named class, using the no-argument constructor.</summary>
    public static object GetInstance(string classname) => GetInstance(classname, Type.EmptyTypes, []);

    /// <summary>Returns a new object of the named class, using the constructor matching argtypes.</summary>
    public static object GetInstance(string classname, Type[] argtypes, object[] args) => GetInstance(Load(classname), argtypes, args);

    /// <summary>Returns a new object of the given class, using the public constructor matching argtypes.</summary>
    /// <exception cref="MissingMethodException">If there is no such constructor.</exception>
    /// <exception cref="TargetInvocationException">If the constructor throws.</exception>
    public static object GetInstance(Type c, Type[] argtypes, object[] args)
    {
        // new String() in Java is the empty string; .NET strings have no parameterless constructor.
        if (c == typeof(string) && argtypes.Length == 0) return string.Empty;
        if (c.IsValueType && argtypes.Length == 0) return Activator.CreateInstance(c)!;
        ConstructorInfo con = c.GetConstructor(argtypes) ?? throw new MissingMethodException(c.FullName, ".ctor");
        return con.Invoke(args);
    }
}
