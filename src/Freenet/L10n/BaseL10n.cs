using System.Reflection;
using System.Text.RegularExpressions;
using Freenet.Compat;
using Freenet.Support;
using Freenet.Support.IO;

namespace Freenet.L10n;

/// <summary>
/// Handles all localization: loads the translation for the selected language from the embedded
/// "freenet/l10n/freenet.l10n.${lang}.properties" resources (falling back to English and then to
/// the key itself), plus a user override file. Converted from freenet.l10n.BaseL10n.
/// <para>
/// The HTML helpers (getHTMLNode, addL10nSubstitution) live in BaseL10n.Html.cs, converted
/// together with HTMLNode.
/// </para>
/// </summary>
public partial class BaseL10n
{
    /// <summary>Languages, with their short code, native name, ISO code and Windows locale aliases. Ordinals match the Java enum.</summary>
    public sealed class LANGUAGE
    {
        public static readonly LANGUAGE CROATIAN = new(0, nameof(CROATIAN), "hr", "Hrvatski", "hrv", ["WINDOWS041A"]);
        public static readonly LANGUAGE ENGLISH = new(1, nameof(ENGLISH), "en", "English", "eng",
            ["WINDOWS0409", "WINDOWS0809", "WINDOWS0C09", "WINDOWS1009", "WINDOWS1409", "WINDOWS1809", "WINDOWS1C09", "WINDOWS2009", "WINDOWS2409", "WINDOWS2809", "WINDOWS2C09", "WINDOWS3009", "WINDOWS3409"]);
        public static readonly LANGUAGE HUNGARIAN = new(2, nameof(HUNGARIAN), "hu", "magyar", "hun", ["WINDOWS040E"]);
        public static readonly LANGUAGE SPANISH = new(3, nameof(SPANISH), "es", "Español", "spa",
            ["WINDOWS040A", "WINDOWS080A", "WINDOWS0C0A", "WINDOWS100A", "WINDOWS140A", "WINDOWS180A", "WINDOWS1C0A", "WINDOWS200A", "WINDOWS240A", "WINDOWS280A", "WINDOWS2C0A", "WINDOWS300A", "WINDOWS340A", "WINDOWS380A", "WINDOWS3C0A", "WINDOWS400A", "WINDOWS440A", "WINDOWS480A", "WINDOWS4C0A", "WINDOWS500A"]);
        public static readonly LANGUAGE DANISH = new(4, nameof(DANISH), "da", "Dansk", "dan", ["WINDOWS0406"]);
        public static readonly LANGUAGE DUTCH = new(5, nameof(DUTCH), "nl", "Nederlands", "nld", ["WINDOWS0413", "WINDOWS0813"]);
        public static readonly LANGUAGE GERMAN = new(6, nameof(GERMAN), "de", "Deutsch", "deu", ["WINDOWS0407", "WINDOWS0807", "WINDOWS0C07", "WINDOWS1007", "WINDOWS1407"]);
        public static readonly LANGUAGE FINNISH = new(7, nameof(FINNISH), "fi", "Suomi", "fin", ["WINDOWS040B"]);
        public static readonly LANGUAGE FRENCH = new(8, nameof(FRENCH), "fr", "Français", "fra", ["WINDOWS040C", "WINDOWS080C", "WINDOWS0C0C", "WINDOWS100C", "WINDOWS140C", "WINDOWS180C"]);
        public static readonly LANGUAGE ITALIAN = new(9, nameof(ITALIAN), "it", "Italiano", "ita", ["WINDOWS0410", "WINDOWS0810"]);
        public static readonly LANGUAGE NORWEGIAN = new(10, nameof(NORWEGIAN), "nb-no", "Bokmål", "nob", ["WINDOWS0414", "WINDOWS0814"]);
        public static readonly LANGUAGE POLISH = new(11, nameof(POLISH), "pl", "Polski", "pol", ["WINDOWS0415"]);
        public static readonly LANGUAGE SWEDISH = new(12, nameof(SWEDISH), "sv", "Svenska", "swe", ["WINDOWS041D", "WINDOWS081D"]);
        public static readonly LANGUAGE CHINESE = new(13, nameof(CHINESE), "zh-cn", "中文(简体)", "chn", ["WINDOWS0804", "WINDOWS1004"]);
        public static readonly LANGUAGE CHINESE_TAIWAN = new(14, nameof(CHINESE_TAIWAN), "zh-tw", "中文(繁體)", "zh-tw", ["WINDOWS0404", "WINDOWS0C04", "WINDOWS1404"]);
        public static readonly LANGUAGE RUSSIAN = new(15, nameof(RUSSIAN), "ru", "Русский", "rus", ["WINDOWS0419"]); // Just one variant for russian.
        public static readonly LANGUAGE JAPANESE = new(16, nameof(JAPANESE), "ja", "日本語", "jpn", ["WINDOWS0411"]);
        public static readonly LANGUAGE PORTUGUESE = new(17, nameof(PORTUGUESE), "pt-PT", "Português do Portugal", "pt", ["WINDOWS0816"]);
        public static readonly LANGUAGE BRAZILIAN_PORTUGUESE = new(18, nameof(BRAZILIAN_PORTUGUESE), "pt-br", "Português do Brasil", "pt-br", ["WINDOWS0416"]);
        public static readonly LANGUAGE GREEK = new(19, nameof(GREEK), "el", "Ελληνικά", "ell", ["WINDOWS0408"]);
        public static readonly LANGUAGE UNLISTED = new(20, nameof(UNLISTED), "unlisted", "unlisted", "unlisted", []);

