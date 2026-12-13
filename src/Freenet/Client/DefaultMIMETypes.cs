using System.Text.RegularExpressions;
using Freenet.Compat;
using Freenet.Support;

namespace Freenet.Client;

/// <summary>
/// Holds the default MIME types. The numbers are used in compressed metadata and must never
/// change for a given type (they are part of the on-network Metadata format).
/// Converted from freenet.client.DefaultMIMETypes.
/// </summary>
public static class DefaultMIMETypes
{
    /// <summary>Default MIME type - what to set it to if we don't know any better.</summary>
    public const string DEFAULT_MIME_TYPE = "application/octet-stream";

    private static readonly object Sync = new();

    /// <summary>MIME types: number -> name.</summary>
    private static readonly List<string> mimeTypesByNumber = new();

    /// <summary>MIME types: name -> number.</summary>
    private static readonly Dictionary<string, short> mimeTypesByName = new();

    /// <summary>MIME types by extension. One extension maps to one MIME type, but not necessarily the other way around.</summary>
    private static readonly Dictionary<string, short> mimeTypesByExtension = new();

    /// <summary>Primary extension by MIME type number.</summary>
    private static readonly Dictionary<short, string> primaryExtensionByMimeNumber = new();

    /// <summary>All extension (String[]) by MIME type number.</summary>
    private static readonly Dictionary<short, string[]> allExtensionsByMimeNumber = new();

    /// <summary>The highest MIME type number that old (compatible) nodes know about.</summary>
    internal static readonly short COMPAT_MAX_MIME_SHORT_ID = 621;

    /// <summary>Add a MIME type, without any extensions.</summary>
    /// <param name="number">The number of the MIME type for compression. This *must not change* for a given type, or the metadata format will be affected.</param>
    /// <param name="type">The actual MIME type string. Do not include ;charset= etc.</param>
    internal static void AddMIMEType(short number, string type)
    {
        lock (Sync)
        {
            if (mimeTypesByNumber.Count > number)
            {
                string s = mimeTypesByNumber[number];
                if (s != null) throw new ArgumentException("Already used: " + number);
            }
            else
            {
                mimeTypesByNumber.Insert(number, null);
            }
            mimeTypesByNumber[number] = type;
            mimeTypesByName[type] = number;
        }
    }

    /// <summary>Add a MIME type, with extensions.</summary>
    /// <param name="outExtension">The extension to use when writing files of this type; null means "use the only extension if there is exactly one".</param>
    internal static void AddMIMEType(short number, string type, string[] extensions, string outExtension)
    {
        lock (Sync)
        {
            AddMIMEType(number, type);
            if (extensions != null)
            {
                foreach (string ext0 in extensions)
                {
                    string ext = ext0.ToLowerInvariant();
                    if (mimeTypesByExtension.TryGetValue(ext, out short s))
                    {
                        // No big deal
                        Logger.Normal(typeof(DefaultMIMETypes), "Extension " + ext + " assigned to " + ByNumber(s) + " in preference to " + number + ':' + type);
                    }
                    else
                    {
                        // If only one, make it primary
                        if (outExtension == null && extensions.Length == 1) primaryExtensionByMimeNumber[number] = ext;
                        mimeTypesByExtension[ext] = number;
                    }
                }
                allExtensionsByMimeNumber[number] = extensions;
            }
            if (outExtension != null) primaryExtensionByMimeNumber[number] = outExtension;
        }
    }

    /// <summary>Add a MIME type with a space-separated list of extensions; the first is primary.</summary>
    internal static void AddMIMEType(short number, string type, string extensions)
    {
        string[] split = extensions.JavaSplit(' ');
        AddMIMEType(number, type, split, split[0]);
    }

    /// <summary>Add a MIME type with a space-separated list of extensions and an explicit output extension.</summary>
    internal static void AddMIMEType(short number, string type, string extensions, string outExtension) =>
        AddMIMEType(number, type, extensions.JavaSplit(' '), outExtension);

    /// <summary>Get a known MIME type by number.</summary>
    public static string ByNumber(short x)
    {
        lock (Sync)
        {
            if (x > mimeTypesByNumber.Count || x < 0) return null;
            return mimeTypesByNumber[x]; // x == Count throws, as in Java
        }
    }

    /// <summary>Get the number of a MIME type, or -1 if it is not in the table of known MIME types.</summary>
    public static short ByName(string s)
    {
        lock (Sync) return s != null && mimeTypesByName.TryGetValue(s, out short n) ? n : (short)-1;
    }

