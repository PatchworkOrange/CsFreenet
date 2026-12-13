using System.Text;
using Freenet.Compat;
using Freenet.Support.IO;
using Freenet.L10n;
using Freenet.Keys;
using Freenet.Support;

namespace Freenet.Client.Filter;

public class FilterUtils {
	private static bool logDEBUG => Logger.ShouldLog(LogLevel.DEBUG, typeof(FilterUtils));

	
	private const int MAX_NTH = 999999;  // Limit range of numbers allowed in isNth, due to incorrect behavior found in webkit based browsers.

	//Basic Data types
	public static bool IsInteger(string strValue)
	{
		try
		{
			JavaNum.ParseInt(strValue);
			return true;
		}
		catch(Exception e)
		{
			return false;
		}
	}
	public static bool IsNumber(string strNumber)
	{
		try
		{
			bool containsE=false;
			string strDecimal,strInteger=null;
			if(strNumber.JIndexOf('e')>0)
			{
				containsE=true;
				strDecimal=strNumber.JSubstring(0,strNumber.JIndexOf('e'));
				strInteger=strNumber.JSubstring(strDecimal.JIndexOf('e')+1,strNumber.Length);
			}
			else if(strNumber.JIndexOf('E')>0)
			{
				containsE=true;
				strDecimal=strNumber.JSubstring(0,strNumber.JIndexOf('E'));
				strInteger=strNumber.JSubstring(strDecimal.JIndexOf('E')+1,strNumber.Length);
			}
			else
				strDecimal=strNumber;
			JavaNum.ParseDouble(strDecimal);
			if(containsE)
				return IsInteger(strInteger);
			else
				return true;
			}
		catch(Exception e)
		{
			return false;
		}
	}
	private static readonly HashSet<string> allowedUnits=new HashSet<string>();
	private static readonly bool __staticInit2 = StaticInit2();
	private static bool StaticInit2() {
		// W3C CSS Spec Section 5 (http://www.w3.org/TR/css3-values/)
		// "Distance Units: the '<length>' type"
		allowedUnits.JAdd("em");
		allowedUnits.JAdd("ex");
		allowedUnits.JAdd("ch");
		allowedUnits.JAdd("rem");
		allowedUnits.JAdd("cm");
		allowedUnits.JAdd("mm");
		allowedUnits.JAdd("in");
		allowedUnits.JAdd("pt");
		allowedUnits.JAdd("pc");
		allowedUnits.JAdd("px");
		allowedUnits.JAdd("vw");
		allowedUnits.JAdd("vh");
		allowedUnits.JAdd("vmin");
		allowedUnits.JAdd("vmax");
		return true;
	}
	public static bool IsPercentage(string value)
	{
		if (value.Length>=2 && value.JCharAt(value.Length-1)=='%') //Valid percentage X%
		{
			// Percentages are <number>%
			// That means they can be positive, negative, zero, >100%, and they can contain decimal points.
			try
			{
				JavaNum.ParseInt(value.JSubstring(0,value.Length-1));
				return true;
			}
			catch(Exception e) { }
			try
			{
				JavaNum.ParseDouble(value.JSubstring(0,value.Length-1));
				return true;
			}
			catch(Exception e) { }
		}
		return false;
	}

