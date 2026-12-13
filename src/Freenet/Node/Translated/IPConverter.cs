using Freenet.Keys;
using Freenet.Node;
using Freenet.Client;
using Freenet.Client.Events;
using Freenet.Support.Api;
using Freenet.Support.IO;
using Freenet.Support.Mathematics;
using Freenet.Support.Transport.IP;
using Freenet.Store;
using Freenet.Crypt;
using Freenet.Client.Async;
using Freenet.IO;
using Freenet.IO.Comm;
using Freenet.IO.Xfer;
using Freenet.Config;
using Freenet.L10n;
using Freenet.Node.UserAlerts;
using Freenet.Node.Stats;
using Freenet.Node.Probe;
using Freenet.Client.Filter;
using Freenet.Store.Caching;
using Freenet.Pluginmanager;
using Freenet.Node.Diagnostics;
using Freenet.Node.Diagnostics.Threads;
using Freenet.Clients.Http;
using Freenet.Clients.Fcp;
using Freenet.Node.Updater;
using Freenet.Clients.Http.Bookmark;
using Freenet.Clients.Http.Wizardsteps;
using Freenet.Support.Compress;
using Freenet.Crypt.Ciphers;
using Freenet.Store.SaltedHash;
using Freenet.Clients.Http.Complexhtmlnodes;
using Freenet.Support.Transport.IP;
using Freenet.Store.Caching;
using Freenet.Clients.Http.Updateableelements;
using Freenet.Clients.Http.Ajaxpush;
using Freenet.Clients.Http.Geoip;
using Freenet.Clients.Http.Utils;
using System.Text;
using Freenet.Compat;
using Freenet.Support.IO;
using Freenet.L10n;
using Freenet.Support;

namespace Freenet.Clients.Http.Geoip;

public partial class IPConverter {
	// Regex indicating ipranges start
	private const string START = "##start##";
	internal int MAX_ENTRIES = 100;
	// Local cache
	private readonly IDictionary<int, Country> cache;
	// Cached DB file content
	private SoftReference<Cache> fullCache;
	// Reference to singleton object
	private static IPConverter instance;
	// File containing IP ranges
	private FileInfo dbFile;
	private bool dbFileCorrupt;