    static DefaultMIMETypes()
    {
        AddMIMEType(0, "application/activemessage");
        AddMIMEType(1, "application/andrew-inset", "ez");
        AddMIMEType(2, "application/applefile");
        AddMIMEType(3, "application/atomicmail");
        AddMIMEType(4, "application/batch-SMTP");
        AddMIMEType(5, "application/beep+xml");
        AddMIMEType(6, "application/cals-1840");
        AddMIMEType(7, "application/commonground");
        AddMIMEType(8, "application/cu-seeme", "csm cu");
        AddMIMEType(9, "application/cybercash");
        AddMIMEType(10, "application/dca-rft");
        AddMIMEType(11, "application/dec-dx");
        AddMIMEType(12, "application/docbook+xml");
        AddMIMEType(13, "application/dsptype", "tsp");
        AddMIMEType(14, "application/dvcs");
        AddMIMEType(15, "application/edi-consent");
        AddMIMEType(16, "application/edifact");
        AddMIMEType(17, "application/edi-x12");
        AddMIMEType(18, "application/eshop");
        AddMIMEType(19, "application/font-tdpfr");
        AddMIMEType(20, "application/futuresplash", "spl");
        AddMIMEType(21, "application/ghostview");
        AddMIMEType(22, "application/hta", "hta");
        AddMIMEType(23, "application/http");
        AddMIMEType(24, "application/hyperstudio");
        AddMIMEType(25, "application/iges");
        AddMIMEType(26, "application/index");
        AddMIMEType(27, "application/index.cmd");
        AddMIMEType(28, "application/index.obj");
        AddMIMEType(29, "application/index.response");
        AddMIMEType(30, "application/index.vnd");
        AddMIMEType(31, "application/iotp");
        AddMIMEType(32, "application/ipp");
        AddMIMEType(33, "application/isup");
        AddMIMEType(34, "application/mac-compactpro", "cpt");
        AddMIMEType(35, "application/marc");
        AddMIMEType(36, "application/mac-binhex40", "hqx");
        AddMIMEType(37, "application/macwriteii");
        AddMIMEType(38, "application/mathematica", "nb");
        AddMIMEType(39, "application/mathematica-old");
        AddMIMEType(40, "application/msaccess", "mdb");
        AddMIMEType(41, "application/msword", "doc dot", "doc");
        AddMIMEType(42, "application/news-message-id");
        AddMIMEType(43, "application/news-transmission");
        AddMIMEType(44, "application/octet-stream", "bin");
        AddMIMEType(45, "application/ocsp-request");
        AddMIMEType(46, "application/ocsp-response");
        AddMIMEType(47, "application/oda", "oda");
        AddMIMEType(48, "application/ogg", "ogg");
        AddMIMEType(49, "application/parityfec");
        AddMIMEType(50, "application/pics-rules", "prf");
        AddMIMEType(51, "application/pgp-encrypted");
        AddMIMEType(52, "application/pgp-keys", "key");
        AddMIMEType(53, "application/pdf", "pdf");
        AddMIMEType(54, "application/pgp-signature", "pgp");
        AddMIMEType(55, "application/pkcs10");
        AddMIMEType(56, "application/pkcs7-mime");
        AddMIMEType(57, "application/pkcs7-signature");
        AddMIMEType(58, "application/pkix-cert");
        AddMIMEType(59, "application/pkixcmp");
        AddMIMEType(60, "application/pkix-crl");
        AddMIMEType(61, "application/postscript", "ps ai eps", "ps");
        AddMIMEType(62, "application/prs.alvestrand.titrax-sheet");
        AddMIMEType(63, "application/prs.cww");
        AddMIMEType(64, "application/prs.nprend");
        AddMIMEType(65, "application/qsig");
        AddMIMEType(66, "application/rar", "rar");
        AddMIMEType(67, "application/rdf+xml", "rdf");
        AddMIMEType(68, "application/remote-printing");
        AddMIMEType(69, "application/riscos");
        AddMIMEType(70, "application/rss+xml", "rss");
        AddMIMEType(71, "application/rtf", "rtf");
        AddMIMEType(72, "application/sdp");
        AddMIMEType(73, "application/set-payment");
        AddMIMEType(74, "application/set-payment-initiation");
        AddMIMEType(75, "application/set-registration");
        AddMIMEType(76, "application/set-registration-initiation");
        AddMIMEType(77, "application/sgml");
        AddMIMEType(78, "application/sgml-open-catalog");
        AddMIMEType(79, "application/sieve");
        AddMIMEType(80, "application/slate");
        AddMIMEType(81, "application/smil", "smi smil", "smil");
        AddMIMEType(82, "application/timestamp-query");
        AddMIMEType(83, "application/timestamp-reply");
        AddMIMEType(84, "application/vemmi");
        AddMIMEType(85, "application/whoispp-query");
        AddMIMEType(86, "application/whoispp-response");
        AddMIMEType(87, "application/wita");
        AddMIMEType(88, "application/wordperfect5.1", "wp5");
        AddMIMEType(89, "application/x400-bp");
        AddMIMEType(90, "application/xhtml+xml", "xht xhtml", "xhtml");
        AddMIMEType(91, "application/xml", "xml xsl", "xml");
        AddMIMEType(92, "application/xml-dtd");
        AddMIMEType(93, "application/xml-external-parsed-entity");
        AddMIMEType(94, "application/zip", "zip");
        AddMIMEType(95, "application/vnd.3M.Post-it-Notes");
        AddMIMEType(96, "application/vnd.accpac.simply.aso");
        AddMIMEType(97, "application/vnd.accpac.simply.imp");
        AddMIMEType(98, "application/vnd.acucobol");
        AddMIMEType(99, "application/vnd.aether.imp");
        AddMIMEType(100, "application/vnd.anser-web-certificate-issue-initiation");
        AddMIMEType(101, "application/vnd.anser-web-funds-transfer-initiation");
        AddMIMEType(102, "application/vnd.audiograph");
        AddMIMEType(103, "application/vnd.bmi");
        AddMIMEType(104, "application/vnd.businessobjects");
        AddMIMEType(105, "application/vnd.canon-cpdl");
        AddMIMEType(106, "application/vnd.canon-lips");
        AddMIMEType(107, "application/vnd.cinderella", "cdy");
        AddMIMEType(108, "application/vnd.claymore");
        AddMIMEType(109, "application/vnd.commerce-battelle");
        AddMIMEType(110, "application/vnd.commonspace");
        AddMIMEType(111, "application/vnd.comsocaller");
        AddMIMEType(112, "application/vnd.contact.cmsg");
        AddMIMEType(113, "application/vnd.cosmocaller");
        AddMIMEType(114, "application/vnd.ctc-posml");
        AddMIMEType(115, "application/vnd.cups-postscript");
        AddMIMEType(116, "application/vnd.cups-raster");
        AddMIMEType(117, "application/vnd.cups-raw");
        AddMIMEType(118, "application/vnd.cybank");
        AddMIMEType(119, "application/vnd.dna");
        AddMIMEType(120, "application/vnd.dpgraph");
        AddMIMEType(121, "application/vnd.dxr");
        AddMIMEType(122, "application/vnd.ecdis-update");
        AddMIMEType(123, "application/vnd.ecowin.chart");
        AddMIMEType(124, "application/vnd.ecowin.filerequest");
        AddMIMEType(125, "application/vnd.ecowin.fileupdate");
        AddMIMEType(126, "application/vnd.ecowin.series");
        AddMIMEType(127, "application/vnd.ecowin.seriesrequest");
        AddMIMEType(128, "application/vnd.ecowin.seriesupdate");
        AddMIMEType(129, "application/vnd.enliven");
        AddMIMEType(130, "application/vnd.epson.esf");
        AddMIMEType(131, "application/vnd.epson.msf");
        AddMIMEType(132, "application/vnd.epson.quickanime");
        AddMIMEType(133, "application/vnd.epson.salt");
        AddMIMEType(134, "application/vnd.epson.ssf");
        AddMIMEType(135, "application/vnd.ericsson.quickcall");
        AddMIMEType(136, "application/vnd.eudora.data");
        AddMIMEType(137, "application/vnd.fdf");
        AddMIMEType(138, "application/vnd.ffsns");
        AddMIMEType(139, "application/vnd.flographit");
        AddMIMEType(140, "application/vnd.framemaker");
        AddMIMEType(141, "application/vnd.fsc.weblaunch");
        AddMIMEType(142, "application/vnd.fujitsu.oasys");
        AddMIMEType(143, "application/vnd.fujitsu.oasys2");
        AddMIMEType(144, "application/vnd.fujitsu.oasys3");
        AddMIMEType(145, "application/vnd.fujitsu.oasysgp");
        AddMIMEType(146, "application/vnd.fujitsu.oasysprs");
        AddMIMEType(147, "application/vnd.fujixerox.ddd");
        AddMIMEType(148, "application/vnd.fujixerox.docuworks");
        AddMIMEType(149, "application/vnd.fujixerox.docuworks.binder");
        AddMIMEType(150, "application/vnd.fut-misnet");
        AddMIMEType(151, "application/vnd.grafeq");
        AddMIMEType(152, "application/vnd.groove-account");
        AddMIMEType(153, "application/vnd.groove-identity-message");
        AddMIMEType(154, "application/vnd.groove-injector");
        AddMIMEType(155, "application/vnd.groove-tool-message");
        AddMIMEType(156, "application/vnd.groove-tool-template");
        AddMIMEType(157, "application/vnd.groove-vcard");
        AddMIMEType(158, "application/vnd.hhe.lesson-player");
        AddMIMEType(159, "application/vnd.hp-HPGL");
        AddMIMEType(160, "application/vnd.hp-PCL");
        AddMIMEType(161, "application/vnd.hp-PCLXL");
        AddMIMEType(162, "application/vnd.hp-hpid");
        AddMIMEType(163, "application/vnd.hp-hps");
        AddMIMEType(164, "application/vnd.httphone");
        AddMIMEType(165, "application/vnd.hzn-3d-crossword");
        AddMIMEType(166, "application/vnd.ibm.MiniPay");
        AddMIMEType(167, "application/vnd.ibm.afplinedata");
        AddMIMEType(168, "application/vnd.ibm.modcap");
        AddMIMEType(169, "application/vnd.informix-visionary");
        AddMIMEType(170, "application/vnd.intercon.formnet");
        AddMIMEType(171, "application/vnd.intertrust.digibox");
        AddMIMEType(172, "application/vnd.intertrust.nncp");
        AddMIMEType(173, "application/vnd.intu.qbo");
        AddMIMEType(174, "application/vnd.intu.qfx");
        AddMIMEType(175, "application/vnd.irepository.package+xml");
        AddMIMEType(176, "application/vnd.is-xpr");
        AddMIMEType(177, "application/vnd.japannet-directory-service");
        AddMIMEType(178, "application/vnd.japannet-jpnstore-wakeup");
        AddMIMEType(179, "application/vnd.japannet-payment-wakeup");
        AddMIMEType(180, "application/vnd.japannet-registration");
        AddMIMEType(181, "application/vnd.japannet-registration-wakeup");
        AddMIMEType(182, "application/vnd.japannet-setstore-wakeup");
        AddMIMEType(183, "application/vnd.japannet-verification");
        AddMIMEType(184, "application/vnd.japannet-verification-wakeup");
        AddMIMEType(185, "application/vnd.koan");
        AddMIMEType(186, "application/vnd.lotus-1-2-3");
        AddMIMEType(187, "application/vnd.lotus-approach");
        AddMIMEType(188, "application/vnd.lotus-freelance");
        AddMIMEType(189, "application/vnd.lotus-notes");
        AddMIMEType(190, "application/vnd.lotus-organizer");
        AddMIMEType(191, "application/vnd.lotus-screencam");
        AddMIMEType(192, "application/vnd.lotus-wordpro");
        AddMIMEType(193, "application/vnd.mcd");
        AddMIMEType(194, "application/vnd.mediastation.cdkey");
        AddMIMEType(195, "application/vnd.meridian-slingshot");
        AddMIMEType(196, "application/vnd.mif", "mif");
        AddMIMEType(197, "application/vnd.minisoft-hp3000-save");
        AddMIMEType(198, "application/vnd.mitsubishi.misty-guard.trustweb");
        AddMIMEType(199, "application/vnd.mobius.daf");
        AddMIMEType(200, "application/vnd.mobius.dis");
        AddMIMEType(201, "application/vnd.mobius.msl");
        AddMIMEType(202, "application/vnd.mobius.plc");
        AddMIMEType(203, "application/vnd.mobius.txf");
        AddMIMEType(204, "application/vnd.motorola.flexsuite");
        AddMIMEType(205, "application/vnd.motorola.flexsuite.adsi");
        AddMIMEType(206, "application/vnd.motorola.flexsuite.fis");
        AddMIMEType(207, "application/vnd.motorola.flexsuite.gotap");
        AddMIMEType(208, "application/vnd.motorola.flexsuite.kmr");
        AddMIMEType(209, "application/vnd.motorola.flexsuite.ttc");
        AddMIMEType(210, "application/vnd.motorola.flexsuite.wem");
        AddMIMEType(211, "application/vnd.mozilla.xul+xml", "xul");
        AddMIMEType(212, "application/vnd.ms-artgalry");
        AddMIMEType(213, "application/vnd.ms-asf");
        AddMIMEType(214, "application/vnd.ms-excel", "xls xlb xlt", "xls");
        AddMIMEType(215, "application/vnd.ms-lrm");
        AddMIMEType(216, "application/vnd.ms-pki.seccat", "cat");
        AddMIMEType(217, "application/vnd.ms-pki.stl", "stl");
        AddMIMEType(218, "application/vnd.ms-powerpoint", "ppt pps", "pps");
        AddMIMEType(219, "application/vnd.ms-project");
        AddMIMEType(220, "application/vnd.ms-tnef");
        AddMIMEType(221, "application/vnd.ms-works");
        AddMIMEType(222, "application/vnd.mseq");
        AddMIMEType(223, "application/vnd.msign");
        AddMIMEType(224, "application/vnd.music-niff");
        AddMIMEType(225, "application/vnd.musician");
        AddMIMEType(226, "application/vnd.netfpx");
        AddMIMEType(227, "application/vnd.noblenet-directory");
        AddMIMEType(228, "application/vnd.noblenet-sealer");
        AddMIMEType(229, "application/vnd.noblenet-web");
        AddMIMEType(230, "application/vnd.novadigm.EDM");
        AddMIMEType(231, "application/vnd.novadigm.EDX");
        AddMIMEType(232, "application/vnd.novadigm.EXT");
        AddMIMEType(233, "application/vnd.osa.netdeploy");
        AddMIMEType(234, "application/vnd.palm");
        AddMIMEType(235, "application/vnd.pg.format");
        AddMIMEType(236, "application/vnd.pg.osasli");
        AddMIMEType(237, "application/vnd.powerbuilder6");
        AddMIMEType(238, "application/vnd.powerbuilder6-s");
        AddMIMEType(239, "application/vnd.powerbuilder7");
        AddMIMEType(240, "application/vnd.powerbuilder7-s");
        AddMIMEType(241, "application/vnd.powerbuilder75");
        AddMIMEType(242, "application/vnd.powerbuilder75-s");
        AddMIMEType(243, "application/vnd.previewsystems.box");
        AddMIMEType(244, "application/vnd.publishare-delta-tree");
        AddMIMEType(245, "application/vnd.pvi.ptid1");
        AddMIMEType(246, "application/vnd.pwg-xhtml-print+xml");
        AddMIMEType(247, "application/vnd.rapid");
        AddMIMEType(248, "application/vnd.s3sms");
        AddMIMEType(249, "application/vnd.seemail");
        AddMIMEType(250, "application/vnd.shana.informed.formdata");
        AddMIMEType(251, "application/vnd.shana.informed.formtemplate");
        AddMIMEType(252, "application/vnd.shana.informed.interchange");
        AddMIMEType(253, "application/vnd.shana.informed.package");
        AddMIMEType(254, "application/vnd.smaf", "mmf");
        AddMIMEType(255, "application/vnd.sss-cod");
        AddMIMEType(256, "application/vnd.sss-dtf");
        AddMIMEType(257, "application/vnd.sss-ntf");
        AddMIMEType(258, "application/vnd.stardivision.calc", "sdc");
        AddMIMEType(259, "application/vnd.stardivision.draw", "sda");
        AddMIMEType(260, "application/vnd.stardivision.impress", "sdd sdp");
        AddMIMEType(261, "application/vnd.stardivision.math", "smf");
        AddMIMEType(262, "application/vnd.stardivision.writer", "sdw vor");
        AddMIMEType(263, "application/vnd.stardivision.writer-global", "sgl");
        AddMIMEType(264, "application/vnd.street-stream");
        AddMIMEType(265, "application/vnd.sun.xml.calc", "sxc");
        AddMIMEType(266, "application/vnd.sun.xml.calc.template", "stc");
        AddMIMEType(267, "application/vnd.sun.xml.draw", "sxd");
        AddMIMEType(268, "application/vnd.sun.xml.draw.template", "std");
        AddMIMEType(269, "application/vnd.sun.xml.impress", "sxi");
        AddMIMEType(270, "application/vnd.sun.xml.impress.template", "sti");
        AddMIMEType(271, "application/vnd.sun.xml.math", "sxm");
        AddMIMEType(272, "application/vnd.sun.xml.writer", "sxw");
        AddMIMEType(273, "application/vnd.sun.xml.writer.global", "sxg");
        AddMIMEType(274, "application/vnd.sun.xml.writer.template", "stw");
        AddMIMEType(275, "application/vnd.svd");
        AddMIMEType(276, "application/vnd.swiftview-ics");
        AddMIMEType(277, "application/vnd.symbian.install", "sis");
        AddMIMEType(278, "application/vnd.triscape.mxs");
        AddMIMEType(279, "application/vnd.trueapp");
        AddMIMEType(280, "application/vnd.truedoc");
        AddMIMEType(281, "application/vnd.tve-trigger");
        AddMIMEType(282, "application/vnd.ufdl");
        AddMIMEType(283, "application/vnd.uplanet.alert");
        AddMIMEType(284, "application/vnd.uplanet.alert-wbxml");
        AddMIMEType(285, "application/vnd.uplanet.bearer-choice");
        AddMIMEType(286, "application/vnd.uplanet.bearer-choice-wbxml");
        AddMIMEType(287, "application/vnd.uplanet.cacheop");
        AddMIMEType(288, "application/vnd.uplanet.cacheop-wbxml");
        AddMIMEType(289, "application/vnd.uplanet.channel");
        AddMIMEType(290, "application/vnd.uplanet.channel-wbxml");
        AddMIMEType(291, "application/vnd.uplanet.list");
        AddMIMEType(292, "application/vnd.uplanet.list-wbxml");
        AddMIMEType(293, "application/vnd.uplanet.listcmd");
        AddMIMEType(294, "application/vnd.uplanet.listcmd-wbxml");
        AddMIMEType(295, "application/vnd.uplanet.signal");
        AddMIMEType(296, "application/vnd.vcx");
        AddMIMEType(297, "application/vnd.vectorworks");
        AddMIMEType(298, "application/vnd.vidsoft.vidconference");
        AddMIMEType(299, "application/vnd.visio", "vsd");
        AddMIMEType(300, "application/vnd.vividence.scriptfile");
        AddMIMEType(301, "application/vnd.wap.sic");
        AddMIMEType(302, "application/vnd.wap.slc");
        AddMIMEType(303, "application/vnd.wap.wbxml", "wbxml");
        AddMIMEType(304, "application/vnd.wap.wmlc", "wmlc");
        AddMIMEType(305, "application/vnd.wap.wmlscriptc", "wmlsc");
        AddMIMEType(306, "application/vnd.webturbo");
        AddMIMEType(307, "application/vnd.wrq-hp3000-labelled");
        AddMIMEType(308, "application/vnd.wt.stf");
        AddMIMEType(309, "application/vnd.xara");
        AddMIMEType(310, "application/vnd.xfdl");
        AddMIMEType(311, "application/vnd.yellowriver-custom-menu");
        AddMIMEType(312, "application/x-123", "wk");
        AddMIMEType(313, "application/x-apple-diskimage", "dmg");
        AddMIMEType(314, "application/x-bcpio", "bcpio");
        AddMIMEType(315, "application/x-bittorrent", "torrent");
        AddMIMEType(316, "application/x-cdf", "cdf");
        AddMIMEType(317, "application/x-cdlink", "vcd");
        AddMIMEType(318, "application/x-chess-pgn", "pgn");
        AddMIMEType(319, "application/x-chm", "chm");
        AddMIMEType(320, "application/x-core");
        AddMIMEType(321, "application/x-cpio", "cpio");
        AddMIMEType(322, "application/x-csh", "csh");
        AddMIMEType(323, "application/x-debian-package", "deb");
        AddMIMEType(324, "application/x-director", "dcr dir dxr");
        AddMIMEType(325, "application/x-doom", "wad");
        AddMIMEType(326, "application/x-dms", "dms");
        AddMIMEType(327, "application/x-dvi", "dvi");
        AddMIMEType(328, "application/x-executable");
        AddMIMEType(329, "application/x-flac", "flac");
        AddMIMEType(330, "application/x-font", "pfa pfb gsf pcf pcf.Z", "unknown-font-type");
        AddMIMEType(331, "application/x-futuresplash", "spl");
        AddMIMEType(332, "application/x-gnumeric", "gnumeric");
        AddMIMEType(333, "application/x-go-sgf", "sgf");
        AddMIMEType(334, "application/x-graphing-calculator", "gcf");
        AddMIMEType(335, "application/x-gtar", "gtar tgz taz", "tgz");
        AddMIMEType(336, "application/x-hdf", "hdf");
        AddMIMEType(337, "application/x-httpd-php", "phtml pht php", "php");
        AddMIMEType(338, "application/x-httpd-php-source", "phps");
        AddMIMEType(339, "application/x-httpd-php3", "php3");
        AddMIMEType(340, "application/x-httpd-php3-preprocessed", "php3p");
        AddMIMEType(341, "application/x-httpd-php4", "php4");
        AddMIMEType(342, "application/x-ica", "ica");
        AddMIMEType(343, "application/x-internet-signup", "ins isp");
        AddMIMEType(344, "application/x-iphone", "iii");
        AddMIMEType(345, "application/x-java-applet");
        AddMIMEType(346, "application/x-java-archive", "jar");
        AddMIMEType(347, "application/x-java-bean");
        AddMIMEType(348, "application/x-java-jnlp-file", "jnlp");
        AddMIMEType(349, "application/x-java-serialized-object", "ser");
        AddMIMEType(350, "application/x-java-vm", "class");
        AddMIMEType(351, "application/x-javascript", "js");
        AddMIMEType(352, "application/x-kdelnk");
        AddMIMEType(353, "application/x-kchart", "chrt");
        AddMIMEType(354, "application/x-killustrator", "kil");
        AddMIMEType(355, "application/x-kpresenter", "kpr kpt");
        AddMIMEType(356, "application/x-koan", "skp skd skt skm");
        AddMIMEType(357, "application/x-kspread", "ksp");
        AddMIMEType(358, "application/x-kword", "kwd kwt", "kwd");
        AddMIMEType(359, "application/x-latex", "latex");
        AddMIMEType(360, "application/x-lha", "lha");
        AddMIMEType(361, "application/x-lzh", "lzh");
        AddMIMEType(362, "application/x-lzx", "lzx");
        AddMIMEType(363, "application/x-maker", "frm maker frame fm fb book fbdoc");
        AddMIMEType(364, "application/x-mif", "mif");
        AddMIMEType(365, "application/x-ms-wmz", "wmz");
        AddMIMEType(366, "application/x-ms-wmd", "wmd");
        AddMIMEType(367, "application/x-msdos-program", "com exe bat dll", "exe");
        AddMIMEType(368, "application/x-msi", "msi");
        AddMIMEType(369, "application/x-netcdf", "nc");
        AddMIMEType(370, "application/x-ns-proxy-autoconfig", "pac");
        AddMIMEType(371, "application/x-nwc", "nwc");
        AddMIMEType(372, "application/x-object", "o");
        AddMIMEType(373, "application/x-oz-application", "oza");
        AddMIMEType(374, "application/x-pkcs7-certreqresp", "p7r");
        AddMIMEType(375, "application/x-pkcs7-crl", "crl");
        AddMIMEType(376, "application/x-python-code", "pyc pyo", "unknown-pyc-pyo");
        AddMIMEType(377, "application/x-quicktimeplayer", "qtl");
        AddMIMEType(378, "application/x-redhat-package-manager", "rpm");
        AddMIMEType(379, "application/x-rx");
        AddMIMEType(380, "application/x-sh");
        AddMIMEType(381, "application/x-shar", "shar");
        AddMIMEType(382, "application/x-shellscript");
        AddMIMEType(383, "application/x-shockwave-flash", "swf swfl", "swf");
        AddMIMEType(384, "application/x-sh", "sh");
        AddMIMEType(385, "application/x-stuffit", "sit");
        AddMIMEType(386, "application/x-sv4cpio", "sv4cpio");
        AddMIMEType(387, "application/x-sv4crc", "sv4crc");
        AddMIMEType(388, "application/x-tar", "tar");
        AddMIMEType(389, "application/x-tcl", "tcl");
        AddMIMEType(390, "application/x-tex-gf", "gf");
        AddMIMEType(391, "application/x-tex-pk", "pk");
        AddMIMEType(392, "application/x-texinfo", "texinfo texi", "texi");
        AddMIMEType(393, "application/x-trash", "~ % bak old sik");
        AddMIMEType(394, "application/x-troff", "t tr roff");
        AddMIMEType(395, "application/x-troff-man", "man");
        AddMIMEType(396, "application/x-troff-me", "me");
        AddMIMEType(397, "application/x-troff-ms", "ms");
        AddMIMEType(398, "application/x-ustar", "ustar");
        AddMIMEType(399, "application/x-videolan");
        AddMIMEType(400, "application/x-wais-source", "src");
        AddMIMEType(401, "application/x-wingz", "wz");
        AddMIMEType(402, "application/x-x509-ca-cert", "crt");
        AddMIMEType(403, "application/x-xcf", "xcf");
        AddMIMEType(404, "application/x-xfig", "fig");
        AddMIMEType(405, "audio/32kadpcm");
        AddMIMEType(406, "audio/basic", "au snd", "au");
        AddMIMEType(407, "audio/g.722.1");
        AddMIMEType(408, "audio/l16");
        AddMIMEType(409, "audio/midi", "mid midi kar", "mid");
        AddMIMEType(410, "audio/mp4a-latm");
        AddMIMEType(411, "audio/mpa-robust");
        AddMIMEType(412, "audio/mpeg", "mpga mpega mp2 mp3 m4a", "mp3");
        AddMIMEType(413, "audio/mpegurl", "m3u");
        AddMIMEType(414, "audio/parityfec");
        AddMIMEType(415, "audio/prs.sid", "sid");
        AddMIMEType(416, "audio/telephone-event");
        AddMIMEType(417, "audio/tone");
        AddMIMEType(418, "audio/vnd.cisco.nse");
        AddMIMEType(419, "audio/vnd.cns.anp1");
        AddMIMEType(420, "audio/vnd.cns.inf1");
        AddMIMEType(421, "audio/vnd.digital-winds");
        AddMIMEType(422, "audio/vnd.everad.plj");
        AddMIMEType(423, "audio/vnd.lucent.voice");
        AddMIMEType(424, "audio/vnd.nortel.vbk");
        AddMIMEType(425, "audio/vnd.nuera.ecelp4800");
        AddMIMEType(426, "audio/vnd.nuera.ecelp7470");
        AddMIMEType(427, "audio/vnd.nuera.ecelp9600");
        AddMIMEType(428, "audio/vnd.octel.sbc");
        AddMIMEType(429, "audio/vnd.qcelp");
        AddMIMEType(430, "audio/vnd.rhetorex.32kadpcm");
        AddMIMEType(431, "audio/vnd.vmx.cvsd");
        AddMIMEType(432, "audio/x-aiff", "aif aiff aifc", "aiff");
        AddMIMEType(433, "audio/x-gsm", "gsm");
        AddMIMEType(434, "audio/x-mpegurl", "m3u");
        AddMIMEType(435, "audio/x-ms-wma", "wma");
        AddMIMEType(436, "audio/x-ms-wax", "wax");
        AddMIMEType(437, "audio/x-pn-realaudio-plugin");
        AddMIMEType(438, "audio/x-pn-realaudio", "ra rm ram", "ra");
        AddMIMEType(439, "audio/x-realaudio", "ra");
        AddMIMEType(440, "audio/x-scpls", "pls");
        AddMIMEType(441, "audio/x-sd2", "sd2");
        AddMIMEType(442, "audio/vnd.wave", "wav");
        AddMIMEType(443, "chemical/x-pdb", "pdb");
        AddMIMEType(444, "chemical/x-xyz", "xyz");
        AddMIMEType(445, "image/cgm");
        AddMIMEType(446, "image/g3fax");
        AddMIMEType(447, "image/gif", "gif");
        AddMIMEType(448, "image/ief", "ief");
        AddMIMEType(449, "image/jpeg", "jpeg jpg jpe", "jpeg");
        AddMIMEType(450, "image/naplps");
        AddMIMEType(451, "image/pcx", "pcx");
        AddMIMEType(452, "image/png", "png");
        AddMIMEType(453, "image/prs.btif");
        AddMIMEType(454, "image/prs.pti");
        AddMIMEType(455, "image/svg+xml", "svg svgz", "svg");
        AddMIMEType(456, "image/tiff", "tiff tif", "tiff");
        AddMIMEType(457, "image/vnd.cns.inf2");
        AddMIMEType(458, "image/vnd.djvu", "djvu djv");
        AddMIMEType(459, "image/vnd.dwg");
        AddMIMEType(460, "image/vnd.dxf");
        AddMIMEType(461, "image/vnd.fastbidsheet");
        AddMIMEType(462, "image/vnd.fpx");
        AddMIMEType(463, "image/vnd.fst");
        AddMIMEType(464, "image/vnd.fujixerox.edmics-mmr");
        AddMIMEType(465, "image/vnd.fujixerox.edmics-rlc");
        AddMIMEType(466, "image/vnd.mix");
        AddMIMEType(467, "image/vnd.net-fpx");
        AddMIMEType(468, "image/vnd.svf");
        AddMIMEType(469, "image/vnd.wap.wbmp", "wbmp");
        AddMIMEType(470, "image/vnd.xiff");
        AddMIMEType(471, "image/x-cmu-raster", "ras");
        AddMIMEType(472, "image/x-coreldraw", "cdr");
        AddMIMEType(473, "image/x-coreldrawpattern", "pat");
        AddMIMEType(474, "image/x-coreldrawtemplate", "cdt");
        AddMIMEType(475, "image/x-corelphotopaint", "cpt");
        AddMIMEType(476, "image/x-icon", "ico");
        AddMIMEType(477, "image/x-jg", "art");
        AddMIMEType(478, "image/x-jng", "jng");
        AddMIMEType(479, "image/x-ms-bmp", "bmp");
        AddMIMEType(480, "image/x-photoshop", "psd");
        AddMIMEType(481, "image/x-portable-anymap", "pnm");
        AddMIMEType(482, "image/x-portable-bitmap", "pbm");
        AddMIMEType(483, "image/x-portable-graymap", "pgm");
        AddMIMEType(484, "image/x-portable-pixmap", "ppm");
        AddMIMEType(485, "image/x-rgb", "rgb");
        AddMIMEType(486, "image/x-xbitmap", "xbm");
        AddMIMEType(487, "image/x-xpixmap", "xpm");
        AddMIMEType(488, "image/x-xwindowdump", "xwd");
        AddMIMEType(489, "inode/chardevice");
        AddMIMEType(490, "inode/blockdevice");
        AddMIMEType(491, "inode/directory-locked");
        AddMIMEType(492, "inode/directory");
        AddMIMEType(493, "inode/fifo");
        AddMIMEType(494, "inode/socket");
        AddMIMEType(495, "message/delivery-status");
        AddMIMEType(496, "message/disposition-notification");
        AddMIMEType(497, "message/external-body");
        AddMIMEType(498, "message/http");
        AddMIMEType(499, "message/s-http");
        AddMIMEType(500, "message/news");
        AddMIMEType(501, "message/partial");
        AddMIMEType(502, "message/rfc822");
        AddMIMEType(503, "model/iges", "igs iges");
        AddMIMEType(504, "model/mesh", "msh mesh silo");
        AddMIMEType(505, "model/vnd.dwf");
        AddMIMEType(506, "model/vnd.flatland.3dml");
        AddMIMEType(507, "model/vnd.gdl");
        AddMIMEType(508, "model/vnd.gs-gdl");
        AddMIMEType(509, "model/vnd.gtw");
        AddMIMEType(510, "model/vnd.mts");
        AddMIMEType(511, "model/vnd.vtu");
        AddMIMEType(512, "model/vrml", "wrl vrml", "vrml");
        AddMIMEType(513, "multipart/alternative");
        AddMIMEType(514, "multipart/appledouble");
        AddMIMEType(515, "multipart/byteranges");
        AddMIMEType(516, "multipart/digest");
        AddMIMEType(517, "multipart/encrypted");
        AddMIMEType(518, "multipart/form-data");
        AddMIMEType(519, "multipart/header-set");
        AddMIMEType(520, "multipart/mixed");
        AddMIMEType(521, "multipart/parallel");
        AddMIMEType(522, "multipart/related");
        AddMIMEType(523, "multipart/report");
        AddMIMEType(524, "multipart/signed");
        AddMIMEType(525, "multipart/voice-message");
        AddMIMEType(526, "text/calendar", "ics icz", "ics");
        AddMIMEType(527, "text/comma-separated-values", "csv");
        AddMIMEType(528, "text/css", "css");
        AddMIMEType(529, "text/directory");
        AddMIMEType(530, "text/english");
        AddMIMEType(531, "text/enriched");
        AddMIMEType(532, "text/h323", "323");
        AddMIMEType(533, "text/html", "htm html shtml", "html");
        AddMIMEType(534, "text/iuls", "uls");
        AddMIMEType(535, "text/mathml", "mml");
        AddMIMEType(536, "text/parityfec");
        AddMIMEType(537, "text/plain", "asc txt text diff pot", "txt");
        AddMIMEType(538, "text/prs.lines.tag");
        AddMIMEType(539, "text/rfc822-headers");
        AddMIMEType(540, "text/richtext", "rtx");
        AddMIMEType(541, "text/rtf", "rtf");
        AddMIMEType(542, "text/scriptlet", "sct wsc");
        AddMIMEType(543, "text/t140");
        AddMIMEType(544, "text/texmacs", "tm ts");
        AddMIMEType(545, "text/tab-separated-values", "tsv");
        AddMIMEType(546, "text/uri-list");
        AddMIMEType(547, "text/vnd.abc");
        AddMIMEType(548, "text/vnd.curl");
        AddMIMEType(549, "text/vnd.DMClientScript");
        AddMIMEType(550, "text/vnd.flatland.3dml");
        AddMIMEType(551, "text/vnd.fly");
        AddMIMEType(552, "text/vnd.fmi.flexstor");
        AddMIMEType(553, "text/vnd.in3d.3dml");
        AddMIMEType(554, "text/vnd.in3d.spot");
        AddMIMEType(555, "text/vnd.IPTC.NewsML");
        AddMIMEType(556, "text/vnd.IPTC.NITF");
        AddMIMEType(557, "text/vnd.latex-z");
        AddMIMEType(558, "text/vnd.motorola.reflex");
        AddMIMEType(559, "text/vnd.ms-mediapackage");
        AddMIMEType(560, "text/vnd.sun.j2me.app-descriptor", "jad");
        AddMIMEType(561, "text/vnd.wap.si");
        AddMIMEType(562, "text/vnd.wap.sl");
        AddMIMEType(563, "text/vnd.wap.wml", "wml");
        AddMIMEType(564, "text/vnd.wap.wmlscript", "wmls");
        AddMIMEType(565, "text/x-c++hdr", "h++ hpp hxx hh", "hh");
        AddMIMEType(566, "text/x-c++src", "c++ cpp cxx cc", "cc");
        AddMIMEType(567, "text/x-chdr", "h");
        AddMIMEType(568, "text/x-crontab");
        AddMIMEType(569, "text/x-csh", "csh");
        AddMIMEType(570, "text/x-csrc", "c");
        AddMIMEType(571, "text/x-java", "java");
        AddMIMEType(572, "text/x-makefile");
        AddMIMEType(573, "text/x-moc", "moc");
        AddMIMEType(574, "text/x-pascal", "p pas", "pas");
        AddMIMEType(575, "text/x-pcs-gcd", "gcd");
        AddMIMEType(576, "text/x-perl", "pl pm", "pl");
        AddMIMEType(577, "text/x-python", "py");
        AddMIMEType(578, "text/x-server-parsed-html", "shmtl", "shtml");
        AddMIMEType(579, "text/x-setext", "etx");
        AddMIMEType(580, "text/x-sh", "sh");
        AddMIMEType(581, "text/x-tcl", "tcl tk", "tcl");
        AddMIMEType(582, "text/x-tex", "tex ltx sty cls", "tex");
        AddMIMEType(583, "text/x-vcalendar", "vcs");
        AddMIMEType(584, "text/x-vcard", "vcf");
        AddMIMEType(585, "video/dl", "dl");
        AddMIMEType(586, "video/fli", "fli");
        AddMIMEType(587, "video/gl", "gl");
        AddMIMEType(588, "video/mpeg", "mpeg mpg mpe", "mpeg");
        AddMIMEType(589, "video/mp4", "mp4");
        AddMIMEType(590, "video/quicktime", "qt mov", "mov");
        AddMIMEType(591, "video/mp4v-es");
        AddMIMEType(592, "video/parityfec");
        AddMIMEType(593, "video/pointer");
        AddMIMEType(594, "video/vnd.fvt");
        AddMIMEType(595, "video/vnd.motorola.video");
        AddMIMEType(596, "video/vnd.motorola.videop");
        AddMIMEType(597, "video/vnd.mpegurl", "mxu");
        AddMIMEType(598, "video/vnd.mts");
        AddMIMEType(599, "video/vnd.nokia.interleaved-multimedia");
        AddMIMEType(600, "video/vnd.vivo");
        AddMIMEType(601, "video/x-dv", "dif dv");
        AddMIMEType(602, "video/x-la-asf", "lsf lsx", "lsf");
        AddMIMEType(603, "video/x-mng", "mng");
        AddMIMEType(604, "video/x-ms-asf", "asf asx", "asf");
        AddMIMEType(605, "video/x-ms-wm", "wm");
        AddMIMEType(606, "video/x-ms-wmv", "wmv");
        AddMIMEType(607, "video/x-ms-wmx", "wmx");
        AddMIMEType(608, "video/x-ms-wvx", "wvx");
        AddMIMEType(609, "video/x-msvideo", "avi");
        AddMIMEType(610, "video/x-sgi-movie", "movie");
        AddMIMEType(611, "x-conference/x-cooltalk", "ice");
        AddMIMEType(612, "x-world/x-vrml", "vrm vrml wrl", "vrml");
        AddMIMEType(613, "binary/zip-compressed", "zip");
        AddMIMEType(614, "video/ogg", "ogv");
        AddMIMEType(615, "video/matroska", "mkv");
        AddMIMEType(616, "video/flash", "flv");
        AddMIMEType(617, "video/ogg-media", "ogm");
        AddMIMEType(618, "application/x-7z-compressed", "7z");
        AddMIMEType(619, "audio/speex", "spx");
        AddMIMEType(620, "audio/ogg", "oga");
        AddMIMEType(621, "audio/flac", "flac");
        AddMIMEType(622, "image/webp", "webp");
        AddMIMEType(623, "image/avif", "avif");
        AddMIMEType(624, "image/heic", "heic");
        AddMIMEType(625, "image/heif", "heif");
        AddMIMEType(626, "image/bpg", "bpg");
        AddMIMEType(627, "image/jxl", "jxl");
        AddMIMEType(628, "image/emf", "emf");
        AddMIMEType(629, "image/vnd-ms.dds", "dds");
        AddMIMEType(630, "image/x-exr", "exr");
        AddMIMEType(631, "video/webm", "webm");
        AddMIMEType(632, "video/3gpp", "3gp");
        AddMIMEType(633, "video/3gpp2", "3g2");
        AddMIMEType(634, "audio/x-ape", "ape");
        AddMIMEType(635, "application/gzip", "gz");
        AddMIMEType(636, "application/x-xz", "xz");
        AddMIMEType(637, "application/zstd", "zst");
        AddMIMEType(638, "application/vnd.ms-cab-compressed", "cab");
        AddMIMEType(639, "application/vnd.openxmlformats-officedocument.wordprocessingml.document", "docx");
        AddMIMEType(640, "application/vnd.openxmlformats-officedocument.presentationml.presentation", "pptx");
        AddMIMEType(641, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "xlsx");
        AddMIMEType(642, "application/msix", "msix");
        AddMIMEType(643, "application/vnd.android.package-archive", "apk");
        AddMIMEType(644, "application/vnd.rn-realmedia", "rm");
        AddMIMEType(645, "application/vnd.rn-realmedia-vbr", "rmvb");
    }

