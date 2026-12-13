using Freenet.Support;
using Xunit;
using static Freenet.Tests.JUnit;

namespace Freenet.Support.Tests;

public class LoaderTest
{
    [Fact]
    public void TestLoader()
    {
        // Java class names map to .NET types: java.lang.String is System.String.
        object o = Loader.GetInstance("java.lang.String");
        assertTrue(o is string);
    }
}