	public partial class Country : JavaEnum<Country> {
	public static readonly Country L0 = new Country(0, "L0", "localhost");
	public static readonly Country I0 = new Country(1, "I0", "IntraNet");
	public static readonly Country A1 = new Country(2, "A1", "Anonymous Proxy");
	public static readonly Country A2 = new Country(3, "A2", "Satellite Provider");
	public static readonly Country AP = new Country(4, "AP", "AP Asia/Pacific Region");
	public static readonly Country AF = new Country(5, "AF", "AFGHANISTAN");
	public static readonly Country AX = new Country(6, "AX", "ALAND ISLANDS");
	public static readonly Country AL = new Country(7, "AL", "ALBANIA");
	public static readonly Country AN = new Country(8, "AN", "NETHERLANDS ANTILLES");
	public static readonly Country DZ = new Country(9, "DZ", "ALGERIA");
	public static readonly Country AS = new Country(10, "AS", "AMERICAN SAMOA");
	public static readonly Country AD = new Country(11, "AD", "ANDORRA");
	public static readonly Country AO = new Country(12, "AO", "ANGOLA");
	public static readonly Country AI = new Country(13, "AI", "ANGUILLA");
	public static readonly Country AQ = new Country(14, "AQ", "ANTARCTICA");
	public static readonly Country AG = new Country(15, "AG", "ANTIGUA AND BARBUDA");
	public static readonly Country AR = new Country(16, "AR", "ARGENTINA");
	public static readonly Country AM = new Country(17, "AM", "ARMENIA");
	public static readonly Country AW = new Country(18, "AW", "ARUBA");
	public static readonly Country AU = new Country(19, "AU", "AUSTRALIA");
	public static readonly Country AT = new Country(20, "AT", "AUSTRIA");
	public static readonly Country AZ = new Country(21, "AZ", "AZERBAIJAN");
	public static readonly Country BS = new Country(22, "BS", "BAHAMAS");
	public static readonly Country BH = new Country(23, "BH", "BAHRAIN ");
	public static readonly Country BD = new Country(24, "BD", "BANGLADESH ");
	public static readonly Country BB = new Country(25, "BB", "BARBADOS ");
	public static readonly Country BY = new Country(26, "BY", "BELARUS ");
	public static readonly Country BE = new Country(27, "BE", "BELGIUM ");
	public static readonly Country BZ = new Country(28, "BZ", "BELIZE ");
	public static readonly Country BJ = new Country(29, "BJ", "BENIN ");
	public static readonly Country BM = new Country(30, "BM", "BERMUDA ");
	public static readonly Country BT = new Country(31, "BT", "BHUTAN ");
	public static readonly Country BO = new Country(32, "BO", "BOLIVIA, PLURINATIONAL STATE OF ");
	public static readonly Country BQ = new Country(33, "BQ", "BONAIRE, SAINT EUSTATIUS AND SABA ");
	public static readonly Country BA = new Country(34, "BA", "BOSNIA AND HERZEGOVINA ");
	public static readonly Country BW = new Country(35, "BW", "BOTSWANA ");
	public static readonly Country BV = new Country(36, "BV", "BOUVET ISLAND ");
	public static readonly Country BR = new Country(37, "BR", "BRAZIL ");
	public static readonly Country IO = new Country(38, "IO", "BRITISH INDIAN OCEAN TERRITORY ");
	public static readonly Country BN = new Country(39, "BN", "BRUNEI DARUSSALAM ");
	public static readonly Country BG = new Country(40, "BG", "BULGARIA ");
	public static readonly Country BF = new Country(41, "BF", "BURKINA FASO ");
	public static readonly Country BI = new Country(42, "BI", "BURUNDI ");
	public static readonly Country KH = new Country(43, "KH", "CAMBODIA ");
	public static readonly Country CM = new Country(44, "CM", "CAMEROON ");
	public static readonly Country CA = new Country(45, "CA", "CANADA ");
	public static readonly Country CV = new Country(46, "CV", "CAPE VERDE ");
	public static readonly Country KY = new Country(47, "KY", "CAYMAN ISLANDS ");
	public static readonly Country CF = new Country(48, "CF", "CENTRAL AFRICAN REPUBLIC ");
	public static readonly Country TD = new Country(49, "TD", "CHAD ");
	public static readonly Country CL = new Country(50, "CL", "CHILE ");
	public static readonly Country CN = new Country(51, "CN", "CHINA ");
	public static readonly Country CX = new Country(52, "CX", "CHRISTMAS ISLAND ");
	public static readonly Country CC = new Country(53, "CC", "COCOS (KEELING) ISLANDS ");
	public static readonly Country CO = new Country(54, "CO", "COLOMBIA ");
	public static readonly Country KM = new Country(55, "KM", "COMOROS ");
	public static readonly Country CG = new Country(56, "CG", "CONGO ");
	public static readonly Country CD = new Country(57, "CD", "CONGO, THE DEMOCRATIC REPUBLIC OF THE ");
	public static readonly Country CK = new Country(58, "CK", "COOK ISLANDS ");
	public static readonly Country CR = new Country(59, "CR", "COSTA RICA ");
	public static readonly Country CI = new Country(60, "CI", "COTE D'IVOIRE ");
	public static readonly Country HR = new Country(61, "HR", "CROATIA ");
	public static readonly Country CU = new Country(62, "CU", "CUBA ");
	public static readonly Country CW = new Country(63, "CW", "CURACAO ");
	public static readonly Country CY = new Country(64, "CY", "CYPRUS ");
	public static readonly Country CZ = new Country(65, "CZ", "CZECH REPUBLIC ");
	public static readonly Country DK = new Country(66, "DK", "DENMARK ");
	public static readonly Country DJ = new Country(67, "DJ", "DJIBOUTI ");
	public static readonly Country DM = new Country(68, "DM", "DOMINICA ");
	public static readonly Country DO = new Country(69, "DO", "DOMINICAN REPUBLIC ");
	public static readonly Country EC = new Country(70, "EC", "ECUADOR ");
	public static readonly Country EG = new Country(71, "EG", "EGYPT ");
	public static readonly Country SV = new Country(72, "SV", "EL SALVADOR ");
	public static readonly Country GQ = new Country(73, "GQ", "EQUATORIAL GUINEA ");
	public static readonly Country ER = new Country(74, "ER", "ERITREA ");
	public static readonly Country EE = new Country(75, "EE", "ESTONIA ");
	public static readonly Country ET = new Country(76, "ET", "ETHIOPIA ");
	public static readonly Country FK = new Country(77, "FK", "FALKLAND ISLANDS (MALVINAS) ");
	public static readonly Country FO = new Country(78, "FO", "FAROE ISLANDS ");
	public static readonly Country FJ = new Country(79, "FJ", "FIJI ");
	public static readonly Country FI = new Country(80, "FI", "FINLAND ");
	public static readonly Country FR = new Country(81, "FR", "FRANCE ");
	public static readonly Country GF = new Country(82, "GF", "FRENCH GUIANA ");
	public static readonly Country PF = new Country(83, "PF", "FRENCH POLYNESIA ");
	public static readonly Country TF = new Country(84, "TF", "FRENCH SOUTHERN TERRITORIES ");
	public static readonly Country GA = new Country(85, "GA", "GABON ");
	public static readonly Country GM = new Country(86, "GM", "GAMBIA ");
	public static readonly Country GE = new Country(87, "GE", "GEORGIA ");
	public static readonly Country DE = new Country(88, "DE", "GERMANY ");
	public static readonly Country GH = new Country(89, "GH", "GHANA ");
	public static readonly Country GI = new Country(90, "GI", "GIBRALTAR ");
	public static readonly Country GR = new Country(91, "GR", "GREECE ");
	public static readonly Country GL = new Country(92, "GL", "GREENLAND ");
	public static readonly Country GD = new Country(93, "GD", "GRENADA ");
	public static readonly Country GP = new Country(94, "GP", "GUADELOUPE ");
	public static readonly Country GU = new Country(95, "GU", "GUAM ");
	public static readonly Country GT = new Country(96, "GT", "GUATEMALA ");
	public static readonly Country GG = new Country(97, "GG", "GUERNSEY ");
	public static readonly Country GN = new Country(98, "GN", "GUINEA ");
	public static readonly Country GW = new Country(99, "GW", "GUINEA-BISSAU ");
	public static readonly Country GY = new Country(100, "GY", "GUYANA ");
	public static readonly Country HT = new Country(101, "HT", "HAITI ");
	public static readonly Country HM = new Country(102, "HM", "HEARD ISLAND AND MCDONALD ISLANDS ");
	public static readonly Country VA = new Country(103, "VA", "HOLY SEE (VATICAN CITY STATE) ");
	public static readonly Country HN = new Country(104, "HN", "HONDURAS ");
	public static readonly Country HK = new Country(105, "HK", "HONG KONG ");
	public static readonly Country HU = new Country(106, "HU", "HUNGARY ");
	public static readonly Country IS = new Country(107, "IS", "ICELAND ");
	public static readonly Country IN = new Country(108, "IN", "INDIA ");
	public static readonly Country ID = new Country(109, "ID", "INDONESIA ");
	public static readonly Country IR = new Country(110, "IR", "IRAN, ISLAMIC REPUBLIC OF ");
	public static readonly Country IQ = new Country(111, "IQ", "IRAQ ");
	public static readonly Country IE = new Country(112, "IE", "IRELAND ");
	public static readonly Country IM = new Country(113, "IM", "ISLE OF MAN ");
	public static readonly Country IL = new Country(114, "IL", "ISRAEL ");
	public static readonly Country IT = new Country(115, "IT", "ITALY ");
	public static readonly Country JM = new Country(116, "JM", "JAMAICA ");
	public static readonly Country JP = new Country(117, "JP", "JAPAN ");
	public static readonly Country JE = new Country(118, "JE", "JERSEY ");
	public static readonly Country JO = new Country(119, "JO", "JORDAN ");
	public static readonly Country KZ = new Country(120, "KZ", "KAZAKHSTAN ");
	public static readonly Country KE = new Country(121, "KE", "KENYA ");
	public static readonly Country KI = new Country(122, "KI", "KIRIBATI ");
	public static readonly Country KP = new Country(123, "KP", "KOREA, DEMOCRATIC PEOPLE'S REPUBLIC OF ");
	public static readonly Country KR = new Country(124, "KR", "KOREA, REPUBLIC OF ");
	public static readonly Country KW = new Country(125, "KW", "KUWAIT ");
	public static readonly Country KG = new Country(126, "KG", "KYRGYZSTAN ");
	public static readonly Country LA = new Country(127, "LA", "LAO PEOPLE'S DEMOCRATIC REPUBLIC ");
	public static readonly Country LV = new Country(128, "LV", "LATVIA ");
	public static readonly Country LB = new Country(129, "LB", "LEBANON ");
	public static readonly Country LS = new Country(130, "LS", "LESOTHO ");
	public static readonly Country LR = new Country(131, "LR", "LIBERIA ");
	public static readonly Country LY = new Country(132, "LY", "LIBYAN ARAB JAMAHIRIYA ");
	public static readonly Country LI = new Country(133, "LI", "LIECHTENSTEIN ");
	public static readonly Country LT = new Country(134, "LT", "LITHUANIA ");
	public static readonly Country LU = new Country(135, "LU", "LUXEMBOURG ");
	public static readonly Country MO = new Country(136, "MO", "MACAO ");
	public static readonly Country MK = new Country(137, "MK", "MACEDONIA, THE FORMER YUGOSLAV REPUBLIC OF ");
	public static readonly Country MG = new Country(138, "MG", "MADAGASCAR ");
	public static readonly Country MW = new Country(139, "MW", "MALAWI ");
	public static readonly Country MY = new Country(140, "MY", "MALAYSIA ");
	public static readonly Country MV = new Country(141, "MV", "MALDIVES ");
	public static readonly Country ML = new Country(142, "ML", "MALI ");
	public static readonly Country MT = new Country(143, "MT", "MALTA ");
	public static readonly Country MH = new Country(144, "MH", "MARSHALL ISLANDS ");
	public static readonly Country MQ = new Country(145, "MQ", "MARTINIQUE ");
	public static readonly Country MR = new Country(146, "MR", "MAURITANIA ");
	public static readonly Country MU = new Country(147, "MU", "MAURITIUS ");
	public static readonly Country YT = new Country(148, "YT", "MAYOTTE ");
	public static readonly Country MX = new Country(149, "MX", "MEXICO ");
	public static readonly Country FM = new Country(150, "FM", "MICRONESIA, FEDERATED STATES OF ");
	public static readonly Country MD = new Country(151, "MD", "MOLDOVA, REPUBLIC OF ");
	public static readonly Country MC = new Country(152, "MC", "MONACO ");
	public static readonly Country MN = new Country(153, "MN", "MONGOLIA ");
	public static readonly Country ME = new Country(154, "ME", "MONTENEGRO ");
	public static readonly Country MS = new Country(155, "MS", "MONTSERRAT ");
	public static readonly Country MA = new Country(156, "MA", "MOROCCO ");
	public static readonly Country MZ = new Country(157, "MZ", "MOZAMBIQUE ");
	public static readonly Country MM = new Country(158, "MM", "MYANMAR ");
	public static readonly Country NA = new Country(159, "NA", "NAMIBIA ");
	public static readonly Country NR = new Country(160, "NR", "NAURU ");
	public static readonly Country NP = new Country(161, "NP", "NEPAL ");
	public static readonly Country NL = new Country(162, "NL", "NETHERLANDS ");
	public static readonly Country NC = new Country(163, "NC", "NEW CALEDONIA ");
	public static readonly Country NZ = new Country(164, "NZ", "NEW ZEALAND ");
	public static readonly Country NI = new Country(165, "NI", "NICARAGUA ");
	public static readonly Country NE = new Country(166, "NE", "NIGER ");
	public static readonly Country NG = new Country(167, "NG", "NIGERIA ");
	public static readonly Country NU = new Country(168, "NU", "NIUE ");
	public static readonly Country NF = new Country(169, "NF", "NORFOLK ISLAND ");
	public static readonly Country MP = new Country(170, "MP", "NORTHERN MARIANA ISLANDS ");
	public static readonly Country NO = new Country(171, "NO", "NORWAY ");
	public static readonly Country OM = new Country(172, "OM", "OMAN ");
	public static readonly Country PK = new Country(173, "PK", "PAKISTAN ");
	public static readonly Country PW = new Country(174, "PW", "PALAU ");
	public static readonly Country PS = new Country(175, "PS", "PALESTINIAN TERRITORY, OCCUPIED ");
	public static readonly Country PA = new Country(176, "PA", "PANAMA ");
	public static readonly Country PG = new Country(177, "PG", "PAPUA NEW GUINEA ");
	public static readonly Country PY = new Country(178, "PY", "PARAGUAY ");
	public static readonly Country PE = new Country(179, "PE", "PERU ");
	public static readonly Country PH = new Country(180, "PH", "PHILIPPINES ");
	public static readonly Country PN = new Country(181, "PN", "PITCAIRN ");
	public static readonly Country PL = new Country(182, "PL", "POLAND ");
	public static readonly Country PT = new Country(183, "PT", "PORTUGAL ");
	public static readonly Country PR = new Country(184, "PR", "PUERTO RICO ");
	public static readonly Country QA = new Country(185, "QA", "QATAR ");
	public static readonly Country RE = new Country(186, "RE", "REUNION ");
	public static readonly Country RO = new Country(187, "RO", "ROMANIA ");
	public static readonly Country RU = new Country(188, "RU", "RUSSIAN FEDERATION ");
	public static readonly Country RW = new Country(189, "RW", "RWANDA ");
	public static readonly Country BL = new Country(190, "BL", "SAINT BARTHELEMY ");
	public static readonly Country SH = new Country(191, "SH", "SAINT HELENA, ASCENSION AND TRISTAN DA CUNHA ");
	public static readonly Country KN = new Country(192, "KN", "SAINT KITTS AND NEVIS ");
	public static readonly Country LC = new Country(193, "LC", "SAINT LUCIA ");
	public static readonly Country MF = new Country(194, "MF", "SAINT MARTIN (FRENCH PART) ");
	public static readonly Country PM = new Country(195, "PM", "SAINT PIERRE AND MIQUELON ");
	public static readonly Country VC = new Country(196, "VC", "SAINT VINCENT AND THE GRENADINES ");
	public static readonly Country WS = new Country(197, "WS", "SAMOA ");
	public static readonly Country SM = new Country(198, "SM", "SAN MARINO ");
	public static readonly Country ST = new Country(199, "ST", "SAO TOME AND PRINCIPE ");
	public static readonly Country SA = new Country(200, "SA", "SAUDI ARABIA ");
	public static readonly Country SN = new Country(201, "SN", "SENEGAL ");
	public static readonly Country RS = new Country(202, "RS", "SERBIA ");
	public static readonly Country SC = new Country(203, "SC", "SEYCHELLES ");
	public static readonly Country SL = new Country(204, "SL", "SIERRA LEONE ");
	public static readonly Country SG = new Country(205, "SG", "SINGAPORE ");
	public static readonly Country SX = new Country(206, "SX", "SINT MAARTEN (DUTCH PART) ");
	public static readonly Country SK = new Country(207, "SK", "SLOVAKIA ");
	public static readonly Country SI = new Country(208, "SI", "SLOVENIA ");
	public static readonly Country SB = new Country(209, "SB", "SOLOMON ISLANDS ");
	public static readonly Country SO = new Country(210, "SO", "SOMALIA ");
	public static readonly Country ZA = new Country(211, "ZA", "SOUTH AFRICA ");
	public static readonly Country GS = new Country(212, "GS", "SOUTH GEORGIA AND THE SOUTH SANDWICH ISLANDS ");
	public static readonly Country SS = new Country(213, "SS", "SOUTH SUDAN");
	public static readonly Country ES = new Country(214, "ES", "SPAIN ");
	public static readonly Country LK = new Country(215, "LK", "SRI LANKA ");
	public static readonly Country SD = new Country(216, "SD", "SUDAN ");
	public static readonly Country SR = new Country(217, "SR", "SURINAME ");
	public static readonly Country SJ = new Country(218, "SJ", "SVALBARD AND JAN MAYEN ");
	public static readonly Country SZ = new Country(219, "SZ", "SWAZILAND ");
	public static readonly Country SE = new Country(220, "SE", "SWEDEN ");
	public static readonly Country CH = new Country(221, "CH", "SWITZERLAND ");
	public static readonly Country SY = new Country(222, "SY", "SYRIAN ARAB REPUBLIC ");
	public static readonly Country TW = new Country(223, "TW", "TAIWAN, PROVINCE OF CHINA ");
	public static readonly Country TJ = new Country(224, "TJ", "TAJIKISTAN ");
	public static readonly Country TZ = new Country(225, "TZ", "TANZANIA, UNITED REPUBLIC OF ");
	public static readonly Country TH = new Country(226, "TH", "THAILAND ");
	public static readonly Country TL = new Country(227, "TL", "TIMOR-LESTE ");
	public static readonly Country TG = new Country(228, "TG", "TOGO ");
	public static readonly Country TK = new Country(229, "TK", "TOKELAU ");
	public static readonly Country TO = new Country(230, "TO", "TONGA ");
	public static readonly Country TT = new Country(231, "TT", "TRINIDAD AND TOBAGO ");
	public static readonly Country TN = new Country(232, "TN", "TUNISIA ");
	public static readonly Country TR = new Country(233, "TR", "TURKEY ");
	public static readonly Country TM = new Country(234, "TM", "TURKMENISTAN ");
	public static readonly Country TC = new Country(235, "TC", "TURKS AND CAICOS ISLANDS ");
	public static readonly Country TV = new Country(236, "TV", "TUVALU ");
	public static readonly Country UG = new Country(237, "UG", "UGANDA ");
	public static readonly Country UA = new Country(238, "UA", "UKRAINE ");
	public static readonly Country AE = new Country(239, "AE", "UNITED ARAB EMIRATES ");
	public static readonly Country GB = new Country(240, "GB", "UNITED KINGDOM ");
	public static readonly Country US = new Country(241, "US", "UNITED STATES ");
	public static readonly Country UM = new Country(242, "UM", "UNITED STATES MINOR OUTLYING ISLANDS ");
	public static readonly Country UY = new Country(243, "UY", "URUGUAY ");
	public static readonly Country UZ = new Country(244, "UZ", "UZBEKISTAN ");
	public static readonly Country VU = new Country(245, "VU", "VANUATU ");
	public static readonly Country VE = new Country(246, "VE", "VENEZUELA, BOLIVARIAN REPUBLIC OF ");
	public static readonly Country VN = new Country(247, "VN", "VIET NAM ");
	public static readonly Country VG = new Country(248, "VG", "VIRGIN ISLANDS, BRITISH ");
	public static readonly Country VI = new Country(249, "VI", "VIRGIN ISLANDS, U.S. ");
	public static readonly Country WF = new Country(250, "WF", "WALLIS AND FUTUNA ");
	public static readonly Country EH = new Country(251, "EH", "WESTERN SAHARA ");
	public static readonly Country YE = new Country(252, "YE", "YEMEN ");
	public static readonly Country ZM = new Country(253, "ZM", "ZAMBIA ");
	public static readonly Country ZW = new Country(254, "ZW", "ZIMBABWE ");
	public static readonly Country ZZ = new Country(255, "ZZ", "NA");
	public static readonly Country EU = new Country(256, "EU", "European Union");