    /// <summary>Guess a MIME type from a filename.</summary>
    /// <param name="noDefault">If true, return null rather than DEFAULT_MIME_TYPE when unknown.</param>
    public static string GuessMIMEType(string arg, bool noDefault)
    {
        lock (Sync)
        {
            int x = arg.LastIndexOf('.');
            if (x == -1 || x == arg.Length - 1) return noDefault ? null : DEFAULT_MIME_TYPE;
            string ext = arg.Substring(x + 1).ToLowerInvariant();
            if (mimeTypesByExtension.TryGetValue(ext, out short mimeIndex)) return mimeTypesByNumber[mimeIndex];
            return noDefault ? null : DEFAULT_MIME_TYPE;
        }
    }

    /// <returns>The primary extension for a MIME type, or null.</returns>
    public static string GetExtension(string type)
    {
        lock (Sync)
        {
            short typeNumber = ByName(type);
            if (typeNumber < 0) return null;
            return primaryExtensionByMimeNumber.TryGetValue(typeNumber, out var e) ? e : null;
        }
    }

    /// <returns>True if oldExt is a valid extension for the given MIME type.</returns>
    public static bool IsValidExt(string expectedMimeType, string oldExt)
    {
        lock (Sync)
        {
            short typeNumber = ByName(expectedMimeType);
            if (typeNumber < 0) return false;
            if (!allExtensionsByMimeNumber.TryGetValue(typeNumber, out var extensions) || extensions == null) return false;
            foreach (string extension in extensions)
                if (string.Equals(oldExt, extension, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }
    }

    public static bool IsValidExt(MediaType parsedType, string forceCompatibleExtension) =>
        IsValidExt(parsedType.GetPlainType(), forceCompatibleExtension);

    private const string TOP_LEVEL = "(?>[a-zA-Z-]+)";
    private const string CHARS = @"(?>[a-zA-Z0-9+_\-\.]+)";
    private const string PARAM = @"(?>;[ \t\n\x0B\f\r]*" + CHARS + "=" + "((" + CHARS + ")|(\".*\")))";
    private static readonly Regex MIME_TYPE = new("^(?:" + TOP_LEVEL + "/" + CHARS + @"[ \t\n\x0B\f\r]*" + PARAM + "*)\\z", RegexOptions.CultureInvariant | RegexOptions.Singleline);
    private static readonly Regex INFOCALYPSE_DIRTY_HACK = new(@"^application/mercurial-bundle;[0-9]{1,6}\z", RegexOptions.CultureInvariant);

    public static bool IsPlausibleMIMEType(string mimeType)
    {
        if (MIME_TYPE.IsMatch(mimeType)) return true;
        // FIXME dirty hack for backwards compatibility with old Infocalypse repo's
        return INFOCALYPSE_DIRTY_HACK.IsMatch(mimeType);
    }

    internal static string[] GetMIMETypes()
    {
        lock (Sync) return mimeTypesByNumber.ToArray();
    }

    /// <summary>Ensure that a filename has an extension that matches the expected MIME type.</summary>
    public static string ForceExtension(string s, string expectedMimeType)
    {
        int dotIdx = s.LastIndexOf('.');
        string ext = GetExtension(expectedMimeType) ?? "bin";
        if (dotIdx == -1 && expectedMimeType != null)
        {
            s += '.' + ext;
            return s;
        }
        if (dotIdx != -1)
        {
            string oldExt = s.Substring(dotIdx + 1);
            if (IsValidExt(expectedMimeType, oldExt)) return s;
            return s + '.' + ext;
        }
        return s + '.' + ext;
    }
}
