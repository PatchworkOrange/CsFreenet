using Freenet.Compat;
using Freenet.Support;
using Freenet.IO.Comm;
using Xunit;
using static Freenet.Tests.JUnit;

namespace Freenet.IO.Tests;

public class AddressIdentifierTest {

	[Fact]
	public void Test() {
		
		assertEquals(AddressIdentifier.AddressType.IPv4, AddressIdentifier.GetAddressType("0.0.0.0"));
		assertEquals(AddressIdentifier.AddressType.IPv4, AddressIdentifier.GetAddressType("127.0.0.1"));
		assertEquals(AddressIdentifier.AddressType.IPv4, AddressIdentifier.GetAddressType("255.255.255.255"));
		
		assertEquals(AddressIdentifier.AddressType.IPv4, AddressIdentifier.GetAddressType("183.24.17"));
		
		assertEquals(AddressIdentifier.AddressType.IPv4, AddressIdentifier.GetAddressType("127.1"));

		
		assertEquals(AddressIdentifier.AddressType.OTHER, AddressIdentifier.GetAddressType("192.168.370.12"));
		assertEquals(AddressIdentifier.AddressType.OTHER, AddressIdentifier.GetAddressType("127.0.0.0.1"));

		
		assertEquals(AddressIdentifier.AddressType.IPv6, AddressIdentifier.GetAddressType("0:0:0:0:0:0:0:1", false));
		assertEquals(AddressIdentifier.AddressType.IPv6, AddressIdentifier.GetAddressType("fe80:0:0:0:203:dff:fe22:420f", false));
		assertEquals(AddressIdentifier.AddressType.IPv6, AddressIdentifier.GetAddressType("FE80:0:0:0:203:DFF:FE22:420F", false));

		
		assertEquals(AddressIdentifier.AddressType.IPv6, AddressIdentifier.GetAddressType("::1:2:3:4:5:6:7", false));
		assertEquals(AddressIdentifier.AddressType.IPv6, AddressIdentifier.GetAddressType("::1:2:3:4:5:6", false));
		assertEquals(AddressIdentifier.AddressType.IPv6, AddressIdentifier.GetAddressType("::1:2:3:4:5", false));
		assertEquals(AddressIdentifier.AddressType.IPv6, AddressIdentifier.GetAddressType("::1:2:3:4", false));
		assertEquals(AddressIdentifier.AddressType.IPv6, AddressIdentifier.GetAddressType("::1:2:3", false));
		assertEquals(AddressIdentifier.AddressType.IPv6, AddressIdentifier.GetAddressType("::1:2", false));
		assertEquals(AddressIdentifier.AddressType.IPv6, AddressIdentifier.GetAddressType("::1", false));
		assertEquals(AddressIdentifier.AddressType.IPv6, AddressIdentifier.GetAddressType("::", false));
		assertEquals(AddressIdentifier.AddressType.IPv6, AddressIdentifier.GetAddressType("1::2:3:4:5:6:7", false));
		assertEquals(AddressIdentifier.AddressType.IPv6, AddressIdentifier.GetAddressType("1::2:3:4:5:6", false));
		assertEquals(AddressIdentifier.AddressType.IPv6, AddressIdentifier.GetAddressType("1::2:3:4:5", false));
		assertEquals(AddressIdentifier.AddressType.IPv6, AddressIdentifier.GetAddressType("1::2:3:4", false));
		assertEquals(AddressIdentifier.AddressType.IPv6, AddressIdentifier.GetAddressType("1::2:3", false));
		assertEquals(AddressIdentifier.AddressType.IPv6, AddressIdentifier.GetAddressType("1::2", false));
		assertEquals(AddressIdentifier.AddressType.IPv6, AddressIdentifier.GetAddressType("1::", false));
		assertEquals(AddressIdentifier.AddressType.IPv6, AddressIdentifier.GetAddressType("1:2::3:4:5:6:7", false));
		assertEquals(AddressIdentifier.AddressType.IPv6, AddressIdentifier.GetAddressType("1:2::3:4:5:6", false));
		assertEquals(AddressIdentifier.AddressType.IPv6, AddressIdentifier.GetAddressType("1:2::3:4:5", false));
		assertEquals(AddressIdentifier.AddressType.IPv6, AddressIdentifier.GetAddressType("1:2::3:4", false));
		assertEquals(AddressIdentifier.AddressType.IPv6, AddressIdentifier.GetAddressType("1:2::3", false));
		assertEquals(AddressIdentifier.AddressType.IPv6, AddressIdentifier.GetAddressType("1:2::", false));
		assertEquals(AddressIdentifier.AddressType.IPv6, AddressIdentifier.GetAddressType("1:2:3::4:5:6:7", false));
		assertEquals(AddressIdentifier.AddressType.IPv6, AddressIdentifier.GetAddressType("1:2:3::4:5:6", false));
		assertEquals(AddressIdentifier.AddressType.IPv6, AddressIdentifier.GetAddressType("1:2:3::4:5", false));
		assertEquals(AddressIdentifier.AddressType.IPv6, AddressIdentifier.GetAddressType("1:2:3::4", false));
		assertEquals(AddressIdentifier.AddressType.IPv6, AddressIdentifier.GetAddressType("1:2:3::", false));
		assertEquals(AddressIdentifier.AddressType.IPv6, AddressIdentifier.GetAddressType("1:2:3:4::5:6:7", false));
		assertEquals(AddressIdentifier.AddressType.IPv6, AddressIdentifier.GetAddressType("1:2:3:4::5:6", false));
		assertEquals(AddressIdentifier.AddressType.IPv6, AddressIdentifier.GetAddressType("1:2:3:4::5", false));
		assertEquals(AddressIdentifier.AddressType.IPv6, AddressIdentifier.GetAddressType("1:2:3:4::", false));
		assertEquals(AddressIdentifier.AddressType.IPv6, AddressIdentifier.GetAddressType("1:2:3:4:5::6:7", false));
		assertEquals(AddressIdentifier.AddressType.IPv6, AddressIdentifier.GetAddressType("1:2:3:4:5::6", false));
		assertEquals(AddressIdentifier.AddressType.IPv6, AddressIdentifier.GetAddressType("1:2:3:4:5::", false));
		assertEquals(AddressIdentifier.AddressType.IPv6, AddressIdentifier.GetAddressType("1:2:3:4:5:6::7", false));
		assertEquals(AddressIdentifier.AddressType.IPv6, AddressIdentifier.GetAddressType("1:2:3:4:5:6::", false));
		assertEquals(AddressIdentifier.AddressType.IPv6, AddressIdentifier.GetAddressType("1:2:3:4:5:6:7::", false));
		assertEquals(AddressIdentifier.AddressType.IPv6, AddressIdentifier.GetAddressType("fe80::203:dff:fe22:420f%10", true));
		assertEquals(AddressIdentifier.AddressType.IPv6, AddressIdentifier.GetAddressType("FE80::203:DFF:FE22:420F%10", true));

		
		assertEquals(AddressIdentifier.AddressType.OTHER, AddressIdentifier.GetAddressType("1:2:3:4:5:6:7:8:9", false));
		assertEquals(AddressIdentifier.AddressType.OTHER, AddressIdentifier.GetAddressType("12345:6:7:8:9", false));
		assertEquals(AddressIdentifier.AddressType.OTHER, AddressIdentifier.GetAddressType("1:2:3:4:5:6:7:8%10", false));
		assertEquals(AddressIdentifier.AddressType.OTHER, AddressIdentifier.GetAddressType(":1:2:3:4:5:6:7:8", false));
		assertEquals(AddressIdentifier.AddressType.OTHER, AddressIdentifier.GetAddressType(":1:2:3:4:5:6:7", false));
		assertEquals(AddressIdentifier.AddressType.OTHER, AddressIdentifier.GetAddressType("1:2:3:4:5:6:7:", false));
		assertEquals(AddressIdentifier.AddressType.OTHER, AddressIdentifier.GetAddressType(":1:2::3:4", false));
		assertEquals(AddressIdentifier.AddressType.OTHER, AddressIdentifier.GetAddressType("1:2::3:4:", false));
		assertEquals(AddressIdentifier.AddressType.OTHER, AddressIdentifier.GetAddressType("1::2:3:4:5:6:7:8:9", false));
		assertEquals(AddressIdentifier.AddressType.OTHER, AddressIdentifier.GetAddressType("::1::2:3", false));
		assertEquals(AddressIdentifier.AddressType.OTHER, AddressIdentifier.GetAddressType("1::2:3::", false));
		assertEquals(AddressIdentifier.AddressType.OTHER, AddressIdentifier.GetAddressType("1::2:3::4", false));
		assertEquals(AddressIdentifier.AddressType.OTHER, AddressIdentifier.GetAddressType("12:34:56:78:9a:bc:de:fg", false));
		assertEquals(AddressIdentifier.AddressType.OTHER, AddressIdentifier.GetAddressType("fe80::203:dff:fe22:420f%a", true));
	}
	
