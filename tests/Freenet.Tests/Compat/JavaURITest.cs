using Freenet.Compat;
using Xunit;

namespace Freenet.Tests.Compat;

/// <summary>java.net.URI behaviour (the expected values are what the JDK returns).</summary>
public class JavaURITest
{
    private static readonly JavaURI Base = new("http://a/b/c/d;p?q");

    [Theory]
    [InlineData("g:h", "g:h")]
    [InlineData("g", "http://a/b/c/g")]
    [InlineData("./g", "http://a/b/c/g")]
    [InlineData("g/", "http://a/b/c/g/")]
    [InlineData("/g", "http://a/g")]
    [InlineData("//g", "http://g")]
    [InlineData("?y", "http://a/b/c/?y")]
    [InlineData("g?y", "http://a/b/c/g?y")]
    [InlineData("#s", "http://a/b/c/d;p?q#s")]
    [InlineData("g#s", "http://a/b/c/g#s")]
    [InlineData(";x", "http://a/b/c/;x")]
    [InlineData("g;x", "http://a/b/c/g;x")]
    [InlineData("", "http://a/b/c/")]
    [InlineData(".", "http://a/b/c/")]
    [InlineData("./", "http://a/b/c/")]
    [InlineData("..", "http://a/b/")]
    [InlineData("../g", "http://a/b/g")]
    [InlineData("../..", "http://a/")]
    [InlineData("../../g", "http://a/g")]
    [InlineData("../../../g", "http://a/../g")]
    [InlineData("/./g", "http://a/./g")]
    [InlineData("g.", "http://a/b/c/g.")]
    [InlineData("g/../h", "http://a/b/c/h")]
    [InlineData("g;x=1/../y", "http://a/b/c/y")]
    [InlineData("http:g", "http:g")]
    public void ResolvesLikeJava(string rel, string expected) => Assert.Equal(expected, Base.Resolve(new JavaURI(rel)).ToString());

    [Theory]
    [InlineData("a/../b:c", "./b:c")]
    [InlineData("/a/./b/../c", "/a/c")]
    [InlineData("a//b", "a/b")]
    [InlineData("../x", "../x")]
    [InlineData("/a/b", "/a/b")]
    public void NormalizesPaths(string input, string expected) => Assert.Equal(expected, new JavaURI(input).Normalize().ToString());

    [Fact]
    public void Components()
    {
        var u = new JavaURI("http://user@host.example:8080/a%20b/c?x=%41#fr%61g");
        Assert.Equal("http", u.GetScheme());
        Assert.Equal("user", u.GetUserInfo());
        Assert.Equal("host.example", u.GetHost());
        Assert.Equal(8080, u.GetPort());
        Assert.Equal("/a b/c", u.GetPath());
        Assert.Equal("/a%20b/c", u.GetRawPath());
        Assert.Equal("x=A", u.GetQuery());
        Assert.Equal("frag", u.GetFragment());
        Assert.Equal("fr%61g", u.GetRawFragment());
        Assert.False(u.IsOpaque());

        var reg = new JavaURI("http://foo_bar.com/x"); // not a valid hostname: registry-based authority
        Assert.Null(reg.GetHost());
        Assert.Equal("foo_bar.com", reg.GetAuthority());
        Assert.Equal(-1, reg.GetPort());

        var v6 = new JavaURI("http://[::1]:8080/");
        Assert.Equal("[::1]", v6.GetHost());
        Assert.Equal(8080, v6.GetPort());

        var opaque = new JavaURI("mailto:a@b.c");
        Assert.True(opaque.IsOpaque());
        Assert.Null(opaque.GetPath());
        Assert.Equal("a@b.c", opaque.GetSchemeSpecificPart());
    }

    [Fact]
    public void MultiArgumentConstructorQuotes()
    {
        Assert.Equal("http://host/a%20b?q=1%202#f%20g", new JavaURI("http", null, "host", -1, "/a b", "q=1 2", "f g").ToString());
        Assert.Equal("/100%25", new JavaURI(null, null, null, -1, "/100%", null, null).ToString());
        Assert.Equal("/x?y#z", new JavaURI(null, null, null, -1, "/x", "y", "z").ToString());
        Assert.Throws<URISyntaxException>(() => new JavaURI("http", null, "h", -1, "rel", null, null));
    }

    [Fact]
    public void AsciiStringAndErrors()
    {
        Assert.Equal("http://a/%C3%BC", new JavaURI("http://a/ü").ToASCIIString());
        Assert.Equal("http://a/ü", new JavaURI("http://a/ü").ToString());
        var e = Assert.Throws<URISyntaxException>(() => new JavaURI("http://a b"));
        Assert.Equal("Illegal character in authority at index 7: http://a b", e.Message);
        e = Assert.Throws<URISyntaxException>(() => new JavaURI("a b"));
        Assert.Equal("Illegal character in path at index 1: a b", e.Message);
        e = Assert.Throws<URISyntaxException>(() => new JavaURI("%zz"));
        Assert.Equal("Malformed escape pair at index 0: %zz", e.Message);
        e = Assert.Throws<URISyntaxException>(() => new JavaURI(":x"));
        Assert.Equal("Expected scheme name at index 0: :x", e.Message);
    }

    [Fact]
    public void RelativizeAndEquals()
    {
        Assert.Equal("c/d", new JavaURI("http://a/b/").Relativize(new JavaURI("http://a/b/c/d")).ToString());
        Assert.Equal("http://x/y", new JavaURI("http://a/b/").Relativize(new JavaURI("http://x/y")).ToString());
        Assert.Equal(new JavaURI("HTTP://A/%7e"), new JavaURI("http://a/%7E"));
        Assert.NotEqual(new JavaURI("http://a/b"), new JavaURI("http://a/B"));
    }
}