        private static readonly LANGUAGE[] all =
        [
            CROATIAN, ENGLISH, HUNGARIAN, SPANISH, DANISH, DUTCH, GERMAN, FINNISH, FRENCH, ITALIAN, NORWEGIAN, POLISH,
            SWEDISH, CHINESE, CHINESE_TAIWAN, RUSSIAN, JAPANESE, PORTUGUESE, BRAZILIAN_PORTUGUESE, GREEK, UNLISTED,
        ];

        /// <summary>The two-letter code, e.g. "en" (used in file names).</summary>
        public readonly string shortCode;
        /// <summary>The full name, e.g. "English".</summary>
        public readonly string fullName;
        /// <summary>The ISO 639-3 code, e.g. "eng".</summary>
        public readonly string isoCode;
        /// <summary>Windows locale aliases.</summary>
        public readonly string[] aliases;
        private readonly int ordinal;
        private readonly string name;

        private LANGUAGE(int ordinal, string name, string shortCode, string fullName, string isoCode, string[] aliases)
        {
            this.ordinal = ordinal;
            this.name = name;
            this.shortCode = shortCode;
            this.fullName = fullName;
            this.isoCode = isoCode;
            this.aliases = aliases;
        }

        public int Ordinal() => ordinal;

        public string Name() => name;

        public override string ToString() => name;

        public static LANGUAGE[] Values() => (LANGUAGE[])all.Clone();

        /// <summary>Create a new LANGUAGE instance based on a string (code, full name, ISO code, enum name or alias), case-insensitive.</summary>
        /// <returns>The language, or null if none matches.</returns>
        public static LANGUAGE MapToLanguage(string whatever)
        {
            foreach (var currentLanguage in all)
            {
                if (currentLanguage.shortCode.Equals(whatever, StringComparison.OrdinalIgnoreCase) ||
                    currentLanguage.fullName.Equals(whatever, StringComparison.OrdinalIgnoreCase) ||
                    currentLanguage.isoCode.Equals(whatever, StringComparison.OrdinalIgnoreCase) ||
                    currentLanguage.ToString().Equals(whatever, StringComparison.OrdinalIgnoreCase))
                {
                    return currentLanguage;
                }
                if (currentLanguage.aliases != null)
                {
                    foreach (string s in currentLanguage.aliases)
                        if (string.Equals(whatever, s, StringComparison.OrdinalIgnoreCase)) return currentLanguage;
                }
            }
            return null;
        }

