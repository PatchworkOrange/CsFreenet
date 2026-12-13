namespace Freenet.Support.Compress;

/// <summary>The output was too big for the buffer.</summary>
public class CompressionOutputSizeException : IOException
{
    public readonly long estimatedSize;

    internal CompressionOutputSizeException() : this(-1) { }

    internal CompressionOutputSizeException(long sz) : base("The output was too big for the buffer; estimated size: " + sz)
    {
        estimatedSize = sz;
    }
}

/// <summary>Compression did not reach the requested ratio.</summary>
public class CompressionRatioException : Exception
{
    internal CompressionRatioException(string message) : base(message) { }
}

public class InvalidCompressedDataException : IOException
{
    public InvalidCompressedDataException() { }

    public InvalidCompressedDataException(string msg) : base(msg) { }
}

/// <summary>The given codec identifier was invalid (number out of range, or mistyped name).</summary>
public class InvalidCompressionCodecException : Exception
{
    public InvalidCompressionCodecException(string message) : base(message) { }
}

public class TooBigDictionaryException : InvalidCompressedDataException
{
}
