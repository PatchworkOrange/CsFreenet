using Freenet.Crypt;

namespace Freenet.Keys;

public class KeyEncodeException : Exception
{
    public KeyEncodeException() { }

    public KeyEncodeException(string message) : base(message) { }

    public KeyEncodeException(string message, Exception cause) : base(message, cause) { }

    public KeyEncodeException(Exception cause) : base(cause.ToString(), cause) { }
}

public class KeyVerifyException : Exception
{
    public KeyVerifyException() { }

    public KeyVerifyException(string message) : base(message) { }

    public KeyVerifyException(string message, Exception cause) : base(message, cause) { }

    public KeyVerifyException(Exception cause) : base(cause.ToString(), cause) { }
}

public class KeyDecodeException : Exception
{
    public KeyDecodeException() { }

    public KeyDecodeException(string message) : base(message) { }

    public KeyDecodeException(string message, Exception cause) : base(message, cause) { }

    public KeyDecodeException(Exception cause) : base(cause.ToString(), cause) { }
}

public class CHKEncodeException : KeyEncodeException
{
    public CHKEncodeException() { }

    public CHKEncodeException(string message) : base(message) { }

    public CHKEncodeException(string message, Exception cause) : base(message, cause) { }

    public CHKEncodeException(Exception cause) : base(cause) { }
}

public class CHKDecodeException : KeyDecodeException
{
    public CHKDecodeException() { }

    public CHKDecodeException(string message) : base(message) { }

    public CHKDecodeException(string message, Exception cause) : base(message, cause) { }

    public CHKDecodeException(Exception cause) : base(cause) { }
}

public class CHKVerifyException : KeyVerifyException
{
    public CHKVerifyException() { }

    public CHKVerifyException(string message) : base(message) { }

    public CHKVerifyException(string message, Exception cause) : base(message, cause) { }

    public CHKVerifyException(Exception cause) : base(cause) { }
}

public class SSKDecodeException : KeyDecodeException
{
    public SSKDecodeException(string message) : base(message) { }
}

public class SSKEncodeException : KeyEncodeException
{
    public SSKEncodeException(string message, KeyEncodeException e) : base(message, e) { }
}

public class SSKVerifyException : KeyVerifyException
{
    public SSKVerifyException(string message) : base(message) { }
}

/// <summary>The data is too big for the block or the caller's limit.</summary>
public class TooBigException : IOException
{
    public TooBigException(string msg) : base(msg) { }
}

public class PubkeyVerifyException : KeyVerifyException
{
    public PubkeyVerifyException(CryptFormatException e) : base(e) { }

    public PubkeyVerifyException(string msg) : base(msg) { }
}
