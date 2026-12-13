namespace Freenet.Compat;

/// <summary>java.net.MalformedURLException.</summary>
public class MalformedURLException : IOException
{
    public MalformedURLException() { }
    public MalformedURLException(string message) : base(message) { }
    public MalformedURLException(string message, Exception inner) : base(message, inner) { }
}

/// <summary>java.io.FileNotFoundException.</summary>
public class JavaFileNotFoundException : IOException
{
    public JavaFileNotFoundException(string message) : base(message) { }
}

/// <summary>java.util.MissingResourceException.</summary>
public class MissingResourceException : Exception
{
    public string ClassName { get; }
    public string Key { get; }

    public MissingResourceException(string message, string className, string key) : base(message)
    {
        ClassName = className;
        Key = key;
    }
}
