using Freenet.Compat;
using Freenet.Support;
using Freenet.IO.Comm;
using Xunit;
using static Freenet.Tests.JUnit;

namespace Freenet.IO.Tests;

public class Inet6AddressMatcherTest {

	[Fact]
	public void Test() {
		Inet6AddressMatcher matcher = new Inet6AddressMatcher("0:0:0:0:0:0:0:0/0");
		assertTrue(matcher.Matches(InetAddress.GetByName("fe80:0:0:0:203:dff:fe22:420f")));

		matcher = new Inet6AddressMatcher("fe80:0:0:0:203:dff:fe22:420f/64");
		assertTrue(matcher.Matches(InetAddress.GetByName("fe80:0:0:0:203:dff:fe22:420f")));
		assertTrue(matcher.Matches(InetAddress.GetByName("fe80:0:0:0:0203:0dff:fe22:420f")));
		assertTrue(matcher.Matches(InetAddress.GetByName("fe80:0:0:0:0204:0dff:fe22:420f")));
		assertFalse(matcher.Matches(InetAddress.GetByName("fe81:0:0:0:0203:0dff:fe22:420f")));
		assertFalse(matcher.Matches(InetAddress.GetByName("0:0:0:0:0:0:0:1")));
		assertTrue(matcher.Matches(InetAddress.GetByName("fe80:0:0:0:0:0:0:1")));

		matcher = new Inet6AddressMatcher("fe80:0:0:0:203:dff:fe22:420f/ffff:ffff:ffff:ffff:0:0:0:0");
		assertTrue(matcher.Matches(InetAddress.GetByName("fe80:0:0:0:203:dff:fe22:420f")));
		assertTrue(matcher.Matches(InetAddress.GetByName("fe80:0:0:0:0203:0dff:fe22:420f")));
		assertTrue(matcher.Matches(InetAddress.GetByName("fe80:0:0:0:0204:0dff:fe22:420f")));
		assertFalse(matcher.Matches(InetAddress.GetByName("fe81:0:0:0:0203:0dff:fe22:420f")));
		assertFalse(matcher.Matches(InetAddress.GetByName("0:0:0:0:0:0:0:1")));
		assertTrue(matcher.Matches(InetAddress.GetByName("fe80:0:0:0:0:0:0:1")));

		matcher = new Inet6AddressMatcher("fe80:0:0:0:203:dff:fe22:420f/128");
		assertTrue(matcher.Matches(InetAddress.GetByName("fe80:0:0:0:203:dff:fe22:420f")));
		assertTrue(matcher.Matches(InetAddress.GetByName("fe80:0:0:0:0203:0dff:fe22:420f")));
		assertFalse(matcher.Matches(InetAddress.GetByName("fe80:0:0:0:0204:0dff:fe22:420f")));
		assertFalse(matcher.Matches(InetAddress.GetByName("fe81:0:0:0:0203:0dff:fe22:420f")));
		assertFalse(matcher.Matches(InetAddress.GetByName("0:0:0:0:0:0:0:1")));
		assertFalse(matcher.Matches(InetAddress.GetByName("fe80:0:0:0:0:0:0:1")));

		matcher = new Inet6AddressMatcher("::/0");
		assertTrue(matcher.Matches(InetAddress.GetByName("fe80::203:dff:fe22:420f")));

		matcher = new Inet6AddressMatcher("fe80::/64");
		assertTrue(matcher.Matches(InetAddress.GetByName("fe80::203:dff:fe22:420f")));
		assertFalse(matcher.Matches(InetAddress.GetByName("fe80:203::dff:fe22:420f")));
		
		matcher = new Inet6AddressMatcher("1::fe80/64");
		assertFalse(matcher.Matches(InetAddress.GetByName("::")));
		assertFalse(matcher.Matches(InetAddress.GetByName("1::2:3:4:5:6:7")));
		assertFalse(matcher.Matches(InetAddress.GetByName("1::2:3:4:5:6")));
		assertTrue(matcher.Matches(InetAddress.GetByName("1::2:3:4:5")));
		assertTrue(matcher.Matches(InetAddress.GetByName("1::2:3:4")));
		assertTrue(matcher.Matches(InetAddress.GetByName("1::2:3")));
		assertTrue(matcher.Matches(InetAddress.GetByName("1::2")));
		assertTrue(matcher.Matches(InetAddress.GetByName("1::")));
		assertFalse(matcher.Matches(InetAddress.GetByName("1:2::3:4:5:6:7")));

		Assert.ThrowsAny<ArgumentException>(() => new Inet6AddressMatcher("192.168.1.1"));
		Assert.ThrowsAny<ArgumentException>(() => new Inet6AddressMatcher("1::2::3"));
		Assert.ThrowsAny<ArgumentException>(() => new Inet6AddressMatcher("::1::2"));
		Assert.ThrowsAny<ArgumentException>(() => new Inet6AddressMatcher("::1:2:3:4:5:6:7:8"));
		Assert.ThrowsAny<ArgumentException>(() => new Inet6AddressMatcher(":1:2:3:4:5:6:7"));
		Assert.ThrowsAny<ArgumentException>(() => new Inet6AddressMatcher("1:2:3:4:5:6:7:"));
		Assert.ThrowsAny<ArgumentException>(() => new Inet6AddressMatcher("123456::789abcde"));
		assertTrue(Inet6AddressMatcher.Matches("::1", InetAddress.GetByName("::1")));
		assertTrue(Inet6AddressMatcher.Matches("fe80::", InetAddress.GetByName("fe80::")));
	}

}
