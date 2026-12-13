namespace Freenet.Tests;

/// <summary>Converted from freenet.test.UTFUtil: character tables shared by encoder/decoder tests.</summary>
public static class UTFUtil
{
    public static readonly char[] ALL_CHARACTERS;

    static UTFUtil()
    {
        ALL_CHARACTERS = new char[char.MaxValue - char.MinValue + 1];
        for (int i = 0; i <= char.MaxValue - char.MinValue; ++i)
        {
            int characterValue = char.MinValue + i;
            // The low and high surrogates are no valid unicode characters.
            if (characterValue >= 0xDC00 && characterValue <= 0xDFFF) ALL_CHARACTERS[i] = ' ';
            else if (characterValue >= 0xD800 && characterValue <= 0xDBFF) ALL_CHARACTERS[i] = ' ';
            else ALL_CHARACTERS[i] = (char)characterValue;
        }
    }

    /// <summary>printable ascii symbols</summary>
    public static readonly char[] PRINTABLE_ASCII = {
		' ','!','@','#','$','%','^','&','(',')','+','=','{','}','[',']',':',';','\\','\"','\'',
		',','<','>','.','?','~','`'};

    /// <summary>stressed UTF chars values</summary>
    public static readonly char[] STRESSED_UTF = { 
		
		'\u00c9','\u00e2','\u00fb','\u0114','\u012d','\u0146','\u015f','\u00ca','\u00e3','\u00fc',
		'\u0115','\u012e','\u0147','\u0160','\u00cb','\u00e4','\u00fd','\u0116','\u012f','\u0148',
		'\u0161','\u00cc','\u00e5','\u00fe','\u0117','\u0130','\u0149','\u0162','\u00cd','\u00e6',
		'\u00ff','\u0118','\u0131','\u014a','\u0163','\u00ce','\u00e7','\u0100','\u0119','\u0132',
		'\u014b','\u0164','\u00cf','\u00e8','\u0101','\u011a','\u0133','\u014c','\u0165','\u00d0',
		'\u00e9','\u0102','\u011b','\u0134','\u014d','\u0166','\u00d1','\u00ea','\u0103','\u011c',
		'\u0135','\u014e','\u0167',
		
		'\u00d2','\u00eb','\u0104','\u011d','\u0136','\u014f','\u0168','\u00d3','\u00ec','\u0105',
		'\u011e','\u0137','\u0150','\u0169','\u00d4','\u00ed','\u0106','\u011f','\u0138','\u0151',
		'\u016a','\u00d5','\u00ee','\u0107','\u0120','\u0139','\u0152','\u016b','\u00d6','\u00ef',
		'\u0108','\u0121','\u013a','\u0153','\u016c','\u00d7','\u00f0','\u0109','\u0122','\u013b',
		'\u0154','\u016d','\u00d8','\u00f1','\u010a','\u0123','\u013c','\u0155','\u016e','\u00d9',
		'\u00f2','\u010b','\u0124','\u013d','\u0156','\u016f','\u00da','\u00f3','\u010c','\u0125',
		'\u013e','\u0157','\u0170',
		
		'\u00db','\u00f4','\u010d','\u0126','\u013f','\u0158','\u0171','\u00dc','\u00f5','\u010e',
		'\u0127','\u0140','\u0159','\u0172','\u00dd','\u00f6','\u010f','\u0128','\u0141','\u015a',
		'\u0173','\u00de','\u00f7','\u0110','\u0129','\u0142','\u015b','\u0174','\u00df','\u00f8',
		'\u0111','\u012a','\u0143','\u015c','\u0175','\u00e0','\u00f9','\u0112','\u012b','\u0144',
		'\u015d','\u0176','\u00e1','\u00fa','\u0113','\u012c','\u0145','\u015e','\u0177'};

