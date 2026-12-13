using System.Text;
using Freenet.Compat;
using Freenet.Support.IO;
using Freenet.L10n;
using Freenet.Support;

using Xunit;

namespace Freenet.Client.Filter.Tests;

public class FilterUtilsTest {
	[Fact]
	public void TestValidLengthUnits() {
		// Test all valid length units for CSS and valid values
		Assert.True(FilterUtils.IsLength("1em", false));
		Assert.True(FilterUtils.IsLength("1.12em", false));
		Assert.True(FilterUtils.IsLength("-1e-12em", false));
		Assert.True(FilterUtils.IsLength("1E+12em", false));
		Assert.True(FilterUtils.IsLength("1.1vw", false));
		Assert.True(FilterUtils.IsLength("1.1vh", false));
		Assert.True(FilterUtils.IsLength("1.1rem", false));
		Assert.True(FilterUtils.IsLength("1.1px", false));
		Assert.True(FilterUtils.IsLength("1.1mm", false));
		Assert.True(FilterUtils.IsLength("1.1cm", false));
		Assert.True(FilterUtils.IsLength(".11cm", false));
		Assert.True(FilterUtils.IsLength("+1.1ch", false));
		Assert.True(FilterUtils.IsLength("-1.1vmin", false));
		Assert.True(FilterUtils.IsLength("-1.1vmax", false));
		Assert.True(FilterUtils.IsLength("1.em", false));
		Assert.True(FilterUtils.IsLength("0", false));
		Assert.True(FilterUtils.IsLength("0.0", false));
		Assert.True(FilterUtils.IsLength("81", true));
		Assert.True(FilterUtils.IsLength("5.1%", true));
		Assert.True(FilterUtils.IsLength("1", true));
		Assert.True(FilterUtils.IsLength("1.em", true));
		Assert.True(FilterUtils.IsLength("1.", true));
	}

	[Fact]
	public void TestInvalidLengthUnits() {
		Assert.False(FilterUtils.IsLength("--1.1em", false));
		Assert.False(FilterUtils.IsLength("-1f-1vmax", false));
		Assert.False(FilterUtils.IsLength("-1.1vmx", false));
		Assert.False(FilterUtils.IsLength("-11vmem", false));
		Assert.False(FilterUtils.IsLength("--1.1vmax", false));
		Assert.False(FilterUtils.IsLength("sevenvmax", false));
		Assert.False(FilterUtils.IsLength("1", false));
		Assert.False(FilterUtils.IsLength("1.", false));
		Assert.False(FilterUtils.IsLength("", false));
	}
	
	[Fact]
	public void TestValidColors() {
		Assert.True(FilterUtils.IsColor("rebeccapurple"));
		Assert.True(FilterUtils.IsColor("Transparent"));
		Assert.True(FilterUtils.IsColor("WindowText"));
		Assert.True(FilterUtils.IsColor("#123ABC"));
		Assert.True(FilterUtils.IsColor("#123"));
		Assert.True(FilterUtils.IsColor("#123F"));
		Assert.True(FilterUtils.IsColor("#123456ff"));
		Assert.True(FilterUtils.IsColor("rgb(0,10,255)"));
		Assert.True(FilterUtils.IsColor("rgb(0 10 255)"));
		Assert.True(FilterUtils.IsColor("rgba(100 200 255 / 0.25)"));
		Assert.True(FilterUtils.IsColor("rgba(010 00200 255 / 25%)"));
		Assert.True(FilterUtils.IsColor("rgba(none 0 0% /)"));
	}
	
	[Fact]
	public void TestInvalidColors() {
		Assert.False(FilterUtils.IsColor("rgb(0.1 0.2 0.3)")); // should be between 0 and 255, not 0.1
		Assert.False(FilterUtils.IsColor("rgb(")); // completely empty; don't trigger out of range access here!
		Assert.False(FilterUtils.IsColor("rgb()")); // completely empty; don't trigger out of range access here!
		Assert.False(FilterUtils.IsColor("rgb(/)")); // completely empty; don't trigger out of range access here!
		Assert.False(FilterUtils.IsColor("#ABCDEFGH")); // #ABCDEF followed by G and H
		Assert.False(FilterUtils.IsColor("112233")); // missing #
		Assert.False(FilterUtils.IsColor("#12")); // not #RGB
		Assert.False(FilterUtils.IsColor("#12345")); // not #RGBA neither #RRGGBB
		Assert.False(FilterUtils.IsColor("#1234567")); // not #RRGGBB neither #RRGGBBAA
		Assert.False(FilterUtils.IsColor("url(/KSK@foo)")); // url not color!
	}
}