	public static bool IsLength(string value,bool isSVG) //SVG lengths allow % values
	{
		string lengthValue=null;
		value=value.JTrim();
		if (value.JIsEmpty()) {
			return false;
		}
		if (isSVG) {
			if (value.JCharAt(value.Length-1) == '%') {
				lengthValue = value.JSubstring(0, value.Length-1);
			}
		}
		bool units = false;
		if (lengthValue == null) { //Valid unit Vxx[x[x]] (where xx[x[x]] is unit) or V
			int pos = 0;
			int len = value.Length;
			for (int i = len - 1; i >= 0; i --) {
				char c = value.JCharAt(i);
				if ((c >= '0' && c <= '9') || c == '.') {
					pos = i + 1;
					break;
				}
			}
			if (len - pos > 0 && allowedUnits.JContains(value.JSubstring(pos))) {
				lengthValue = value.JSubstring(0, pos);
				units = true;
			} else {
				lengthValue = value;
			}
		}
		try
		{
			int x = JavaNum.ParseInt(lengthValue);
			if(!units && !isSVG && x != 0) return false;
			return true;
		}
		catch(Exception e){ }
		try
		{
			double dval=JavaNum.ParseDouble(lengthValue);
			if(!units && !isSVG && dval != 0) return false;
			if(!(double.IsInfinity(dval) || double.IsNaN(dval)))
				return true;
		}
		catch(Exception e){ }
		return false;
	}
	public static bool IsAngle(string value)
	{
		bool isValid=true;
		int index=-1;
		if(value.JContains("deg"))
		{
			index=value.JIndexOf("deg");
			string secondpart=value.JSubstring(index,value.Length).JTrim();
			if(!("deg".JEquals(secondpart)))
				isValid=false;
		}
		else if(value.JContains("grad"))
		{
			index=value.JIndexOf("grad");
			string secondpart=value.JSubstring(index,value.Length).JTrim();

			if(!("grad".JEquals(secondpart)))
				isValid=false;
		}
		else if(value.JContains("rad"))
		{
			index=value.JIndexOf("rad");
			string secondpart=value.JSubstring(index,value.Length).JTrim();

			if(!("rad".JEquals(secondpart)))
				isValid=false;
		}
		if(index!=-1 && isValid)
		{
			string firstPart=value.JSubstring(0,index);
			try
			{
				JavaNum.ParseFloat(firstPart);
				return true;
			}
			catch(Exception e)
			{
			}
		}
		return false;
	}
	private static readonly HashSet<string> SVGcolorKeywords=new HashSet<string>();
	private static readonly bool __staticInit3 = StaticInit3();
	private static bool StaticInit3() {
		SVGcolorKeywords.JAdd("aliceblue");
		SVGcolorKeywords.JAdd("antiquewhite");
		SVGcolorKeywords.JAdd("aqua");
		SVGcolorKeywords.JAdd("aquamarine");
		SVGcolorKeywords.JAdd("azure");
		SVGcolorKeywords.JAdd("beige");
		SVGcolorKeywords.JAdd("bisque");
		SVGcolorKeywords.JAdd("black");
		SVGcolorKeywords.JAdd("blanchedalmond");
		SVGcolorKeywords.JAdd("blue");
		SVGcolorKeywords.JAdd("blueviolet");
		SVGcolorKeywords.JAdd("brown");
		SVGcolorKeywords.JAdd("burlywood");
		SVGcolorKeywords.JAdd("cadetblue");
		SVGcolorKeywords.JAdd("chartreuse");
		SVGcolorKeywords.JAdd("chocolate");
		SVGcolorKeywords.JAdd("coral");
		SVGcolorKeywords.JAdd("cornflowerblue");
		SVGcolorKeywords.JAdd("cornsilk");
		SVGcolorKeywords.JAdd("crimson");
		SVGcolorKeywords.JAdd("cyan");
		SVGcolorKeywords.JAdd("darkblue");
		SVGcolorKeywords.JAdd("darkcyan");
		SVGcolorKeywords.JAdd("darkgoldenrod");
		SVGcolorKeywords.JAdd("darkgray");
		SVGcolorKeywords.JAdd("darkgreen");
		SVGcolorKeywords.JAdd("darkgrey");
		SVGcolorKeywords.JAdd("darkkhaki");
		SVGcolorKeywords.JAdd("darkmagenta");
		SVGcolorKeywords.JAdd("darkolivegreen");
		SVGcolorKeywords.JAdd("darkorange");
		SVGcolorKeywords.JAdd("darkorchid");
		SVGcolorKeywords.JAdd("darkred");
		SVGcolorKeywords.JAdd("darksalmon");
		SVGcolorKeywords.JAdd("darkseagreen");
		SVGcolorKeywords.JAdd("darkslateblue");
		SVGcolorKeywords.JAdd("darkslategray");
		SVGcolorKeywords.JAdd("darkslategrey");
		SVGcolorKeywords.JAdd("darkturquoise");
		SVGcolorKeywords.JAdd("darkviolet");
		SVGcolorKeywords.JAdd("deeppink");
		SVGcolorKeywords.JAdd("deepskyblue");
		SVGcolorKeywords.JAdd("dimgray");
		SVGcolorKeywords.JAdd("dimgrey");
		SVGcolorKeywords.JAdd("dodgerblue");
		SVGcolorKeywords.JAdd("firebrick");
		SVGcolorKeywords.JAdd("floralwhite");
		SVGcolorKeywords.JAdd("forestgreen");
		SVGcolorKeywords.JAdd("fuchsia");
		SVGcolorKeywords.JAdd("gainsboro");
		SVGcolorKeywords.JAdd("ghostwhite");
		SVGcolorKeywords.JAdd("gold");
		SVGcolorKeywords.JAdd("goldenrod");
		SVGcolorKeywords.JAdd("gray");
		SVGcolorKeywords.JAdd("grey");
		SVGcolorKeywords.JAdd("green");
		SVGcolorKeywords.JAdd("greenyellow");
		SVGcolorKeywords.JAdd("honeydew");
		SVGcolorKeywords.JAdd("hotpink");
		SVGcolorKeywords.JAdd("indianred");
		SVGcolorKeywords.JAdd("indigo");
		SVGcolorKeywords.JAdd("ivory");
		SVGcolorKeywords.JAdd("khaki");
		SVGcolorKeywords.JAdd("lavender");
		SVGcolorKeywords.JAdd("lavenderblush");
		SVGcolorKeywords.JAdd("lawngreen");
		SVGcolorKeywords.JAdd("lemonchiffon");
		SVGcolorKeywords.JAdd("lightblue");
		SVGcolorKeywords.JAdd("lightcoral");
		SVGcolorKeywords.JAdd("lightcyan");
		SVGcolorKeywords.JAdd("lightgoldenrodyellow");
		SVGcolorKeywords.JAdd("lightgray");
		SVGcolorKeywords.JAdd("lightgreen");
		SVGcolorKeywords.JAdd("lightgrey");
		SVGcolorKeywords.JAdd("lightpink");
		SVGcolorKeywords.JAdd("lightsalmon");
		SVGcolorKeywords.JAdd("lightseagreen");
		SVGcolorKeywords.JAdd("lightskyblue");
		SVGcolorKeywords.JAdd("lightslategray");
		SVGcolorKeywords.JAdd("lightslategrey");
		SVGcolorKeywords.JAdd("lightsteelblue");
		SVGcolorKeywords.JAdd("lightyellow");
		SVGcolorKeywords.JAdd("lime");
		SVGcolorKeywords.JAdd("limegreen");
		SVGcolorKeywords.JAdd("linen");
		SVGcolorKeywords.JAdd("magenta");
		SVGcolorKeywords.JAdd("maroon");
		SVGcolorKeywords.JAdd("mediumaquamarine");
		SVGcolorKeywords.JAdd("mediumblue");
		SVGcolorKeywords.JAdd("mediumorchid");
		SVGcolorKeywords.JAdd("thistle");
		SVGcolorKeywords.JAdd("tomato");
		SVGcolorKeywords.JAdd("turquoise");
		SVGcolorKeywords.JAdd("violet");
		SVGcolorKeywords.JAdd("wheat");
		SVGcolorKeywords.JAdd("white");
		SVGcolorKeywords.JAdd("whitesmoke");
		SVGcolorKeywords.JAdd("yellow");
		SVGcolorKeywords.JAdd("yellowgreen");
		SVGcolorKeywords.JAdd("rebeccapurple"); // CSS Colors Level 4: #663399
		return true;
	}
	private static readonly HashSet<string> CSScolorKeywords=new HashSet<string>();
	private static readonly bool __staticInit4 = StaticInit4();
	private static bool StaticInit4() {
		CSScolorKeywords.JAdd("aqua");
		CSScolorKeywords.JAdd("black");
		CSScolorKeywords.JAdd("blue");
		CSScolorKeywords.JAdd("fuchsia");
		CSScolorKeywords.JAdd("gray");
		CSScolorKeywords.JAdd("green");
		CSScolorKeywords.JAdd("lime");
		CSScolorKeywords.JAdd("maroon");
		CSScolorKeywords.JAdd("navy");
		CSScolorKeywords.JAdd("olive");
		CSScolorKeywords.JAdd("orange");
		CSScolorKeywords.JAdd("purple");
		CSScolorKeywords.JAdd("red");
		CSScolorKeywords.JAdd("silver");
		CSScolorKeywords.JAdd("teal");
		CSScolorKeywords.JAdd("white");
		CSScolorKeywords.JAdd("yellow");
		// as of CSS3 this is valid: http://www.w3.org/TR/css3-color/#transparent-def
		CSScolorKeywords.JAdd("transparent");
		return true;
	}
	private static readonly HashSet<string> CSSsystemColorKeywords=new HashSet<string>();
	private static readonly bool __staticInit5 = StaticInit5();
	private static bool StaticInit5() {
		CSScolorKeywords.JAdd("activeborder");
		CSScolorKeywords.JAdd("activecaption");
		CSScolorKeywords.JAdd("appworkspace");
		CSScolorKeywords.JAdd("background");
		CSScolorKeywords.JAdd("buttonface");
		CSScolorKeywords.JAdd("buttonhighlight");
		CSScolorKeywords.JAdd("buttonshadow");
		CSScolorKeywords.JAdd("buttontext");
		CSScolorKeywords.JAdd("captiontext");
		CSScolorKeywords.JAdd("graytext");
		CSScolorKeywords.JAdd("highlight");
		CSScolorKeywords.JAdd("highlighttext");
		CSScolorKeywords.JAdd("inactiveborder");
		CSScolorKeywords.JAdd("inactivecaption");
		CSScolorKeywords.JAdd("inactivecaptiontext");
		CSScolorKeywords.JAdd("infobackground");
		CSScolorKeywords.JAdd("infotext");
		CSScolorKeywords.JAdd("menu");
		CSScolorKeywords.JAdd("menutext");
		CSScolorKeywords.JAdd("scrollbar");
		CSScolorKeywords.JAdd("threeddarkshadow");
		CSScolorKeywords.JAdd("threedface");
		CSScolorKeywords.JAdd("threedhighlight");
		CSScolorKeywords.JAdd("threedlightshadow");
		CSScolorKeywords.JAdd("threedshadow");
		CSScolorKeywords.JAdd("window");
		CSScolorKeywords.JAdd("windowframe");
		CSScolorKeywords.JAdd("windowtext");
		return true;
	}
	public static bool IsValidCSSShape(string value)
	{
		if(value.JIndexOf("rect(")==0 && value.JIndexOf(')')==value.Length-1)
		{
			string[] shapeParts=value.JSubstring(5,value.Length-1).JSplit(",");
			if(shapeParts.Length==4)
			{
				foreach (string s__ in shapeParts)
				{ string s = s__;
					s = s.JTrim();
					if(!(s.JEqualsIgnoreCase("auto") || IsLength(s, false)))
						return false;
				}
				return true;
			}
		}
		return false;

	}
	private static readonly HashSet<string> cssMedia = new HashSet<string>();
	private static readonly bool __staticInit6 = StaticInit6();
	private static bool StaticInit6() {
	    cssMedia.JAddAll(JavaArrays.AsList("all", "aural", "braille", "embossed", "handheld", "print", "projection", "screen", "speech", "tty", "tv"));
		return true;
	}
	public static bool IsMedia(string media) {
		return cssMedia.JContains(media);
	}
	