		internal string name;
		internal bool hasFlag;
		internal bool checkedHasFlag;

		internal Country(int __ordinal, string __name, string name) : base(__ordinal, __name) {
			this.name = name;
		}

		public virtual string GetName() {
			return name;
		}

		public virtual void RenderFlagIcon(HTMLNode parent) {
			string flagPath = GetFlagIconPath();
			if(flagPath != null)
				parent.AddChild("img", new string[] { "src", "class", "title" }, new string[] { Freenet.Clients.Http.StaticToadlet.ROOT_URL + flagPath, "flag", GetName()});
		}
		
		public virtual bool HasFlagIcon() {
			return GetFlagIconPath() != null;
		}
		
		/** Doesn't check whether it exists. Relative to the top of staticfiles. */
		internal virtual string FlagIconPath() {
			return "icon/flags/"+ToString().JToLowerCase()+".png";
		}
		
		/** Relative to top of static files */
		public virtual string GetFlagIconPath() {
			string flagPath = FlagIconPath();
			lock (this) {
				if(!checkedHasFlag) {
					hasFlag = Freenet.Clients.Http.StaticToadlet.HaveFile(flagPath);
					checkedHasFlag = true;
				}
				return hasFlag ? flagPath : null;
			}
		}

		/** cached values(). Never modify or pass this array to outside code! */
		internal static readonly Country[] values = Values();
	}

