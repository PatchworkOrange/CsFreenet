using Freenet.Compat;

namespace Freenet.IO;

/// <summary>An object that can serialise itself to a DataOutputStream.</summary>
public interface IWritableToDataOutputStream
{
    void WriteToDataOutputStream(DataOutputStream stream);
}