	public static readonly JavaPattern hexColorPattern = JavaPattern.Compile("#(?>[0-9a-f]{8}|[0-9a-f]{6}|[0-9a-f]{3,4})", JavaPattern.CASE_INSENSITIVE);
	
	public static bool IsColor(string value)
	{
		value=value.JTrim().JToLowerCase();

		if(CSScolorKeywords.JContains(value) || CSSsystemColorKeywords.JContains(value) || SVGcolorKeywords.JContains(value))
			return true;

		if(value.JIndexOf('#')==0)
		{
			return hexColorPattern.Matcher(value).JMatches();
		}
		if((value.JStartsWith("rgb(") || value.JStartsWith("rgba(")) && value.JIndexOf(')')==value.Length-1)
		{
			// rgba is an alias to rgb
			if(value.JContains(","))
			{
				// Legacy format rgba(r,g,b,a)
				string[] colorParts=value.JSubstring(value.JIndexOf("(")+1,value.Length-1).JSplit(",");
				if(colorParts.Length!=3&&colorParts.Length!=4)
					return false;
				for(int i=0; i<3; i++)
				{
					if(!(IsPercentage(colorParts[i].JTrim()) || IsInteger(colorParts[i].JTrim())))
						return false;
				}
				if(colorParts.Length<=3 || IsNumber(colorParts[3]))
					return true;
			}else{
				if(value.JContains("/")){
					// Modern format rgba(r g b / a)
					string alphaPart=value.JSubstring(value.JIndexOf("/")+1,value.Length-1).JTrim();
					if(!alphaPart.JIsEmpty() && !IsPercentage(alphaPart) && !IsNumber(alphaPart) && !alphaPart.JEqualsIgnoreCase("none"))
						return false;
					value=value.JSubstring(0,value.JIndexOf("/"))+")"; // Strip alpha value, proceed to the following tests
				}
				// Modern format rgba(r g b)
				string[] colorParts=value.JSubstring(value.JIndexOf("(")+1,value.Length-1).JSplit(" ");
				if(colorParts.Length!=3) {
					return false;
				}
				for(int i=0; i<3; i++)
				{
					string trimmed = colorParts[i].JTrim();
					if(!(trimmed.JEqualsIgnoreCase("none") || IsPercentage(trimmed) || (IsInteger(trimmed) && IsIntegerInRange(trimmed, 0, 255))))
						return false;
				}
				return true;
			}
		}

		if(value.JIndexOf("hsl(")==0 && value.JIndexOf(')')==value.Length-1)
		{
			string[] colorParts = value.JSubstring(4, value.Length - 1).JSplit(",");
			if (colorParts.Length != 3) {
			    return false;
			}

			if(IsNumber(colorParts[0]) && IsPercentage(colorParts[1]) && IsPercentage(colorParts[2]))
			    return true;
		}

		if(value.JIndexOf("hsla(")==0 && value.JIndexOf(')')==value.Length-1)
		{
			string[] colorParts = value.JSubstring(5, value.Length - 1).JSplit(",");
			if (colorParts.Length != 4) {
			    return false;
			}

			if(IsNumber(colorParts[0]) && IsPercentage(colorParts[1]) && IsPercentage(colorParts[2]) && IsNumber(colorParts[3]))
			    return true;
		}

		return false;
	}
	