        /// <returns>The full names of all languages, sorted, with "unlisted" last.</returns>
        public static string[] ValuesWithFullNames()
        {
            var result = new List<string>(all.Length);
            foreach (var l in all)
                if (l != UNLISTED) result.Add(l.fullName);
            // Java's Collections.sort on Strings is ordinal.
            result.Sort(StringComparer.Ordinal);
            result.Add(UNLISTED.fullName);
            return result.ToArray();
        }

        public static LANGUAGE GetDefault() => ENGLISH;
    }

    private enum FallbackState
    {
        CURRENT_LANG,
        FALLBACK_LANG,
        KEY,
        END,
    }

    private LANGUAGE lang;
    private readonly string l10nFilesBasePath;
    private readonly string l10nFilesMask;
    private readonly string l10nOverrideFilesMask;
    private SimpleFieldSet currentTranslation;
    private SimpleFieldSet fallbackTranslation;
    private SimpleFieldSet translationOverride;
    private readonly Assembly cl;

    private static Assembly GetClassLoaderFallback() => typeof(BaseL10n).Assembly;

    /// <summary>Create a new BaseL10n object, using the default language.</summary>
    public BaseL10n(string l10nFilesBasePath, string l10nFilesMask, string l10nOverrideFilesMask)
        : this(l10nFilesBasePath, l10nFilesMask, l10nOverrideFilesMask, LANGUAGE.GetDefault()) { }

    /// <summary>Create a new BaseL10n object.</summary>
    /// <param name="l10nFilesBasePath">Base path of the l10n resources, e.g. "freenet/l10n/".</param>
    /// <param name="l10nFilesMask">File mask with "${lang}" placeholder, e.g. "freenet.l10n.${lang}.properties".</param>
    /// <param name="l10nOverrideFilesMask">Override file mask (a path on disk).</param>
    public BaseL10n(string l10nFilesBasePath, string l10nFilesMask, string l10nOverrideFilesMask, LANGUAGE lang)
        : this(l10nFilesBasePath, l10nFilesMask, l10nOverrideFilesMask, lang, GetClassLoaderFallback()) { }

    /// <param name="cl">The assembly containing the l10n resources (Java: the ClassLoader).</param>
    public BaseL10n(string l10nFilesBasePath, string l10nFilesMask, string l10nOverrideFilesMask, LANGUAGE lang, Assembly cl)
    {
        if (!l10nFilesBasePath.EndsWith('/')) l10nFilesBasePath += "/";
        this.l10nFilesBasePath = l10nFilesBasePath;
        this.l10nFilesMask = l10nFilesMask;
        this.l10nOverrideFilesMask = l10nOverrideFilesMask;
        this.cl = cl;
        SetLanguage(lang);
    }

    /// <summary>Get the full base name of the L10n file used by the given language.</summary>
    public string GetL10nFileName(LANGUAGE lang) => l10nFilesBasePath + l10nFilesMask.Replace("${lang}", lang.shortCode);

    /// <summary>Get the name of the user override file for the given language.</summary>
    public string GetL10nOverrideFileName(LANGUAGE lang) => l10nOverrideFilesMask.Replace("${lang}", lang.shortCode);

    /// <summary>Set the default language used by the framework.</summary>
    /// <exception cref="MissingResourceException">If the language is null.</exception>
    public void SetLanguage(LANGUAGE selectedLanguage)
    {
        if (selectedLanguage == null) throw new MissingResourceException("LANGUAGE given is null !", GetType().FullName, "");
        lang = selectedLanguage;
        Logger.Normal(GetType(), "Changing the current language to : " + lang);
        try
        {
            LoadOverrideFileOrBackup();
        }
        catch (IOException e)
        {
            translationOverride = null;
            Logger.Error(this, "IOError while accessing the file!" + e.Message, e);
        }
        currentTranslation = LoadTranslation(lang);
        if (currentTranslation == null)
        {
            Logger.Error(this, "The translation file for " + lang + " is invalid. The node will load an empty template.");
            currentTranslation = null;
        }
    }