	// Base85 Decoding table
	private static readonly char[] base85 = { '0', '1', '2', '3', '4', '5', '6',
			'7', '8', '9', 'A', 'B', 'C', 'D', 'E', 'F', 'G', 'H', 'I', 'J',
			'K', 'L', 'M', 'N', 'O', 'P', 'Q', 'R', 'S', 'T', 'U', 'V', 'W',
			'X', 'Y', 'Z', 'a', 'b', 'c', 'd', 'e', 'f', 'g', 'h', 'i', 'j',
			'k', 'l', 'm', 'n', 'o', 'p', 'q', 'r', 's', 't', 'u', 'v', 'w',
			'x', 'y', 'z', '.', ',', ';', '\'', '"', '`', '<', '>', '{', '}',
			'[', ']', '=', '+', '-', '~', '*', '@', '#', '%', '$', '&', '!',
			'?' };
	private static readonly int @base = base85.Length;
	// XXX this is actually base86, not base85!
	private static readonly byte[] base85inv = new byte [128-32];
	private static readonly bool __staticInit1 = StaticInit1();
	private static bool StaticInit1() {
		Array.Fill(base85inv, unchecked((byte)-1));
		for(int i = 0; i < base85.Length; i++) {
			; // Assert(base85[i] >= (char)32 && base85[i] < (char)128)
			base85inv[(int)base85[i]-32] = (byte)i;
		}
		return true;
	}