	public static bool IsCSSTransform(string value) {
	    value = value.JTrim();
	    if(logDEBUG) Logger.Debug(typeof(FilterUtils), "isCSSTransform(\""+value+"\")");
	    
	    if(value.JIndexOf("matrix(")==0 && value.JIndexOf(')')==value.Length-1)
	    {
		string[] parts = value.JSubstring(7, value.Length - 1).JSplit(",");
		if (parts.Length != 6) {
		    return false;
		}

		bool isValid = true;
		for (int i = 0; i < parts.Length && isValid; i++) {
		    if (!IsNumber(parts[i].JTrim())) {
			isValid = false;
		    }
		}
		if (isValid) {
		    if(logDEBUG) Logger.Debug(typeof(FilterUtils), "isCSSTransform found a matrix()");
		    return true;
		}
	    }

	    if(value.JIndexOf("translateX(")==0 && value.JIndexOf(')')==value.Length-1)
	    {
		string part = value.JSubstring(11, value.Length - 1);
		if (IsPercentage(part.JTrim()) || IsLength(part.JTrim(), false)) {
		    if(logDEBUG) Logger.Debug(typeof(FilterUtils), "isCSSTransform found a translateX()");
		    return true;
		}
	    }

	    if(value.JIndexOf("translateY(")==0 && value.JIndexOf(')')==value.Length-1)
	    {
		string part = value.JSubstring(11, value.Length - 1);
		if (IsPercentage(part.JTrim()) || IsLength(part.JTrim(), false)) {
		    if(logDEBUG) Logger.Debug(typeof(FilterUtils), "isCSSTransform found a translateY()");
		    return true;
		}
	    }

	    if(value.JIndexOf("translate(")==0 && value.JIndexOf(')')==value.Length-1)
	    {
		string[] parts = value.JSubstring(10, value.Length - 1).JSplit(",");
		if (parts.Length == 1 && (IsPercentage(parts[0].JTrim()) || IsLength(parts[0].JTrim(), false))) {
		    if(logDEBUG) Logger.Debug(typeof(FilterUtils), "isCSSTransform found a translate()");
		    return true;
		}else if (parts.Length == 2 && (IsPercentage(parts[0].JTrim()) || IsLength(parts[0].JTrim(), false)) && (IsPercentage(parts[1].JTrim()) || IsLength(parts[1].JTrim(), false))) {
		    if(logDEBUG) Logger.Debug(typeof(FilterUtils), "isCSSTransform found a translate()");
		    return true;
		}
	    }

	    if(value.JIndexOf("scale(")==0 && value.JIndexOf(')')==value.Length-1)
	    {
		string[] parts = value.JSubstring(6, value.Length - 1).JSplit(",");
		if (parts.Length == 1 && IsNumber(parts[0].JTrim())) {
		    if(logDEBUG) Logger.Debug(typeof(FilterUtils), "isCSSTransform found a scale()");
		    return true;
		}else if (parts.Length == 2 && IsNumber(parts[0].JTrim()) && IsNumber(parts[1].JTrim())) {
		    if(logDEBUG) Logger.Debug(typeof(FilterUtils), "isCSSTransform found a scale()");
		    return true;
		}
	    }
	    
	    if(value.JIndexOf("scaleX(")==0 && value.JIndexOf(')')==value.Length-1)
	    {
		string part = value.JSubstring(7, value.Length - 1);
		if (IsNumber(part.JTrim())) {
		    if(logDEBUG) Logger.Debug(typeof(FilterUtils), "isCSSTransform found a scaleX()");
		    return true;
		}
	    }

	    if(value.JIndexOf("scaleY(")==0 && value.JIndexOf(')')==value.Length-1)
	    {
		string part = value.JSubstring(7, value.Length - 1);
		if (IsNumber(part.JTrim())) {
		    if(logDEBUG) Logger.Debug(typeof(FilterUtils), "isCSSTransform found a scaleY()");
		    return true;
		}
	    }

	    if(value.JIndexOf("rotate(")==0 && value.JIndexOf(')')==value.Length-1)
	    {
		string part = value.JSubstring(7, value.Length - 1);
		if (IsAngle(part.JTrim())) {
		    if(logDEBUG) Logger.Debug(typeof(FilterUtils), "isCSSTransform found a rotate()");
		    return true;
		}
	    }

	    if(value.JIndexOf("skewX(")==0 && value.JIndexOf(')')==value.Length-1)
	    {
		string part = value.JSubstring(6, value.Length - 1);
		if (IsNumber(part.JTrim()) || IsAngle(part.JTrim())) {
		    if(logDEBUG) Logger.Debug(typeof(FilterUtils), "isCSSTransform found a skewX()");
		    return true;
		}
	    }

	    if(value.JIndexOf("skewY(")==0 && value.JIndexOf(')')==value.Length-1)
	    {
		string part = value.JSubstring(6, value.Length - 1);
		if (IsNumber(part.JTrim()) || IsAngle(part.JTrim())) {
		    if(logDEBUG) Logger.Debug(typeof(FilterUtils), "isCSSTransform found a skewY()");
		    return true;
		}
	    }

	    if(value.JIndexOf("skew(")==0 && value.JIndexOf(')')==value.Length-1)
	    {
		string[] parts = value.JSubstring(5, value.Length - 1).JSplit(",");
		if (parts.Length == 1 && (IsNumber(parts[0].JTrim()) || IsAngle(parts[0].JTrim()))) {
		    if(logDEBUG) Logger.Debug(typeof(FilterUtils), "isCSSTransform found a skew()");
		    return true;
		}else if (parts.Length == 2 && (IsNumber(parts[0].JTrim()) || IsAngle(parts[0].JTrim())) && (IsNumber(parts[1].JTrim()) || IsAngle(parts[0].JTrim()))) {
		    if(logDEBUG) Logger.Debug(typeof(FilterUtils), "isCSSTransform found a skew()");
		    return true;
		}
	    }

	    return false;
	}