    /// <summary>Opens a resource from the assembly, by its Java-style path name.</summary>
    internal static Stream GetResourceAsStream(Assembly asm, string name) => asm.GetManifestResourceStream(name);

    /// <summary>Try loading the override file, or the backup override file if it exists.</summary>
    private void LoadOverrideFileOrBackup()
    {
        using (var overrideInputStream = GetResourceAsStream(cl, GetL10nOverrideFileName(lang)))
        {
            if (overrideInputStream != null)
            {
                Logger.Normal(this, "Override file found in classpath.");
                translationOverride = SimpleFieldSet.ReadFrom(overrideInputStream, false, false);
                return;
            }
        }
        string tmpFile = GetL10nOverrideFileName(lang);
        var tmpInfo = new FileInfo(tmpFile);
        if (tmpInfo.Exists && tmpInfo.Length > 0)
        {
            Logger.Normal(this, "Override file detected : let's try to load it");
            translationOverride = SimpleFieldSet.ReadFrom(tmpFile, false, false);
        }
        else
        {
            // try to restore a backup
            var backup = new FileInfo(tmpFile + ".bak");
            if (backup.Exists && backup.Length > 0)
            {
                Logger.Normal(this, "Override-backup file detected : let's try to load it");
                translationOverride = SimpleFieldSet.ReadFrom(backup.FullName, false, false);
            }
            else
            {
                translationOverride = null;
            }
        }
    }

    /// <summary>Load a translation file depending on the given name and using the given class loader.</summary>
    private SimpleFieldSet LoadTranslation(LANGUAGE lang)
    {
        try
        {
            using var @in = GetResourceAsStream(cl, GetL10nFileName(lang));
            if (@in != null) return SimpleFieldSet.ReadFrom(@in, false, false);
            Console.Error.WriteLine("Could not get resource : " + GetL10nFileName(lang));
            return null;
        }
        catch (Exception e)
        {
            Console.Error.WriteLine("Error while loading the l10n file from " + GetL10nFileName(lang) + " :" + e.Message);
            Console.Error.WriteLine(e);
            return null;
        }
    }

    /// <summary>Load the fallback translation (English), if not already loaded.</summary>
    private void LoadFallback()
    {
        lock (this)
        {
            if (fallbackTranslation == null)
            {
                fallbackTranslation = LoadTranslation(LANGUAGE.GetDefault());
                if (fallbackTranslation == null) fallbackTranslation = new SimpleFieldSet(true);
            }
        }
    }

    /// <summary>Get the language currently used by this BaseL10n.</summary>
    public LANGUAGE GetSelectedLanguage() => lang;

    /// <summary>Returns true if the key has been overridden by the user.</summary>
    public bool IsOverridden(string key) => translationOverride != null && translationOverride.Get(key) != null;

    /// <summary>Override a key with the given value, and save the override file.</summary>
    public void SetOverride(string key, string value)
    {
        key = key.JavaTrim();
        value = value.JavaTrim();
        translationOverride ??= new SimpleFieldSet(false);
        // If there is no need to keep it in the override, remove it... unless the original/default is the same as the translation
        if (value.Length == 0 || (currentTranslation != null && value == currentTranslation.Get(key)))
        {
            translationOverride.RemoveValue(key);
        }
        else
        {
            value = Regex.Replace(value, "(\r|\n|\t)+", "");
            translationOverride.PutOverwrite(key, value);
            Logger.Normal(GetType(), "Got a new translation key: set the Override!");
        }
        // Save the file to disk
        SaveTranslationFile();
    }

