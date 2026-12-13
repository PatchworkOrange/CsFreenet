namespace Freenet.Client.Filter;

/// <summary>Content that the filter rejected.</summary>
public abstract class UnsafeContentTypeException : IOException
{
    public abstract override string Message { get; }

    public virtual List<string>? Details() => null;

    public abstract string GetHTMLEncodedTitle();

    public abstract string GetRawTitle();

    public override string ToString() => GetRawTitle();

    public virtual FetchException.FetchExceptionMode GetFetchErrorCode() => FetchException.FetchExceptionMode.CONTENT_VALIDATION_FAILED;

    public virtual FetchException RecreateFetchException(FetchException e, string mime) => new(GetFetchErrorCode(), e.expectedSize, this, mime);

    public virtual FetchException CreateFetchException(string mime, long expectedSize) => new(GetFetchErrorCode(), expectedSize, this, mime);
}

/// <summary>A data filter failed on the content.</summary>
public class DataFilterException : UnsafeContentTypeException
{
    internal readonly string rawTitle;
    internal readonly string encodedTitle;
    internal readonly string explanation;

    internal DataFilterException(string explanation)
    {
        rawTitle = encodedTitle = this.explanation = explanation;
    }

    internal DataFilterException(string raw, string encoded, string explanation)
    {
        rawTitle = raw;
        encodedTitle = encoded;
        this.explanation = explanation;
    }

    public override string Message => explanation;

    public override string GetHTMLEncodedTitle() => encodedTitle;

    public override string GetRawTitle() => rawTitle;

    public override string ToString() => rawTitle;

    public override FetchException RecreateFetchException(FetchException e, string mime) => new(e.expectedSize, this, mime);

    public override FetchException CreateFetchException(string mime, long expectedSize) => new(expectedSize, this, mime);
}