	[Fact]
	public void TestIsAnISATAPIPv6Address() {
		assertFalse(AddressIdentifier.IsAnISATAPIPv6Address("fe80:0:0:0:203:dff:fe22:420f"));
		assertFalse(AddressIdentifier.IsAnISATAPIPv6Address("fe80:0:5efe:0:203:dff:fe22:420f"));
		assertTrue(AddressIdentifier.IsAnISATAPIPv6Address("2001:1:2:3:0:5efe:c801:20a"));
		assertTrue(AddressIdentifier.IsAnISATAPIPv6Address("2001:1:2:3:0:5efe:c801:20a%10"));
		assertTrue(AddressIdentifier.IsAnISATAPIPv6Address("::1:2:3:0:5efe:6:7"));
		assertTrue(AddressIdentifier.IsAnISATAPIPv6Address("::1:2:0:5efE:5:6"));
		assertTrue(AddressIdentifier.IsAnISATAPIPv6Address("::1:0:5eFe:4:5"));
		assertTrue(AddressIdentifier.IsAnISATAPIPv6Address("::0:5eFE:3:4"));
		assertTrue(AddressIdentifier.IsAnISATAPIPv6Address("::5Efe:2:3"));
		assertTrue(AddressIdentifier.IsAnISATAPIPv6Address("1::2:3:0:5EfE:6:7"));
		assertTrue(AddressIdentifier.IsAnISATAPIPv6Address("1::2:0:5EFe:5:6"));
		assertTrue(AddressIdentifier.IsAnISATAPIPv6Address("1::0:5EFE:4:5"));
		assertTrue(AddressIdentifier.IsAnISATAPIPv6Address("1::5efe:3:4"));
		assertTrue(AddressIdentifier.IsAnISATAPIPv6Address("1:2::3:0:5efe:6:7"));
		assertTrue(AddressIdentifier.IsAnISATAPIPv6Address("1:2::0:5efe:5:6"));
		assertTrue(AddressIdentifier.IsAnISATAPIPv6Address("1:2::5efe:4:5"));
		assertTrue(AddressIdentifier.IsAnISATAPIPv6Address("1:2:3::0:5efe:6:7"));
		assertTrue(AddressIdentifier.IsAnISATAPIPv6Address("1:2:3::5efe:5:6"));
		assertTrue(AddressIdentifier.IsAnISATAPIPv6Address("1:2:3:4::5efe:6:7"));
		assertTrue(AddressIdentifier.IsAnISATAPIPv6Address("1:2:3:4:0:5efe::7"));
		assertTrue(AddressIdentifier.IsAnISATAPIPv6Address("1:2:3:4:0:5efe::"));
		assertTrue(AddressIdentifier.IsAnISATAPIPv6Address("1:2:3:4:0:5efe:7::"));
		assertFalse(AddressIdentifier.IsAnISATAPIPv6Address("2001:1:2:3:5efe:c801:20a"));
		assertFalse(AddressIdentifier.IsAnISATAPIPv6Address("2001:1:2:3:4:5:5efe:c801:20a"));
		assertFalse(AddressIdentifier.IsAnISATAPIPv6Address("2001::1::5efe:c801:20a"));
		assertFalse(AddressIdentifier.IsAnISATAPIPv6Address("1:2:3:0:5efe::"));
	}

}