	/**
	 * Constructs a new {@link IPConverter}
	 * 
	 * @param node
	 *            reference to freenet {@link Node}
	 */
	private IPConverter(FileInfo dbFile) { this.cache = new LinkedHashMap_Anon1(this);
		this.dbFile = dbFile;
	}

	/**
	 * Returns the reference to singleton object of this class.
	 * 
	 * @return singleton object
	 */
	public static IPConverter GetInstance(FileInfo file) {
		if (instance == null) {
			instance = new IPConverter(file);
		} else if(!instance.GetDBFile().JEquals(file)) {
			instance = new IPConverter(file);
		}
		return instance;
	}

	/**
	 * Copies all IP ranges from given String to memory as a
	 * {@link WeakReference}.
	 * 
	 * @param line
	 *            {@link String} containing IP ranges
	 * @throws IOException
	 */
	private Cache ReadRanges() {
		RandomAccessFile raf;
		try {
			raf = new RandomAccessFile(dbFile, "r");
			string line;
			do {
				line = raf.ReadLine();
			} while (!line.JStartsWith(START));
			// Remove ##start##
			line = line.JSubstring(START.Length);
			// Count of entries (each being 7 Bytes)
			int size = line.Length / 7;
			// Arrays to form a Cache
			short[] codes = new short[size];
			int[] ips = new int[size];
			// Read ips and add it to ip table
			for (int i = 0, offset = 0; i < size; i++, offset += 7) {
				// Code
				string code = line.JSubstring(offset, offset + 2);
				// Ip
				string ipcode = line.JSubstring(offset + 2, offset + 7);
				long ip = DecodeBase85(Encoding.Latin1.GetBytes(ipcode));
				try {
					Country country = Country.ValueOf(code);
					codes[i] = (short) country.Ordinal();
				} catch (ArgumentException e) {
					// Does not invalidate the whole file, just means the country list is out of date.
					Logger.Error(this, "Country not in list: "+code);
					codes[i] = (short)-1;
				}
				ips[i] = (int)ip;
			}
			raf.Close();
			return new Cache(codes, ips);
		} catch (FileNotFoundException e) {
			// Not downloaded yet
			Logger.Warning(this, "Database file not found!", e);
		} catch (IOException e) {
			Logger.Error(this, e.Message);
		} catch (IPConverterParseException e) {
			Logger.Error(this, "IP to country datbase file is corrupt: "+e, e);
			// Don't try again until next restart.
			// FIXME add a callback to clear the flag when we download a new copy.
			dbFileCorrupt = true;
		}
		return null;
	}

