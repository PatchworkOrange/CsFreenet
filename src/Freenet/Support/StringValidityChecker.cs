using System.Globalization;

namespace Freenet.Support;

/// <summary>Class for checking whether strings contain certain characters. Converted from freenet.support.StringValidityChecker.</summary>
public static class StringValidityChecker
{
    /// <summary>
    /// Taken from http://kb.mozillazine.org/Network.IDN.blacklist_chars. FIXME: Once we have a
    /// working IDN-checker, check whether it already blacklists these characters.
    /// </summary>
    private static readonly HashSet<char> idnBlacklist = new()
    {
        (char)0x0020, (char)0x00A0, (char)0x00BC, (char)0x00BD, (char)0x01C3, (char)0x0337, (char)0x0338,
        (char)0x05C3, (char)0x05F4, (char)0x06D4, (char)0x0702, (char)0x115F, (char)0x1160, (char)0x2000,
        (char)0x2001, (char)0x2002, (char)0x2003, (char)0x2004, (char)0x2005, (char)0x2006, (char)0x2007,
        (char)0x2008, (char)0x2009, (char)0x200A, (char)0x200B, (char)0x2024, (char)0x2027, (char)0x2028,
        (char)0x2029, (char)0x202F, (char)0x2039, (char)0x203A, (char)0x2044, (char)0x205F, (char)0x2154,
        (char)0x2155, (char)0x2156, (char)0x2159, (char)0x215A, (char)0x215B, (char)0x215F, (char)0x2215,
        (char)0x23AE, (char)0x29F6, (char)0x29F8, (char)0x2AFB, (char)0x2AFD, (char)0x2FF0, (char)0x2FF1,
        (char)0x2FF2, (char)0x2FF3, (char)0x2FF4, (char)0x2FF5, (char)0x2FF6, (char)0x2FF7, (char)0x2FF8,
        (char)0x2FF9, (char)0x2FFA, (char)0x2FFB, (char)0x3000, (char)0x3002, (char)0x3014, (char)0x3015,
        (char)0x3033, (char)0x3164, (char)0x321D, (char)0x321E, (char)0x33AE, (char)0x33AF, (char)0x33C6,
        (char)0x33DF, (char)0xFE14, (char)0xFE15, (char)0xFE3F, (char)0xFE5D, (char)0xFE5E, (char)0xFEFF,
        (char)0xFF0E, (char)0xFF0F, (char)0xFF61, (char)0xFFA0, (char)0xFFF9, (char)0xFFFA, (char)0xFFFB,
        (char)0xFFFC, (char)0xFFFD,
    };

    /// <summary>Taken from http://en.wikipedia.org/w/index.php?title=Filename&amp;oldid=344618757</summary>
    private static readonly HashSet<char> windowsReservedPrintableFilenameCharacters = new() { '/', '\\', '?', '*', ':', '|', '"', '<', '>' };

    /// <summary>Taken from http://en.wikipedia.org/w/index.php?title=Filename&amp;oldid=344618757</summary>
    private static readonly HashSet<string> windowsReservedFilenames = new()
    {
        "aux", "clock$", "com1", "com2", "com3", "com4", "com5", "com6", "com7", "com8", "com9", "con",
        "lpt1", "lpt2", "lpt3", "lpt4", "lpt5", "lpt6", "lpt7", "lpt8", "lpt9", "nul", "prn",
    };

    /// <summary>Taken from http://en.wikipedia.org/w/index.php?title=Filename&amp;oldid=344618757</summary>
    private static readonly HashSet<char> macOSReservedPrintableFilenameCharacters = new() { ':', '/' };

    public static bool IsWindowsReservedPrintableFilenameCharacter(char c) => windowsReservedPrintableFilenameCharacters.Contains(c);

    public static bool IsWindowsReservedFilename(string filename)
    {
        filename = filename.ToLowerInvariant();
        // For files with multiple dots, the part before the first dot counts as the filename. E.g. "con.blah.txt" is reserved.
        int nameEnd = filename.IndexOf('.');
        if (nameEnd == -1) nameEnd = filename.Length;
        return windowsReservedFilenames.Contains(filename.Substring(0, nameEnd));
    }

    public static bool IsMacOSReservedPrintableFilenameCharacter(char c) => macOSReservedPrintableFilenameCharacters.Contains(c);

    public static bool IsUnixReservedPrintableFilenameCharacter(char c) => c == '/';

    /// <summary>Check for any values in the string that are not valid Unicode characters.</summary>
    public static bool ContainsNoIDNBlacklistCharacters(string text)
    {
        foreach (char c in text)
            if (idnBlacklist.Contains(c)) return false;
        return true;
    }

    /// <summary>Check whether a string contains no linebreak characters (line/paragraph separators, \n, \r).</summary>
    public static bool ContainsNoLinebreaks(string text)
    {
        foreach (char c in text)
        {
            var t = CharUnicodeInfo.GetUnicodeCategory(c);
            if (t == UnicodeCategory.LineSeparator || t == UnicodeCategory.ParagraphSeparator || c == '\n' || c == '\r') return false;
        }
        return true;
    }

    /// <summary>Check for any values in the string that are not valid Unicode characters (noncharacters ending FFFE/FFFF, unpaired surrogates).</summary>
    public static bool ContainsNoInvalidCharacters(string text)
    {
        for (int i = 0; i < text.Length;)
        {
            int c;
            if (char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
            {
                c = char.ConvertToUtf32(text[i], text[i + 1]);
                i += 2;
            }
            else
            {
                c = text[i];
                i++;
            }
            if ((c & 0xFFFE) == 0xFFFE || (c <= 0xFFFF && char.IsSurrogate((char)c))) return false;
        }
        return true;
    }

    /// <summary>Check for control characters (Unicode category Cc).</summary>
    public static bool ContainsNoControlCharacters(string text)
    {
        foreach (char c in text)
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.Control) return false;
        return true;
    }

    /// <summary>Check for invalid formatting: unbalanced directional embeddings/overrides or interlinear annotations.</summary>
    public static bool ContainsNoInvalidFormatting(string text)
    {
        int dirCount = 0;
        bool inAnnotatedText = false;
        bool inAnnotation = false;

        foreach (char c in text)
        {
            if (c == 0x202A // LEFT-TO-RIGHT EMBEDDING
                || c == 0x202B // RIGHT-TO-LEFT EMBEDDING
                || c == 0x202D // LEFT-TO-RIGHT OVERRIDE
                || c == 0x202E) // RIGHT-TO-LEFT OVERRIDE
            {
                dirCount++;
            }
            else if (c == 0x202C) // POP DIRECTIONAL FORMATTING
            {
                dirCount--;
                if (dirCount < 0) return false;
            }
            else if (c == 0xFFF9) // INTERLINEAR ANNOTATION ANCHOR
            {
                if (inAnnotatedText || inAnnotation) return false;
                inAnnotatedText = true;
            }
            else if (c == 0xFFFA) // INTERLINEAR ANNOTATION SEPARATOR
            {
                if (!inAnnotatedText) return false;
                inAnnotatedText = false;
                inAnnotation = true;
            }
            else if (c == 0xFFFB) // INTERLINEAR ANNOTATION TERMINATOR
            {
                if (!inAnnotation) return false;
                inAnnotation = false;
            }
        }
        return dirCount == 0 && !inAnnotatedText && !inAnnotation;
    }

    /// <returns>True if the string consists only of a-z, A-Z and 0-9.</returns>
    public static bool IsLatinLettersAndNumbersOnly(string text)
    {
        foreach (char c in text)
        {
            if ((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9')) continue;
            return false;
        }
        return true;
    }
}