	public static bool IsFrequency(string value)
	{
		string firstPart;
		value=value.JTrim().JToLowerCase();
		bool isValidFrequency=true;
		if(value.JContains("khz"))
		{
			int index=value.JIndexOf("khz");
			firstPart=value.JSubstring(0,index).JTrim();
			if(!("khz".JEquals(value.JSubstring(index,value.Length).JTrim())))
			{
				isValidFrequency=false;
			}

		}
		else if(value.JContains("hz"))
		{
			int index=value.JIndexOf("hz");
			firstPart=value.JSubstring(0,index).JTrim();
			if(!("hz".JEquals(value.JSubstring(index,value.Length).JTrim())))
			{
				isValidFrequency=false;
			}

		}
		else
			firstPart=value.JTrim();
		if(isValidFrequency)
		{
			try
			{
				float temp=JavaNum.ParseFloat(firstPart);
				if(temp>0)
					return true;
			}
			catch(Exception e)
			{
			}
		}
		return false;
	}
	public static bool IsTime(string value)
	{
		value=value.JToLowerCase();
		string intValue;
		if(value.JContains("ms") && value.Length>2)
			intValue=value.JSubstring(0,value.Length-2);
		else if(value.JIndexOf('s')>-1 && value.Length>1)
			intValue=value.JSubstring(0,value.Length-1);
		else
			return false;
		return IsNumber(intValue);
	}
	public static string[] RemoveWhiteSpace(string[] values, bool stripQuotes)
	{
		if(values==null) return null;
		List<string> arrayToReturn=new List<string>();
		foreach (string value__ in values)
		{ string value = value__;
			value = value.JTrim();
			if(stripQuotes)
				value = CSSTokenizerFilter.RemoveOuterQuotes(value).JTrim();
			if(value!=null && !(value.JTrim().JIsEmpty()))
				arrayToReturn.JAdd(value);
		}
		return arrayToReturn.ToArray();
	}
	public static string SanitizeURI(IFilterCallback cb,string URI)
	{
		try
		{
		return cb.ProcessURI(URI, null);
		}
		catch(Exception e)
		{
			return "";
		}
	}
	public static bool IsURI(IFilterCallback cb,string URI)
	{
		return URI.JEquals(SanitizeURI(cb,URI));
	}
	public static string[] SplitOnCharArray(string value,string splitOn)
	{
		List<string> pointPairs=new List<string>();
		//Creating HashMap for faster search operation
		int i;
		int prev=0;
		for(i=0;i<value.Length;i++)
		{
			if(splitOn.JIndexOf(value.JCharAt(i))!=-1)
			{
				pointPairs.JAdd(value.JSubstring(prev,i));
				while(i<value.Length && splitOn.JIndexOf(value.JCharAt(i))!=-1)
				{
					i++;
				}
				prev=i;
				i--;
			}
		}
		bool isLastElement=false;
		for(i=prev;i<value.Length;i++)
		{
			if(splitOn.JIndexOf(value.JCharAt(i))==-1)
			{
				isLastElement=true;
				break;
			}
		}
		if(isLastElement)
		{
			pointPairs.JAdd(value.JSubstring(prev,value.Length));
		}
		return pointPairs.ToArray();
	}
	public static bool IsPointPair(string value)
	{
		string[] pointPairs=SplitOnCharArray(value," \n\t");
		foreach (string pointPair in pointPairs)
		{
			string[] strParts=pointPair.JSplit(",");
			if(strParts.Length!=2)
				return false;
			try
			{
				JavaNum.ParseFloat(strParts[0]);
				JavaNum.ParseFloat(strParts[1]);
			}
			catch(Exception e)
			{
				return false;
			}
		}
		return true;
	}
	public static bool IsIntegerInRange(string strValue, int min, int max)
	{
		try
		{
			// Strip any leading '+' character, because Integer.parseInt handles it differently between Java 6 (fails) and 7 (succeeds).
			if(strValue.Length>1 && strValue.JCharAt(0)=='+' && char.IsDigit(strValue.JCharAt(1)))
			{
				strValue = strValue.JSubstring(1,strValue.Length);
			}
			
			int value = JavaNum.ParseInt(strValue);
			return (value>=min && value<=max);
		}
		catch(Exception e)
		{
			return false;
		}
	}
	public static bool IsNth(string value)
	{
		if(value.JEquals("odd") || value.JEquals("even") || IsIntegerInRange(value, -MAX_NTH, MAX_NTH))
		{
			return true;
		}
		else
		{
			// Check if value has the form "an+b" - where a and b can be any in range integer.
			int nIndex=value.JIndexOf('n');
			if(nIndex!=-1)
			{
				int aLength=nIndex;
				if(aLength==0 || (aLength==1 && value.JCharAt(0)=='-') || IsIntegerInRange(value.JSubstring(0,aLength), -MAX_NTH, MAX_NTH))
				{
					int bIndex=nIndex+1;
					int bLength=value.Length-bIndex;
					if(bLength==0 || ((value.JCharAt(bIndex)=='+' || value.JCharAt(bIndex)=='-') && IsIntegerInRange(value.JSubstring(bIndex,value.Length), -MAX_NTH, MAX_NTH)))
					{
						return true;
					}
				}
			}
		}
		return false;
	}
//	public static HTMLNode getHTMLNodeFromElement(Element node)
//	{
//		String[] propertyName=new String[node.getAttributes().size()];
//		String[] propertyValue=new String[node.getAttributes().size()];
//		int index=0;
//		List<Attribute> attrList=node.getAttributes();
//		for(Attribute currentAttr:attrList)
//		{
//			propertyName[index]=currentAttr.getName();
//			propertyValue[index]=currentAttr.getValue();
//		}
//		return new HTMLNode(node.getName(),propertyName,propertyValue,node.getValue());
//	}	
}