	/**
	 * Converts a given IP4 in a long number
	 * 
	 * @param ip
	 *            IP in "XX.XX.XX.XX" format
	 * @return IP in long format
	 * @throws NumberFormatException If the string is not an IP address.
	 */
	public virtual long Ip2num(string ip) {
		string[] split = ip.JSplit("\\.");
		if(split.Length != 4) throw new FormatException();
		long num = 0;
		long coef = (256 << 16);
		for (int i = 0; i < split.Length; i++) {
			long modulo = JavaNum.ParseInt(split[i]) % 256;
			num += (modulo * coef);
			coef >>= 8;
		}
		return num;
	}

	/**
	 * Returns a {@link Country} respecting given IP4.
	 * 
	 * @param ip
	 *            IP in "XX.XX.XX.XX" format
	 * @return {@link Country} of given IP, or null if the passed in string is
	 * not an IP address or we fail to load the ip to country data file.
	 * @throws IOException
	 */
	public virtual Country LocateIP(string ip) {
		if(ip == null) return null;
		long longip;
		try {
			longip = Ip2num(ip);
		} catch (FormatException e) {
			return null; // Not an IP address.
		}
		return LocateIP(longip);
	}

	public virtual Country LocateIP(byte[] ip) {
		if(ip == null) return null;
		if(ip.Length == 16) {
			/* Convert some special IPv6 addresses to IPv4 */
			if(ip[0] == (byte)0x20 && ip[1] == (byte)0x02) {
				// 2002::/16, 6to4 tunnels
				ip = JavaArrays.CopyOfRange(ip, 2,6);
			} else if((	ip[ 0] == (byte)0 && ip[ 1] == (byte)0 &&
						ip[ 2] == (byte)0 && ip[ 3] == (byte)0 &&
						ip[ 4] == (byte)0 && ip[ 5] == (byte)0 &&
						ip[ 6] == (byte)0 && ip[ 7] == (byte)0 &&
						ip[ 8] == (byte)0 && ip[ 9] == (byte)0 &&
						ip[10] == (byte)0 && ip[11] == (byte)0)) {
				// ::/96, deprecated IPv4-compatible IPv6
				ip = JavaArrays.CopyOfRange(ip, 12,16);
			} else if(( ip[0] == (byte)0x20 && ip[1] == (byte)0x01 &&
						ip[2] == (byte)0x00 && ip[3] == (byte)0x00)) {
				// 2001:0::/32, Teredo tunnels
				//  4..8  = server adderss
				//  9..10 = flags
				// 10..11 = client port (inverted)
				// 12..16 = client address (inverted)
				ip = JavaArrays.CopyOfRange(ip, 12, 16);
				ip[0] ^= (byte)0xff; // deinvert
				ip[1] ^= (byte)0xff;
				ip[2] ^= (byte)0xff;
				ip[3] ^= (byte)0xff;
			}
			/* we cannot handle other IPv6 addresses (yet) */
		}
		if(ip.Length != 4) return null;
		long longip = (
				((ip[0] << 24) & 0xff000000L) |
				((ip[1] << 16) & 0x00ff0000L) |
				((ip[2] <<  8) & 0x0000ff00L) |
				( ip[3]        & 0x000000ffL));
		return LocateIP(longip);
	}

