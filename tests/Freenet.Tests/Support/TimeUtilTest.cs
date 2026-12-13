using System.Numerics;
using System.Text;
using Freenet.Compat;
using Freenet.Node;
using Freenet.Tests;
using Freenet.Support;
using Xunit;
using static Freenet.Tests.JUnit;

namespace Freenet.Support.Tests;

/*
 * This program is free software; you can redistribute it and/or modify
 * it under the terms of the GNU General Public License as published by
 * the Free Software Foundation; either version 2 of the License, or
 * (at your option) any later version.
 *
 * This program is distributed in the hope that it will be useful,
 * but WITHOUT ANY WARRANTY; without even the implied warranty of
 * MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
 * GNU General Public License for more details.
 *
 * You should have received a copy of the GNU General Public License
 * along with this program; if not, write to the Free Software
 * Foundation, Inc., 59 Temple Place - Suite 330, Boston, MA 02111-1307, USA.
 */
/**
 * Test case for {@link freenet.support.TimeUtil} class.
 * 
 * @author Alberto Bacchelli &lt;sback@freenetproject.org&gt;
 */
public class TimeUtilTest {


	//1w+1d+1h+1m+1s+1ms
	private long oneForTermLong = 694861001;
	
		
	
	/**
	 * Tests formatTime(long,int,bool) method
	 * trying the biggest long value
	 */
	[Fact]
	public void TestFormatTime_LongIntBoolean_MaxValue() {
		string expectedForMaxLongValue = "15250284452w3d7h12m55.807s";
		assertEquals(TimeUtil.FormatTime(long.MaxValue,6,true),
				expectedForMaxLongValue);
	}

	/**
	 * Tests formatTime(long,int) method
	 * trying the biggest long value
	 */
	[Fact]
	public void TestFormatTime_LongInt() {
		string expectedForMaxLongValue = "15250284452w3d7h12m55s";
		assertEquals(TimeUtil.FormatTime(long.MaxValue,6),
				expectedForMaxLongValue);
	}
	
	/**
	 * Tests formatTime(long) method
	 * trying the biggest long value
	 */
	[Fact]
	public void TestFormatTime_Long() {
		//it uses two terms by default
		string expectedForMaxLongValue = "15250284452w3d";
		assertEquals(TimeUtil.FormatTime(long.MaxValue),
				expectedForMaxLongValue);
	}
	
	/**
	 * Tests formatTime(long) method
	 * using known values.
	 * They could be checked using Google Calculator
	 * http://www.google.com/intl/en/help/features.html#calculator
	 */
	[Fact]
	public void TestFormatTime_KnownValues() {
		long methodLong;
		string[][] valAndExpected = new string[][] {
				//one week
				new string[] {"604800000","1w"},	
				//one day
				new string[] {"86400000","1d"},	
				//one hour
				new string[] {"3600000","1h"},	
				//one minute
				new string[] {"60000","1m"},		
				//one second
				new string[] {"1000","1s"}		
		};
		for(int i = 0; i < valAndExpected.Length; i++) {
			methodLong = Java.ParseLong(valAndExpected[i][0]);
			assertEquals(TimeUtil.FormatTime(methodLong),
					valAndExpected[i][1]); }	
	}
	
	/**
	 * Tests formatTime(long,int) method
	 * using a long value that generate every possible
	 * term kind. It tests if the maxTerms arguments
	 * works correctly
	 */
	[Fact]
	public void TestFormatTime_LongIntBoolean_maxTerms() {
		string[] valAndExpected = new string[] {
				//0 terms
				"",					
				//1 term
				"1w",				
				//2 terms
				"1w1d",				
				//3 terms
				"1w1d1h",			
				//4 terms
				"1w1d1h1m",			
				//5 terms
				"1w1d1h1m1s",		
				//6 terms
				"1w1d1h1m1.001s"	
		};
		for(int i = 0; i < valAndExpected.Length; i++)
			assertEquals(TimeUtil.FormatTime(oneForTermLong,i,true),
					valAndExpected[i]);
	}
	
	/**
	 * Tests formatTime(long,int) method
	 * using one millisecond time interval. 
	 * It tests if the withSecondFractions argument
	 * works correctly
	 */
	[Fact]
	public void TestFormatTime_LongIntBoolean_milliseconds() {
		long methodValue = 1;	//1ms
		assertEquals(TimeUtil.FormatTime(methodValue,6,false),"0s");
		assertEquals(TimeUtil.FormatTime(methodValue,6,true),"0.001s");
	}
	
	/**
	 * Tests formatTime(long,int) method
	 * using a long value that generate every possible
	 * term kind. It tests if the maxTerms arguments
	 * works correctly
	 */
	[Fact]
	public void TestFormatTime_LongIntBoolean_tooManyTerms() {	
		try {
			TimeUtil.FormatTime(oneForTermLong,7);
			fail("Expected ArgumentException not thrown"); }
		catch (ArgumentException anException) {
			assertNotNull(anException); }
	}

	/** Tests {@link TimeUtil#setTimeToZero(Date)} */
	[Fact]
	public void TestSetTimeToZero() {
		// Test whether zeroing doesn't happen when it needs not to.
		DateTime original = new DateTime(2015, 1, 1, 0, 0, 0, 0, DateTimeKind.Utc);
		DateTime zeroed = TimeUtil.SetTimeToZero(original);
		assertEquals(original, zeroed);

		// Test whether zeroing happens when it should.
		original = new DateTime(2014, 12, 31, 23, 59, 59, 999, DateTimeKind.Utc);
		DateTime originalBackup = original;
		DateTime expected = new DateTime(2014, 12, 31, 0, 0, 0, 0, DateTimeKind.Utc);
		zeroed = TimeUtil.SetTimeToZero(original);
		assertEquals(expected, zeroed);
		// DateTime is a value type: the original cannot have been modified.
		assertEquals(originalBackup, original);
	}

	[Fact]
	public void TestToMillis_oneForTermLong() {
		assertEquals(TimeUtil.ToMillis("1w1d1h1m1.001s"), oneForTermLong);
	}

	[Fact]
	public void TestToMillis_maxLong() {
		assertEquals(TimeUtil.ToMillis("15250284452w3d7h12m55.807s"), long.MaxValue);
	}

	[Fact]
	public void TestToMillis_minLong() {
		assertEquals(TimeUtil.ToMillis("-15250284452w3d7h12m55.808s"), long.MinValue);
	}

	[Fact]
	public void TestToMillis_empty() {
		assertEquals(TimeUtil.ToMillis(""), 0);
		assertEquals(TimeUtil.ToMillis("-"), 0);
	}

	[Fact]
	public void TestToMillis_unknownFormat() {
		assertThrows<FormatException>( () => TimeUtil.ToMillis("15250284452w3q7h12m55.807s"));
	}

	[Fact]
	public void TestToMillis_fractionalMillis() {
		assertEquals(100, TimeUtil.ToMillis("0.1s"));
		assertEquals(10, TimeUtil.ToMillis("0.01s"));
		assertEquals(1, TimeUtil.ToMillis("0.001s"));
		assertEquals(0, TimeUtil.ToMillis("0.0001s"));
	}
}
