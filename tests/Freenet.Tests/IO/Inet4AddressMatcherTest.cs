using Freenet.Compat;
using Freenet.Support;
using Freenet.IO.Comm;
using Xunit;
using static Freenet.Tests.JUnit;

namespace Freenet.IO.Tests;

public class Inet4AddressMatcherTest {

	[Fact]
	public void Test() {
		Inet4AddressMatcher matcher = new Inet4AddressMatcher("192.168.1.2");
		assertEquals(false, matcher.Matches(InetAddress.GetByName("192.168.1.1")));
		assertEquals(true, matcher.Matches(InetAddress.GetByName("192.168.1.2")));
		assertEquals(false, matcher.Matches(InetAddress.GetByName("127.0.0.1")));
		assertEquals(false, matcher.Matches(InetAddress.GetByName("0.0.0.0")));
		
		matcher = new Inet4AddressMatcher("192.168.1.2/8");
		assertEquals(true, matcher.Matches(InetAddress.GetByName("192.168.1.1")));
		assertEquals(true, matcher.Matches(InetAddress.GetByName("192.168.1.2")));
		assertEquals(true, matcher.Matches(InetAddress.GetByName("192.168.2.1")));
		assertEquals(true, matcher.Matches(InetAddress.GetByName("192.16.81.1")));
		assertEquals(true, matcher.Matches(InetAddress.GetByName("192.255.255.255")));
		assertEquals(false, matcher.Matches(InetAddress.GetByName("172.16.1.1")));
		assertEquals(false, matcher.Matches(InetAddress.GetByName("127.0.0.1")));
		assertEquals(false, matcher.Matches(InetAddress.GetByName("0.0.0.0")));
		assertEquals(true, matcher.Matches(InetAddress.GetByName("192.0.0.0")));

		
		matcher = new Inet4AddressMatcher("192.168.1.1/255.0.255.0");
		assertEquals(true, matcher.Matches(InetAddress.GetByName("192.168.1.1")));
		assertEquals(true, matcher.Matches(InetAddress.GetByName("192.16.1.1")));
		assertEquals(false, matcher.Matches(InetAddress.GetByName("192.168.2.1")));
		assertEquals(false, matcher.Matches(InetAddress.GetByName("192.16.2.1")));
		assertEquals(false, matcher.Matches(InetAddress.GetByName("127.0.0.1")));
		
		matcher = new Inet4AddressMatcher("127.0.0.1/8");
		assertEquals(true, matcher.Matches(InetAddress.GetByName("127.0.0.1")));
		assertEquals(true, matcher.Matches(InetAddress.GetByName("127.23.42.64")));
		assertEquals(true, matcher.Matches(InetAddress.GetByName("127.0.0.0")));
		assertEquals(true, matcher.Matches(InetAddress.GetByName("127.255.255.255")));
		assertEquals(false, matcher.Matches(InetAddress.GetByName("28.0.0.1")));

		matcher = new Inet4AddressMatcher("0.0.0.0/0");
		assertEquals(true, matcher.Matches(InetAddress.GetByName("127.0.0.1")));
		assertEquals(true, matcher.Matches(InetAddress.GetByName("192.168.1.1")));
		assertEquals(true, matcher.Matches(InetAddress.GetByName("192.168.2.1")));
		assertEquals(true, matcher.Matches(InetAddress.GetByName("172.16.42.23")));
		assertEquals(true, matcher.Matches(InetAddress.GetByName("10.0.0.1")));
		assertEquals(true, matcher.Matches(InetAddress.GetByName("224.0.0.1")));
	}

}