    /// <summary>Save the translation override to disk (via a temporary file then rename).</summary>
    private void SaveTranslationFile()
    {
        string finalFile = Path.GetFullPath(GetL10nOverrideFileName(lang));
        try
        {
            string tempFile = FileUtil.CreateTempFile(Path.GetFileName(finalFile), ".bak", Path.GetDirectoryName(finalFile));
            Logger.Minor(GetType(), "The temporary filename is : " + tempFile);
            using (var fos = new FileStream(tempFile, FileMode.Create, FileAccess.Write))
            {
                translationOverride.WriteToBigBuffer(fos);
            }
            FileUtil.MoveTo(tempFile, finalFile);
            Logger.Normal(GetType(), "Override file saved successfully!");
        }
        catch (IOException e)
        {
            Logger.Error(GetType(), "Error while saving the translation override: " + e.Message, e);
        }
    }

    /// <summary>Return a copy of the current translation file.</summary>
    public SimpleFieldSet GetCurrentLanguageTranslation() => currentTranslation == null ? null : new SimpleFieldSet(currentTranslation);

    /// <summary>Return a copy of the current translation override.</summary>
    public SimpleFieldSet GetOverrideForCurrentLanguageTranslation() => translationOverride == null ? null : new SimpleFieldSet(translationOverride);

    /// <summary>Return a copy of the fallback (English) translation.</summary>
    public SimpleFieldSet GetDefaultLanguageTranslation()
    {
        LoadFallback();
        return new SimpleFieldSet(fallbackTranslation);
    }

    /// <summary>Get a localized string; falls back to English, then to the key itself.</summary>
    public string GetString(string key) => GetStrings(key, FallbackState.CURRENT_LANG).First();

    /// <summary>Get a localized string, replacing everything from the first "${" up to the last "}" with replacementValue.</summary>
    public string GetString(string key, string replacementValue)
    {
        string str = GetStrings(key, FallbackState.CURRENT_LANG).First();
        // Java's String.replaceAll treats '$' and '\' in the replacement specially.
        return Regex.Replace(str, @"\$\{.*}", JavaReplacementToDotNet(replacementValue));
    }

    /// <summary>Get a localized string, returning null rather than falling back if it is not found and returnNullIfNotFound is set.</summary>
    public string GetString(string key, bool returnNullIfNotFound)
    {
        if (!returnNullIfNotFound) return GetString(key);
        string result = translationOverride?.Get(key);
        if (result != null) return result;
        result = currentTranslation?.Get(key);
        if (result == null)
            Logger.Normal(GetType(), "The translation for " + key + " hasn't been found (" + GetSelectedLanguage() + ")! please tell the maintainer.");
        return result;
    }

    /// <summary>Iterates the possible values for a key: the selected language, then the fallback language, then the key itself.</summary>
    private IEnumerable<string> GetStrings(string key, FallbackState state)
    {
        if (state == FallbackState.CURRENT_LANG)
        {
            state = FallbackState.FALLBACK_LANG;
            string value = GetString(key, true);
            if (value != null) yield return value;
        }
        if (state == FallbackState.FALLBACK_LANG)
        {
            state = FallbackState.KEY;
            if (GetSelectedLanguage() != LANGUAGE.GetDefault())
            {
                string value = GetFallbackString(key);
                if (value != null) yield return value;
            }
        }
        if (state == FallbackState.KEY) yield return key;
    }

    private string GetFallbackString(string key)
    {
        LoadFallback();
        string result = fallbackTranslation.Get(key);
        if (result == null)
        {
            Logger.Error(GetType(), "The default translation for " + key + " hasn't been found!");
            Console.Error.WriteLine("The default translation for " + key + " hasn't been found!");
            Console.Error.WriteLine(Environment.StackTrace);
        }
        return result;
    }

    /// <summary>Get the English (fallback) value of a key, or the key itself.</summary>
    public string GetDefaultString(string key) => GetStrings(key, FallbackState.FALLBACK_LANG).First();