    /// <summary>HTML entities and their UTF characters: { utf, entity }.</summary>
    public static readonly string[][] HTML_ENTITIES_UTF = {
		
		new[] {"\u00a1","&iexcl;"},new[] {"\u00a2","&cent;"},new[] {"\u00a3","&pound;"},new[] {"\u00a4","&curren;"},
		new[] {"\u00a5","&yen;"},new[] {"\u00a6","&brvbar;"},new[] {"\u00a7","&sect;"},new[] {"\u00a8","&uml;"},
		new[] {"\u00a9","&copy;"},new[] {"\u00aa","&ordf;"},new[] {"\u00ab","&laquo;"},new[] {"\u00ac","&not;"},
		new[] {"\u00ad","&shy;"},new[] {"\u00ae","&reg;"},new[] {"\u00af","&macr;"},
		new[] {"\u00b0","&deg;"},new[] {"\u00b1","&plusmn;"},new[] {"\u00b2","&sup2;"},new[] {"\u00b3","&sup3;"},
		new[] {"\u00b4","&acute;"},new[] {"\u00b5","&micro;"},new[] {"\u00b6","&para;"},new[] {"\u00b7","&middot;"},
		new[] {"\u00b8","&cedil;"},new[] {"\u00b9","&sup1;"},new[] {"\u00ba","&ordm;"},new[] {"\u00bb","&raquo;"},
		new[] {"\u00bc","&frac14;"},new[] {"\u00bd","&frac12;"},new[] {"\u00be","&frac34;"},new[] {"\u00bf","&iquest;"},
		
		new[] {"\u00c0","&Agrave;"},new[] {"\u00c1","&Aacute;"},new[] {"\u00c2","&Acirc;"},new[] {"\u00c3","&Atilde;"},
		new[] {"\u00c4","&Auml;"},new[] {"\u00c5","&Aring;"},new[] {"\u00c6","&AElig;"},new[] {"\u00c7","&Ccedil;"},
		new[] {"\u00c8","&Egrave;"},new[] {"\u00c9","&Eacute;"},new[] {"\u00ca","&Ecirc;"},new[] {"\u00cb","&Euml;"},
		new[] {"\u00cc","&Igrave;"},new[] {"\u00cd","&Iacute;"},new[] {"\u00ce","&Icirc;"},new[] {"\u00cf","&Iuml;"},
		new[] {"\u00d0","&ETH;"},new[] {"\u00d1","&Ntilde;"},new[] {"\u00d2","&Ograve;"},new[] {"\u00d3","&Oacute;"},
		new[] {"\u00d4","&Ocirc;"},new[] {"\u00d5","&Otilde;"},new[] {"\u00d6","&Ouml;"},new[] {"\u00d7","&times;"},
		new[] {"\u00d8","&Oslash;"},new[] {"\u00d9","&Ugrave;"},new[] {"\u00da","&Uacute;"},new[] {"\u00db","&Ucirc;"},
		new[] {"\u00dc","&Uuml;"},new[] {"\u00dd","&Yacute;"},new[] {"\u00de","&THORN;"},new[] {"\u00df","&szlig;"},
		new[] {"\u00e0","&agrave;"},new[] {"\u00e1","&aacute;"},new[] {"\u00e2","&acirc;"},new[] {"\u00e3","&atilde;"},
		new[] {"\u00e4","&auml;"},new[] {"\u00e5","&aring;"},new[] {"\u00e6","&aelig;"},new[] {"\u00e7","&ccedil;"},
		new[] {"\u00e8","&egrave;"},new[] {"\u00e9","&eacute;"},new[] {"\u00ea","&ecirc;"},new[] {"\u00eb","&euml;"},
		new[] {"\u00ec","&igrave;"},new[] {"\u00ed","&iacute;"},new[] {"\u00ee","&icirc;"},new[] {"\u00ef","&iuml;"},
		new[] {"\u00f0","&eth;"},new[] {"\u00f1","&ntilde;"},
		new[] {"\u00f2","&ograve;"},new[] {"\u00f3","&oacute;"},new[] {"\u00f4","&ocirc;"},new[] {"\u00f5","&otilde;"},
		new[] {"\u00f6","&ouml;"},new[] {"\u00f7","&divide;"},new[] {"\u00f8","&oslash;"},
		new[] {"\u00f9","&ugrave;"},new[] {"\u00fa","&uacute;"},new[] {"\u00fb","&ucirc;"},new[] {"\u00fc","&uuml;"},
		new[] {"\u00fd","&yacute;"},new[] {"\u00fe","&thorn;"},new[] {"\u00ff","&yuml;"},
		
		new[] {"\u0391","&Alpha;"},new[] {"\u0392","&Beta;"},new[] {"\u0393","&Gamma;"},new[] {"\u0394","&Delta;"},
		new[] {"\u0395","&Epsilon;"},new[] {"\u0396","&Zeta;"},new[] {"\u0397","&Eta;"},new[] {"\u0398","&Theta;"},
		new[] {"\u0399","&Iota;"},new[] {"\u039a","&Kappa;"},new[] {"\u039b","&Lambda;"},new[] {"\u039c","&Mu;"},
		new[] {"\u039d","&Nu;"},new[] {"\u039e","&Xi;"},new[] {"\u039f","&Omicron;"},new[] {"\u03a0","&Pi;"},
		new[] {"\u03a1","&Rho;"},new[] {"\u03a3","&Sigma;"},new[] {"\u03a4","&Tau;"},new[] {"\u03a5","&Upsilon;"},
		new[] {"\u03a6","&Phi;"},new[] {"\u03a7","&Chi;"},new[] {"\u03a8","&Psi;"},new[] {"\u03a9","&Omega;"},
		new[] {"\u03b1","&alpha;"},new[] {"\u03b2","&beta;"},new[] {"\u03b3","&gamma;"},new[] {"\u03b4","&delta;"},
		new[] {"\u03b5","&epsilon;"},new[] {"\u03b6","&zeta;"},new[] {"\u03b7","&eta;"},new[] {"\u03b8","&theta;"},
		new[] {"\u03b9","&iota;"},new[] {"\u03ba","&kappa;"},new[] {"\u03bb","&lambda;"},new[] {"\u03bc","&mu;"},
		new[] {"\u03bd","&nu;"},new[] {"\u03be","&xi;"},new[] {"\u03bf","&omicron;"},new[] {"\u03c0","&pi;"},
		new[] {"\u03c1","&rho;"},new[] {"\u03c2","&sigmaf;"},new[] {"\u03c3","&sigma;"},new[] {"\u03c4","&tau;"},
		new[] {"\u03c5","&upsilon;"},new[] {"\u03c6","&phi;"},new[] {"\u03c7","&chi;"},new[] {"\u03c8","&psi;"},
		new[] {"\u03c9","&omega;"},new[] {"\u03d1","&thetasym;"},new[] {"\u03d2","&upsih;"},new[] {"\u03d6","&piv;"},
		
		new[] {"\u2022","&bull;"},new[] {"\u2026","&hellip;"},new[] {"\u2032","&prime;"},new[] {"\u2033","&Prime;"},
		new[] {"\u203e","&oline;"},new[] {"\u2044","&frasl;"},
		
		new[] {"\u2118","&weierp;"},new[] {"\u2111","&image;"},new[] {"\u211c","&real;"},new[] {"\u2122","&trade;"},
		new[] {"\u2135","&alefsym;"},
		
		new[] {"\u2190","&larr;"},new[] {"\u2191","&uarr;"},new[] {"\u2192","&rarr;"},new[] {"\u2193","&darr;"},
		new[] {"\u2194","&harr;"},new[] {"\u21b5","&crarr;"},new[] {"\u21d0","&lArr;"},new[] {"\u21d1","&uArr;"},
		new[] {"\u21d2","&rArr;"},new[] {"\u21d3","&dArr;"},new[] {"\u21d4","&hArr;"},
		
		new[] {"\u2200","&forall;"},new[] {"\u2202","&part;"},new[] {"\u2203","&exist;"},new[] {"\u2205","&empty;"},
		new[] {"\u2207","&nabla;"},new[] {"\u2208","&isin;"},new[] {"\u2209","&notin;"},new[] {"\u220b","&ni;"},
		new[] {"\u220f","&prod;"},new[] {"\u2211","&sum;"},new[] {"\u2212","&minus;"},new[] {"\u2217","&lowast;"},
		new[] {"\u221a","&radic;"},new[] {"\u221d","&prop;"},new[] {"\u221e","&infin;"},new[] {"\u2220","&ang;"},
		new[] {"\u2227","&and;"},new[] {"\u2228","&or;"},new[] {"\u2229","&cap;"},new[] {"\u222a","&cup;"},
		new[] {"\u222b","&int;"},new[] {"\u2234","&there4;"},new[] {"\u223c","&sim;"},new[] {"\u2245","&cong;"},
		new[] {"\u2248","&asymp;"},new[] {"\u2260","&ne;"},new[] {"\u2261","&equiv;"},new[] {"\u2264","&le;"},
		new[] {"\u2265","&ge;"},new[] {"\u2282","&sub;"},new[] {"\u2283","&sup;"},new[] {"\u2284","&nsub;"},
		new[] {"\u2286","&sube;"},new[] {"\u2287","&supe;"},new[] {"\u2295","&oplus;"},new[] {"\u2297","&otimes;"},
		new[] {"\u22a5","&perp;"},new[] {"\u22c5","&sdot;"},
		
		new[] {"\u2308","&lceil;"},new[] {"\u2309","&rceil;"},new[] {"\u230a","&lfloor;"},new[] {"\u230b","&rfloor;"},
		new[] {"\u2329","&lang;"},new[] {"\u232a","&rang;"},
		
		new[] {"\u25ca","&loz;"},new[] {"\u2660","&spades;"},new[] {"\u2663","&clubs;"},new[] {"\u2665","&hearts;"},
		new[] {"\u2666","&diams;"},
		
		new[] {"\u0152","&OElig;"},new[] {"\u0153","&oelig;"},new[] {"\u0160","&Scaron;"},new[] {"\u0161","&scaron;"},
		new[] {"\u0178","&Yuml;"},
		
		new[] {"\u02c6","&circ;"},new[] {"\u02dc","&tilde;"},
		
		new[] {"\u2002","&ensp;"},new[] {"\u2003","&emsp;"},new[] {"\u2009","&thinsp;"},new[] {"\u200c","&zwnj;"},
		new[] {"\u200d","&zwj;"},new[] {"\u200e","&lrm;"},new[] {"\u200f","&rlm;"},new[] {"\u2013","&ndash;"},
		new[] {"\u2014","&mdash;"},new[] {"\u2018","&lsquo;"},new[] {"\u2019","&rsquo;"},new[] {"\u201a","&sbquo;"},
		new[] {"\u201c","&ldquo;"},new[] {"\u201d","&rdquo;"},new[] {"\u201e","&bdquo;"},new[] {"\u2020","&dagger;"},
		new[] {"\u2021","&Dagger;"},new[] {"\u2030","&permil;"},new[] {"\u2039","&lsaquo;"},new[] {"\u203a","&rsaquo;"},
		new[] {"\u20ac","&euro;"}
	};
}
