using System.Collections.ObjectModel;
using Freenet.Compat;
using Freenet.Pluginmanager;

namespace Freenet.L10n;

/// <summary>
/// The ISO 639-3 language code table, loaded from the embedded "freenet/l10n/iso-639-3_20100707.tab".
/// Converted from freenet.l10n.ISO639_3.
/// </summary>
public sealed class ISO639_3
{
    public sealed class LanguageCode : IComparable<LanguageCode>, IEquatable<LanguageCode>
    {
        /// <summary>The three-letter ISO 639-3 code.</summary>
        public readonly string id;
        /// <summary>Equivalent 639-2 identifier of the bibliographic application code set, if there is one.</summary>
        public readonly string part2B;
        /// <summary>Equivalent 639-2 identifier of the terminology application code set, if there is one.</summary>
        public readonly string part2T;
        /// <summary>Equivalent 639-1 identifier, if there is one.</summary>
        public readonly string part1;

        public enum Scope
        {
            Individual,
            Macrolanguage,
            Special,
        }

        internal static Scope ScopeFromTabFile(string abbreviation) => abbreviation switch
        {
            "I" => Scope.Individual,
            "M" => Scope.Macrolanguage,
            "S" => Scope.Special,
            _ => throw new ArgumentException("Unknown scope abbreviation: " + abbreviation),
        };

        public readonly Scope scope;

        public enum Type
        {
            Ancient,
            Constructed,
            Extinct,
            Historical,
            Living,
            Special,
        }

        internal static Type TypeFromTabFile(string abbreviation) => abbreviation switch
        {
            "A" => Type.Ancient,
            "C" => Type.Constructed,
            "E" => Type.Extinct,
            "H" => Type.Historical,
            "L" => Type.Living,
            "S" => Type.Special,
            _ => throw new ArgumentException("Unknwon type abbreviation: " + abbreviation),
        };

        public readonly Type type;

        /// <summary>The reference name of the language.</summary>
        public readonly string referenceName;

        /// <summary>A comment, or null.</summary>
        public readonly string comment;

        internal LanguageCode(string myId, string myPart2B, string myPart2T, string myPart1, Scope myScope, Type myType, string myReferenceName, string myComment)
        {
            if (myId == null) throw new NullReferenceException();
            if (myId.Length > 3) throw new ArgumentException();
            if (myPart2B != null && myPart2B.Length > 3) throw new ArgumentException();
            if (myPart2T != null && myPart2T.Length > 3) throw new ArgumentException();
            if (myPart1 != null && myPart1.Length > 2) throw new ArgumentException();
            if (myReferenceName == null) throw new NullReferenceException();
            if (myReferenceName.Length > 150) throw new ArgumentException();
            if (myComment != null && myComment.Length > 150) throw new ArgumentException();
            id = myId.ToLowerInvariant();
            part2B = myPart2B.ToLowerInvariant();
            part2T = myPart2T.ToLowerInvariant();
            part1 = myPart1.ToLowerInvariant();
            scope = myScope;
            type = myType;
            referenceName = myReferenceName;
            comment = myComment;
        }

        public bool Equals(LanguageCode other) => other != null && id == other.id;

        public override bool Equals(object o) => o is LanguageCode l && Equals(l);

        public override int GetHashCode() => Java.StringHashCode(id);

        public int CompareTo(LanguageCode o) => string.CompareOrdinal(id, o.id);

        public override string ToString() => id + " = " + referenceName + " (scope: " + scope + "; type: " + type + ")";
    }

    private static Dictionary<string, LanguageCode> LoadFromTabFile()
    {
        var codes = new Dictionary<string, LanguageCode>(7705 * 2);
        try
        {
            using var @in = typeof(ISO639_3).Assembly.GetManifestResourceStream("freenet/l10n/iso-639-3_20100707.tab")
                            ?? throw new InvalidOperationException("Could not open the language codes resource");
            using var br = new StreamReader(@in, Java.Utf8, detectEncodingFromByteOrderMarks: false);
            string[] headerTokens = br.ReadLine().Split('\t');
            if (headerTokens[0].TrimStart('﻿') != "Id"
                || headerTokens[1] != "Part2B"
                || headerTokens[2] != "Part2T"
                || headerTokens[3] != "Part1"
                || headerTokens[4] != "Scope"
                || headerTokens[5] != "Language_Type"
                || headerTokens[6] != "Ref_Name"
                || headerTokens[7] != "Comment")
                throw new InvalidOperationException("File header does not match the expected header.");

            for (string line = br.ReadLine(); line != null; line = br.ReadLine())
            {
                line = line.JavaTrim();
                if (line.Length == 0) continue;
                string[] tokens = line.JavaSplit('\t');
                if (tokens.Length != 8 && tokens.Length != 7) throw new InvalidOperationException("Line with invalid token amount: " + line);
                var newCode = new LanguageCode(tokens[0], tokens[1], tokens[2], tokens[3],
                    LanguageCode.ScopeFromTabFile(tokens[4]), LanguageCode.TypeFromTabFile(tokens[5]),
                    tokens[6], tokens.Length == 8 ? tokens[7] : null);
                if (!codes.TryAdd(newCode.id, newCode)) throw new InvalidOperationException("Duplicate language code: " + newCode);
            }
        }
        catch (Exception e) when (e is not InvalidOperationException)
        {
            throw new InvalidOperationException(e.Message, e);
        }
        return codes;
    }

    private readonly IReadOnlyDictionary<string, LanguageCode> allLanguagesCache;

    public ISO639_3()
    {
        allLanguagesCache = new ReadOnlyDictionary<string, LanguageCode>(LoadFromTabFile());
    }

    /// <summary>Get all ISO 639-3 language codes, keyed by id.</summary>
    public IReadOnlyDictionary<string, LanguageCode> GetLanguages() => allLanguagesCache;

    public Dictionary<string, LanguageCode> GetLanguagesByScopeAndType(LanguageCode.Scope scope, LanguageCode.Type type)
    {
        var result = new Dictionary<string, LanguageCode>();
        foreach (var c in GetLanguages().Values)
            if (c.scope == scope && c.type == type) result[c.id] = c; // fields are readonly, no clone needed
        return result;
    }

    /// <summary>Returns the language code for "multiple languages".</summary>
    public LanguageCode GetMultilingualCode() => GetLanguages()["mul"];
}

/// <summary>Converted from freenet.l10n.PluginL10n: a BaseL10n for a plugin's own translation files.</summary>
public class PluginL10n
{
    private readonly BaseL10n b;

    public PluginL10n(IFredPluginBaseL10n plugin) : this(plugin, NodeL10n.GetBase().GetSelectedLanguage()) { }

    public PluginL10n(IFredPluginBaseL10n plugin, BaseL10n.LANGUAGE lang)
    {
        b = new BaseL10n(plugin.GetL10nFilesBasePath(), plugin.GetL10nFilesMask(), plugin.GetL10nOverrideFilesMask(), lang, plugin.GetPluginClassLoader());
    }

    public BaseL10n GetBase() => b;
}
