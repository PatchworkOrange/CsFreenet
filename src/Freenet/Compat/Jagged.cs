namespace Freenet.Compat;

/// <summary>Allocates rectangular jagged arrays, like Java's new T[a][b].</summary>
public static class Jagged
{
    public static T[][] New<T>(int a, int b)
    {
        var r = new T[a][];
        for (int i = 0; i < a; i++) r[i] = new T[b];
        return r;
    }
}

/// <summary>java.security.InvalidKeyException.</summary>
public class InvalidKeyException : System.Security.Cryptography.CryptographicException
{
    public InvalidKeyException(string message) : base(message) { }
    public InvalidKeyException(string message, Exception inner) : base(message, inner) { }
}

/// <summary>java.security.GeneralSecurityException (the base of Java's checked crypto exceptions).</summary>
public class GeneralSecurityException : System.Security.Cryptography.CryptographicException
{
    public GeneralSecurityException(string message) : base(message) { }
    public GeneralSecurityException(string message, Exception inner) : base(message, inner) { }
}