	private Country LocateIP(long longip) {
		// Check cache first
		Country cached = cache.JGet((int)longip);
		if (cached != null) {
			return cached;
		}
		Cache memCache = GetCache();
		if(memCache == null) return null;
		int[] ips = memCache.GetIps();
		short[] codes = memCache.GetCodes();
		// Binary search
		int start = 0;
		int last = ips.Length - 1;
		int mid;
		while ((mid = (last - start) / 2) > 0) {
			int midpos = mid + start;
			long midip = ips[midpos] & 0xffffffffL;
			if (longip >= midip) {
				last = midpos;
			} else {
				start = midpos;
			}
		}
		short countryOrdinal = codes[last];
		if(countryOrdinal < 0) return null;
		Country country = Country.values[countryOrdinal];
		cache.JPut((int)longip, country);
		var lru = (LinkedHashMap_Anon1)cache;
		while (lru.Count > 0 && lru.RemoveEldestEntry(lru.GetAt(0))) lru.RemoveAt(0);
		return country;
	}

	/**
	 * Returns {@link Cache} containing IPranges
	 * 
	 * @return {@link Cache}
	 */
	private Cache GetCache() {
		Cache memCache = null;
		lock (typeof(IPConverter)) {
			if(fullCache != null)
				memCache = fullCache.Get();
			if(memCache == null) {
				if(dbFileCorrupt) return null;
				fullCache = new SoftReference<Cache>(memCache = ReadRanges());
			}
		}
		return memCache;
	}

	/**
	 * Decodes a ASCII85 code into a long number.
	 * 
	 * @param code
	 *            encoded bytes
	 * @return decoded long
	 * @throws IPConverterParseException 
	 */
	private long DecodeBase85(byte[] code) {
		long result = 0;
		if (code.Length != 5)
			throw new IPConverterParseException();
		for (int i = 0; i < code.Length; i++) {
			if (code[i] < (byte)32 || base85inv[code[i] - 32] < (byte)0)
				throw new IPConverterParseException();
			result = (result * @base) + base85inv[code[i] - 32];
		}
		return result;
	}
	
	/**
	 * Returns database file containing IP ranges
	 * @return database file
	 */
	internal virtual FileInfo GetDBFile() {
		return this.dbFile;
	}

	public partial class LinkedHashMap_Anon1 : OrderedDictionary<int, Country> {
	internal IPConverter outer;

		internal LinkedHashMap_Anon1(IPConverter outer) : base() { this.outer = outer; }

		protected internal virtual bool RemoveEldestEntry(KeyValuePair<int, Country> eldest) {
			return Count > outer.MAX_ENTRIES;
		}
	
	}
}