    /// <summary>Get the English (fallback) value of a key with ${pattern} substitutions.</summary>
    public string GetDefaultString(string key, string[] patterns, string[] values)
    {
        System.Diagnostics.Debug.Assert(patterns.Length == values.Length);
        string result = GetDefaultString(key);
        for (int i = 0; i < patterns.Length; i++) result = ReplacePattern(result, patterns[i], values[i]);
        return result;
    }

    /// <summary>Get a localized string with ${pattern} substitutions.</summary>
    public string GetString(string key, string[] patterns, string[] values)
    {
        System.Diagnostics.Debug.Assert(patterns.Length == values.Length);
        string result = GetString(key);
        for (int i = 0; i < patterns.Length; i++) result = ReplacePattern(result, patterns[i], values[i]);
        return result;
    }

    /// <summary>Get a localized string with a single ${pattern} substitution.</summary>
    public string GetString(string key, string pattern, string value) => GetString(key, [pattern], [value]); // FIXME code efficiently!

    /// <summary>Equivalent of Java's result.replaceAll("\\$\\{" + pattern + "\\}", quoteReplacement(value)).</summary>
    private static string ReplacePattern(string result, string pattern, string value)
    {
        // The pattern is interpreted as a regex in Java too (patterns are plain identifiers in practice).
        return Regex.Replace(result, @"\$\{" + pattern + @"\}", (value ?? "(null)").Replace("$", "$$"));
    }

    /// <summary>Converts a Java regex replacement string ($n group refs, \ escapes) to .NET syntax.</summary>
    private static string JavaReplacementToDotNet(string javaReplacement)
    {
        var sb = new System.Text.StringBuilder();
        for (int i = 0; i < javaReplacement.Length; i++)
        {
            char c = javaReplacement[i];
            if (c == '\\' && i + 1 < javaReplacement.Length)
            {
                char n = javaReplacement[++i];
                sb.Append(n == '$' ? "$$" : n.ToString());
            }
            else sb.Append(c);
        }
        return sb.ToString();
    }

    /// <summary>Get all keys of the fallback translation starting with the prefix (empty if the fallback hasn't been loaded).</summary>
    public string[] GetAllNamesWithPrefix(string prefix)
    {
        if (fallbackTranslation == null) return [];
        var toReturn = new List<string>();
        foreach (string key in fallbackTranslation.KeyIterator())
        {
            if (key.StartsWith(prefix, StringComparison.Ordinal)) toReturn.Add(key);
        }
        return toReturn.ToArray();
    }
}

/// <summary>Converted from freenet.l10n.L10nParseException.</summary>
internal class L10nParseException : Exception
{
    public L10nParseException(string message) : base(message) { }
    public L10nParseException(string message, Exception cause) : base(message, cause) { }
}

/// <summary>Converted from freenet.l10n.NodeL10n: the node's global BaseL10n instance.</summary>
public partial class NodeL10n
{
    private static BaseL10n b;

    /// <summary>Initialize the l10n context with the default language and the working directory for overrides.</summary>
    public NodeL10n() : this(BaseL10n.LANGUAGE.GetDefault(), ".") { }

    /// <summary>Initialize the l10n context.</summary>
    /// <param name="lang">Language to use.</param>
    /// <param name="overrideDir">Directory where the override file is stored.</param>
    public NodeL10n(BaseL10n.LANGUAGE lang, string overrideDir)
    {
        b = new BaseL10n("freenet/l10n/", "freenet.l10n.${lang}.properties",
            overrideDir + Path.DirectorySeparatorChar + "freenet.l10n.${lang}.override.properties", lang);
    }

    /// <summary>Get the BaseL10n used by the node, creating a default one if needed.</summary>
    public static BaseL10n GetBase()
    {
        if (b == null) _ = new NodeL10n();
        return b;
    }

    internal static void SetBase(BaseL10n baseL10n) => b = baseL10n;
}
