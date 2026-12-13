using System.Collections.ObjectModel;
using System.Text;
using System.Text.RegularExpressions;
using Freenet.Compat;
using Freenet.Node;
using Freenet.Support.IO;

namespace Freenet.Support;

/// <summary>
/// A set of name/value pairs, all Strings, organised hierarchically by '.'-separated keys.
/// Can be read from and written to text in the "name=value\n...End\n" format used by FCP,
/// node references and many Freenet files. Converted from freenet.support.SimpleFieldSet.
/// <para>
/// Wire and file formats are identical to the Java node. <see cref="ToOrderedString"/> uses
/// ordinal (UTF-16 code unit) ordering exactly like Java's String.compareTo, which matters
/// because node references are signed over that form.
/// </para>
/// </summary>
public partial class SimpleFieldSet
{
    private readonly Dictionary<string, string> values;
    private Dictionary<string, SimpleFieldSet> subsets;
    private string endMarker;
    private readonly bool shortLived;
    private readonly bool alwaysUseBase64;
    protected string[] header;

    public const char MULTI_LEVEL_CHAR = '.';
    public const char MULTI_VALUE_CHAR = ';';
    public const char KEYVALUE_SEPARATOR_CHAR = '=';
    private static readonly string[] EMPTY_STRING_ARRAY = [];

    // Java's \s: [ \t\n\x0B\f\r]
    private static readonly Regex JavaWhitespace = new("[ \t\n\u000B\f\r]", RegexOptions.CultureInvariant);

    /// <summary>Create a SimpleFieldSet.</summary>
    /// <param name="shortLived">If false, strings will be interned to save memory.</param>
    public SimpleFieldSet(bool shortLived) : this(shortLived, false) { }

    /// <param name="alwaysUseBase64">If true, values containing special characters are written base64-encoded ("key==base64").</param>
    public SimpleFieldSet(bool shortLived, bool alwaysUseBase64)
    {
        values = new Dictionary<string, string>();
        subsets = null;
        this.shortLived = shortLived;
        this.alwaysUseBase64 = alwaysUseBase64;
    }

    /// <summary>Construct a SimpleFieldSet from reading a TextReader.</summary>
    /// <param name="allowMultiple">If true, multiple lines with the same field name will be combined with ';'.</param>
    public SimpleFieldSet(TextReader br, bool allowMultiple, bool shortLived) : this(br, allowMultiple, shortLived, false, false) { }

    public SimpleFieldSet(TextReader br, bool allowMultiple, bool shortLived, bool allowBase64, bool alwaysBase64)
        : this(shortLived, alwaysBase64)
    {
        Read(Readers.FromBufferedReader(br), allowMultiple, allowBase64);
    }

    /// <summary>Copy constructor (shallow copy of subsets, as in Java).</summary>
    public SimpleFieldSet(SimpleFieldSet sfs)
    {
        values = new Dictionary<string, string>(sfs.values);
        if (sfs.subsets != null) subsets = new Dictionary<string, SimpleFieldSet>(sfs.subsets);
        shortLived = false; // it's been copied!
        header = sfs.header;
        endMarker = sfs.endMarker;
        alwaysUseBase64 = sfs.alwaysUseBase64;
    }

    public SimpleFieldSet(ILineReader lis, int maxLineLength, int lineBufferSize, bool utf8OrIso88591, bool allowMultiple, bool shortLived)
        : this(lis, maxLineLength, lineBufferSize, utf8OrIso88591, allowMultiple, shortLived, false) { }

    public SimpleFieldSet(ILineReader lis, int maxLineLength, int lineBufferSize, bool utf8OrIso88591, bool allowMultiple, bool shortLived, bool allowBase64)
        : this(shortLived)
    {
        Read(lis, maxLineLength, lineBufferSize, utf8OrIso88591, allowMultiple, allowBase64);
    }

    /// <summary>Construct from a string.</summary>
    /// <exception cref="IOException">If the string is too short or invalid.</exception>
    public SimpleFieldSet(string content, bool allowMultiple, bool shortLived, bool allowBase64) : this(shortLived)
    {
        Read(Readers.FromBufferedReader(new StringReader(content)), allowMultiple, allowBase64);
    }

    /// <summary>Construct from a string[] of lines.</summary>
    public SimpleFieldSet(string[] content, bool allowMultiple, bool shortLived, bool allowBase64) : this(shortLived)
    {
        Read(Readers.FromStringArray(content), allowMultiple, allowBase64);
    }

    private void Read(ILineReader lr, bool allowMultiple, bool allowBase64) =>
        Read(lr, int.MaxValue, 0x100, true, allowMultiple, allowBase64);

    /// <summary>Read from disk. Format: blah=blah, blah=blah, End.</summary>
    private void Read(ILineReader br, int maxLength, int bufferSize, bool utfOrIso88591, bool allowMultiple, bool allowBase64)
    {
        bool firstLine = true;
        bool headerSection = true;
        var headers = new List<string>();

        while (true)
        {
            string line = br.ReadLine(maxLength, bufferSize, utfOrIso88591);
            if (line == null)
            {
                if (firstLine) throw new EOFException();
                Logger.Error(this, "No end marker");
                break;
            }
            if (line.Length == 0) continue; // ignore
            firstLine = false;

            char first = line[0];
            if (first == '#')
            {
                if (headerSection) headers.Add(line.Substring(1).JavaTrim());
            }
            else
            {
                if (headerSection)
                {
                    if (headers.Count > 0) header = headers.ToArray();
                    headerSection = false;
                }

                int index = line.IndexOf(KEYVALUE_SEPARATOR_CHAR);
                if (index >= 0)
                {
                    // Mapping
                    string before = line.Substring(0, index).JavaTrim();
                    string after = line.Substring(index + 1);
                    if (after.Length != 0 && after[0] == '=' && allowBase64)
                    {
                        try
                        {
                            after = after.Substring(1);
                            after = JavaWhitespace.Replace(after, "");
                            after = Base64.DecodeUTF8(after);
                        }
                        catch (IllegalBase64Exception)
                        {
                            throw new IOException("Unable to decode UTF8, = should not be allowed as first character of a value");
                        }
                    }
                    if (!shortLived) after = string.Intern(after);
                    Put(before, after, allowMultiple, false, true);
                }
                else
                {
                    endMarker = line;
                    break;
                }
            }
        }
    }

    public string Get(string key)
    {
        lock (this)
        {
            int idx = key.IndexOf(MULTI_LEVEL_CHAR);
            if (idx == -1) return values.TryGetValue(key, out var v) ? v : null;
            if (idx == 0) return Subset("") == null ? null : Subset("").Get(key.Substring(1));
            if (subsets == null) return null;
            string before = key.Substring(0, idx);
            string after = key.Substring(idx + 1);
            if (!subsets.TryGetValue(before, out var fs) || fs == null) return null;
            return fs.Get(after);
        }
    }

    public string[] GetAll(string key)
    {
        string k = Get(key);
        if (k == null) return null;
        return Split(k);
    }

    public string[] GetAllEncoded(string key)
    {
        string k = Get(key);
        if (k == null) return null;
        string[] ret = Split(k);
        for (int i = 0; i < ret.Length; i++) ret[i] = Base64.DecodeUTF8(ret[i]);
        return ret;
    }

    /// <summary>Splits a multi-value string on ';', preserving leading/trailing empty values.</summary>
    public static string[] Split(string @string)
    {
        if (@string == null) return EMPTY_STRING_ARRAY;
        // Java's String.split() discards trailing empty values, so count them ourselves.
        int emptyAtStart = 0;
        for (; emptyAtStart < @string.Length && @string[emptyAtStart] == MULTI_VALUE_CHAR; emptyAtStart++) { }
        if (emptyAtStart == @string.Length)
        {
            var ret = new string[@string.Length];
            for (int i = 0; i < ret.Length; i++) ret[i] = "";
            return ret;
        }
        int emptyAtEnd = 0;
        for (int i = @string.Length - 1; i >= 0 && @string[i] == MULTI_VALUE_CHAR; i--) emptyAtEnd++;
        @string = @string.Substring(emptyAtStart, @string.Length - emptyAtEnd - emptyAtStart);
        string[] split = @string.JavaSplit(MULTI_VALUE_CHAR);
        if (emptyAtStart != 0 || emptyAtEnd != 0)
        {
            var ret = new string[emptyAtStart + split.Length + emptyAtEnd];
            Array.Copy(split, 0, ret, emptyAtStart, split.Length);
            split = ret;
            for (int i = 0; i < split.Length; i++) split[i] ??= "";
        }
        return split;
    }

    private static string Unsplit(string[] strings)
    {
        if (strings.Length == 0) return "";
        var sb = new StringBuilder();
        foreach (string s in strings)
        {
            sb.Append(s);
            System.Diagnostics.Debug.Assert(s.IndexOf(MULTI_VALUE_CHAR) == -1);
            sb.Append(MULTI_VALUE_CHAR);
        }
        sb.Length--;
        return sb.ToString();
    }

    /// <summary>Put contents of a fieldset, overwriting old values.</summary>
    public void PutAllOverwrite(SimpleFieldSet fs)
    {
        foreach (var entry in fs.values) values[entry.Key] = entry.Value; // overwrite old
        if (fs.subsets == null) return;
        subsets ??= new Dictionary<string, SimpleFieldSet>();
        foreach (var entry in fs.subsets)
        {
            string key = entry.Key;
            SimpleFieldSet hisFS = entry.Value;
            if (subsets.TryGetValue(key, out var myFS) && myFS != null) myFS.PutAllOverwrite(hisFS);
            else subsets[key] = hisFS;
        }
    }

    /// <summary>Set a key to a value. If the value already exists, throw IllegalStateException (InvalidOperationException).</summary>
    public void PutSingle(string key, string value)
    {
        if (value == null) return;
        if (!shortLived) value = string.Intern(value);
        if (!Put(key, value, false, false, false))
            throw new InvalidOperationException("Value already exists: " + value + " but want to set " + key + " to " + value);
    }

    /// <summary>Aggregating put: if the key already has a value, append ";value".</summary>
    public void PutAppend(string key, string value)
    {
        if (value == null) return;
        if (!shortLived) value = string.Intern(value);
        Put(key, value, true, false, false);
    }

    /// <summary>Put, overwriting if necessary.</summary>
    public void PutOverwrite(string key, string value)
    {
        if (value == null) return;
        if (!shortLived) value = string.Intern(value);
        Put(key, value, false, true, false);
    }

    private bool Put(string key, string value, bool allowMultiple, bool overwrite, bool fromRead)
    {
        lock (this)
        {
            if (value == null) return true; // valid no-op
            if (!alwaysUseBase64 && value.IndexOf('\n') != -1)
                throw new ArgumentException("A simplefieldSet can't accept newlines !");
            if (allowMultiple && !fromRead && value.IndexOf(MULTI_VALUE_CHAR) != -1)
            {
                throw new ArgumentException("Appending a string to a SimpleFieldSet value should not contain the multi-value char \"" +
                                            MULTI_VALUE_CHAR + "\" but it does: \"" + value + "\" for \"" + key + "\"",
                    new Exception("error"));
            }
            int idx;
            if ((idx = key.IndexOf(MULTI_LEVEL_CHAR)) == -1)
            {
                if (!shortLived) key = string.Intern(key);
                if (overwrite)
                {
                    values[key] = value;
                }
                else
                {
                    if (!values.TryGetValue(key, out var existing) || existing == null)
                    {
                        values[key] = value;
                    }
                    else
                    {
                        if (!allowMultiple) return false;
                        values[key] = existing + MULTI_VALUE_CHAR + value;
                    }
                }
            }
            else
            {
                string before = key.Substring(0, idx);
                string after = key.Substring(idx + 1);
                subsets ??= new Dictionary<string, SimpleFieldSet>();
                if (!subsets.TryGetValue(before, out var fs) || fs == null)
                {
                    fs = new SimpleFieldSet(shortLived, alwaysUseBase64);
                    if (!shortLived) before = string.Intern(before);
                    subsets[before] = fs;
                }
                fs.Put(after, value, allowMultiple, overwrite, fromRead);
            }
            return true;
        }
    }

    public void Put(string key, int value) => PutSingle(key, value.ToString(System.Globalization.CultureInfo.InvariantCulture));

    public void Put(string key, long value) => PutSingle(key, value.ToString(System.Globalization.CultureInfo.InvariantCulture));

    public void Put(string key, short value) => PutSingle(key, value.ToString(System.Globalization.CultureInfo.InvariantCulture));

    public void Put(string key, char c) => PutSingle(key, c.ToString());

    public void Put(string key, bool b)
    {
        // Don't use putSingle, avoid intern(): Boolean.toString() already returns literals.
        Put(key, b ? "true" : "false", false, false, false);
    }

    public void Put(string key, double windowSize) => PutSingle(key, Java.DoubleToString(windowSize));

    /// <summary>Put a byte array, Base64 (Freenet alphabet) encoded.</summary>
    public void Put(string key, byte[] bytes) => PutSingle(key, Base64.Encode(bytes));

    /// <summary>Write the contents of the SimpleFieldSet to a TextWriter (unordered, like Java's HashMap order).</summary>
    public void WriteTo(TextWriter w) => WriteTo(w, "", false, false);

    internal void WriteTo(TextWriter w, string prefix, bool noEndMarker, bool useBase64)
    {
        lock (this)
        {
            WriteHeader(w);
            foreach (var entry in values) WriteValue(w, entry.Key, entry.Value, prefix, useBase64);
            if (subsets != null)
            {
                foreach (var entry in subsets)
                {
                    SimpleFieldSet subset = entry.Value ?? throw new NullReferenceException();
                    subset.WriteTo(w, prefix + entry.Key + MULTI_LEVEL_CHAR, true, useBase64);
                }
            }
            if (!noEndMarker)
            {
                if (endMarker == null) w.Write("End\n");
                else
                {
                    w.Write(endMarker);
                    w.Write('\n');
                }
            }
        }
    }

    private void WriteValue(TextWriter w, string key, string value, string prefix, bool useBase64)
    {
        w.Write(prefix);
        w.Write(key);
        w.Write(KEYVALUE_SEPARATOR_CHAR);
        if ((useBase64 || alwaysUseBase64) && ShouldBase64(value))
        {
            w.Write(KEYVALUE_SEPARATOR_CHAR);
            w.Write(Base64.EncodeUTF8(value));
        }
        else
        {
            w.Write(value);
        }
        w.Write('\n');
    }

    private static bool ShouldBase64(string value)
    {
        foreach (char c in value)
        {
            if (c == KEYVALUE_SEPARATOR_CHAR) return true;
            if (c == MULTI_LEVEL_CHAR) return true;
            if (c == MULTI_VALUE_CHAR) return true;
            if (Java.IsISOControl(c)) return true;
            if (Java.IsWhitespace(c)) return true;
        }
        return false;
    }

    /// <summary>Write in sorted (ordinal) key order; used for signatures.</summary>
    public void WriteToOrdered(TextWriter w) => WriteToOrdered(w, "", false, false);

    private void WriteToOrdered(TextWriter w, string prefix, bool noEndMarker, bool allowOptionalBase64)
    {
        lock (this)
        {
            WriteHeader(w);
            string[] keys = values.Keys.ToArray();
            Array.Sort(keys, StringComparer.Ordinal);
            foreach (string k in keys) WriteValue(w, k, Get(k), prefix, allowOptionalBase64);
            if (subsets != null)
            {
                string[] orderedPrefixes = subsets.Keys.ToArray();
                Array.Sort(orderedPrefixes, StringComparer.Ordinal);
                foreach (string p in orderedPrefixes)
                {
                    SimpleFieldSet subset = Subset(p) ?? throw new NullReferenceException();
                    subset.WriteToOrdered(w, prefix + p + MULTI_LEVEL_CHAR, true, allowOptionalBase64);
                }
            }
            if (!noEndMarker)
            {
                if (endMarker == null) w.Write("End\n");
                else w.Write(endMarker + '\n');
            }
        }
    }

    private void WriteHeader(TextWriter w)
    {
        if (header != null)
        {
            foreach (string line in header) w.Write("# " + line + "\n");
        }
    }

    public override string ToString()
    {
        var sw = new StringWriter();
        try
        {
            WriteTo(sw);
        }
        catch (IOException e)
        {
            Logger.Error(this, "WTF?!: " + e + " in toString()!", e);
        }
        return sw.ToString();
    }

    public string ToOrderedString()
    {
        var sw = new StringWriter();
        try
        {
            WriteToOrdered(sw);
        }
        catch (IOException e)
        {
            Logger.Error(this, "WTF?!: " + e + " in toString()!", e);
        }
        return sw.ToString();
    }

    public string ToOrderedStringWithBase64()
    {
        var sw = new StringWriter();
        try
        {
            WriteToOrdered(sw, "", false, true);
        }
        catch (IOException e)
        {
            Logger.Error(this, "WTF?!: " + e + " in toString()!", e);
        }
        return sw.ToString();
    }

    public string GetEndMarker() => endMarker;

    public void SetEndMarker(string s) => endMarker = s;

    public SimpleFieldSet Subset(string key)
    {
        lock (this)
        {
            if (subsets == null) return null;
            int idx = key.IndexOf(MULTI_LEVEL_CHAR);
            if (idx == -1) return subsets.TryGetValue(key, out var s) ? s : null;
            string before = key.Substring(0, idx);
            string after = key.Substring(idx + 1);
            if (!subsets.TryGetValue(before, out var fs) || fs == null) return null;
            return fs.Subset(after);
        }
    }

    /// <summary>Like Subset(), only throws instead of returning null.</summary>
    public SimpleFieldSet GetSubset(string key)
    {
        lock (this)
        {
            return Subset(key) ?? throw new FSParseException("No such subset " + key);
        }
    }

    public IJavaIterator<string> KeyIterator() => new KeyIteratorImpl(this, "");

    public KeyIteratorImpl KeyIterator(string prefix) => new(this, prefix);

    public IJavaIterator<string> ToplevelKeyIterator()
    {
        lock (this) return new JavaIterator<string>(values.Keys.ToList());
    }

    /// <summary>Iterates over all keys (including those in subsets) with full dotted names.</summary>
    public sealed class KeyIteratorImpl : IJavaIterator<string>
    {
        private readonly SimpleFieldSet owner;
        private readonly JavaIterator<string> valuesIterator;
        private readonly JavaIterator<string> subsetIterator;
        private KeyIteratorImpl subIterator;
        private readonly string prefix;

        /// <param name="prefix">String to prefix all keys with.</param>
        public KeyIteratorImpl(SimpleFieldSet owner, string prefix)
        {
            this.owner = owner;
            lock (owner)
            {
                valuesIterator = new JavaIterator<string>(owner.values.Keys.ToList());
                subsetIterator = owner.subsets != null ? new JavaIterator<string>(owner.subsets.Keys.ToList()) : null;
                while (true)
                {
                    if (valuesIterator.HasNext()) break;
                    if (subsetIterator == null || !subsetIterator.HasNext()) break;
                    string name = subsetIterator.Next();
                    if (name == null) continue;
                    if (!owner.subsets.TryGetValue(name, out var fs) || fs == null) continue;
                    string newPrefix = prefix + name + MULTI_LEVEL_CHAR;
                    subIterator = fs.KeyIterator(newPrefix);
                    if (subIterator.HasNext()) break;
                    subIterator = null;
                }
                this.prefix = prefix;
            }
        }

        public bool HasNext()
        {
            lock (owner)
            {
                while (true)
                {
                    if (valuesIterator.HasNext()) return true;
                    if (subIterator != null && subIterator.HasNext()) return true;
                    if (subIterator != null) subIterator = null;
                    if (subsetIterator != null && subsetIterator.HasNext())
                    {
                        string key = subsetIterator.Next();
                        SimpleFieldSet fs = owner.subsets[key];
                        string newPrefix = prefix + key + MULTI_LEVEL_CHAR;
                        subIterator = fs.KeyIterator(newPrefix);
                    }
                    else return false;
                }
            }
        }

        public string Next() => NextKey();

        public string NextKey()
        {
            lock (owner)
            {
                string ret = null;
                if (valuesIterator.HasNext()) return prefix + valuesIterator.Next();
                // Iterate subsets.
                while (true)
                {
                    if (subIterator != null && subIterator.HasNext())
                    {
                        // If we have a retval, and we have a next value, return
                        if (ret != null) return ret;
                        ret = subIterator.Next();
                        if (subIterator.HasNext())
                            // If we have a retval, and we have a next value, return
                            if (ret != null) return ret;
                    }
                    // Otherwise, we need to get a new subIterator (or hasNext() will return false)
                    subIterator = null;
                    if (subsetIterator != null && subsetIterator.HasNext())
                    {
                        string key = subsetIterator.Next();
                        SimpleFieldSet fs = owner.subsets[key];
                        string newPrefix = prefix + key + MULTI_LEVEL_CHAR;
                        subIterator = fs.KeyIterator(newPrefix);
                    }
                    else
                    {
                        // No more subIterators
                        if (ret == null) throw new InvalidOperationException("NoSuchElementException");
                        return ret;
                    }
                }
            }
        }

        public IEnumerator<string> GetEnumerator()
        {
            while (HasNext()) yield return Next();
        }

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    /// <returns>An unmodifiable view of the key-value pairs directly in this set (not in subsets).</returns>
    public IReadOnlyDictionary<string, string> DirectKeyValues() => new ReadOnlyDictionary<string, string>(values);

    /// <returns>An unmodifiable view of the keys directly in this set.</returns>
    public IReadOnlyCollection<string> DirectKeys() => new ReadOnlyCollection<string>(values.Keys.ToList());

    /// <returns>An unmodifiable view of the direct subsets.</returns>
    public IReadOnlyDictionary<string, SimpleFieldSet> DirectSubsets() =>
        subsets == null ? new Dictionary<string, SimpleFieldSet>() : new ReadOnlyDictionary<string, SimpleFieldSet>(subsets);

    /// <summary>Tolerant put(): does nothing if fs is null or empty.</summary>
    public void Tput(string key, SimpleFieldSet fs)
    {
        if (fs == null || fs.IsEmpty()) return;
        Put(key, fs);
    }

    /// <summary>Put a subset. Throws if it already exists or is empty.</summary>
    public void Put(string key, SimpleFieldSet fs)
    {
        if (fs == null) return; // legal no-op, because used everywhere
        if (fs.IsEmpty()) // can't just no-op, because caller might add the FS then populate it...
            throw new ArgumentException("Empty");
        subsets ??= new Dictionary<string, SimpleFieldSet>();
        if (subsets.ContainsKey(key)) throw new ArgumentException("Already contains " + key + " but trying to add a SimpleFieldSet!");
        if (!shortLived) key = string.Intern(key);
        subsets[key] = fs;
    }

    public void RemoveValue(string key)
    {
        lock (this)
        {
            int idx;
            if ((idx = key.IndexOf(MULTI_LEVEL_CHAR)) == -1)
            {
                values.Remove(key);
            }
            else
            {
                if (subsets == null) return;
                string before = key.Substring(0, idx);
                string after = key.Substring(idx + 1);
                if (!subsets.TryGetValue(before, out var fs) || fs == null) return;
                fs.RemoveValue(after);
                if (fs.IsEmpty())
                {
                    subsets.Remove(before);
                    if (subsets.Count == 0) subsets = null;
                }
            }
        }
    }

    /// <summary>Remove a subset (and everything below it).</summary>
    public void RemoveSubset(string key)
    {
        lock (this)
        {
            if (subsets == null) return;
            int idx;
            if ((idx = key.IndexOf(MULTI_LEVEL_CHAR)) == -1)
            {
                subsets.Remove(key);
            }
            else
            {
                string before = key.Substring(0, idx);
                string after = key.Substring(idx + 1);
                if (!subsets.TryGetValue(before, out var fs) || fs == null) return;
                fs.RemoveSubset(after);
                if (fs.IsEmpty())
                {
                    subsets.Remove(before);
                    if (subsets.Count == 0) subsets = null;
                }
            }
        }
    }

    /// <summary>Is this SimpleFieldSet empty?</summary>
    public bool IsEmpty()
    {
        lock (this) return values.Count == 0 && (subsets == null || subsets.Count == 0);
    }

    public IJavaIterator<string> DirectSubsetNameIterator() =>
        subsets == null ? null : new JavaIterator<string>(subsets.Keys.ToList());

    public string[] NamesOfDirectSubsets() => subsets == null ? EMPTY_STRING_ARRAY : subsets.Keys.ToArray();

    public static SimpleFieldSet ReadFrom(Stream @is, bool allowMultiple, bool shortLived) =>
        ReadFrom(@is, allowMultiple, shortLived, false, false);

    public static SimpleFieldSet ReadFrom(Stream @is, bool allowMultiple, bool shortLived, bool allowBase64, bool alwaysBase64)
    {
        // Like Java (InputStreamReader with UTF-8 then closing), the stream is consumed and closed.
        using var br = new StreamReader(@is, Java.Utf8, detectEncodingFromByteOrderMarks: false, bufferSize: 4096, leaveOpen: false);
        return new SimpleFieldSet(br, allowMultiple, shortLived, allowBase64, alwaysBase64);
    }

    /// <summary>Read from a file path (Java's File maps to a path string).</summary>
    public static SimpleFieldSet ReadFrom(string filePath, bool allowMultiple, bool shortLived)
    {
        using var fis = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        return ReadFrom(fis, allowMultiple, shortLived);
    }

    public void WriteTo(Stream os) => WriteTo(os, 4096);

    public void WriteToBigBuffer(Stream os) => WriteTo(os, 65536);

    /// <summary>Write the contents of the SimpleFieldSet to a stream as UTF-8. The stream is flushed but not closed.</summary>
    public void WriteTo(Stream os, int bufferSize)
    {
        using var bw = new StreamWriter(os, Java.Utf8, bufferSize, leaveOpen: true) { NewLine = "\n" };
        WriteTo(bw);
        bw.Flush();
    }

    public int GetInt(string key, int def)
    {
        string s = Get(key);
        if (s == null) return def;
        try { return Java.ParseInt(s); }
        catch (FormatException) { return def; }
    }

    public int GetInt(string key)
    {
        string s = Get(key) ?? throw new FSParseException("No key " + key);
        try { return Java.ParseInt(s); }
        catch (FormatException) { throw new FSParseException("Cannot parse " + s + " for integer " + key); }
    }

    public double GetDouble(string key, double def)
    {
        string s = Get(key);
        if (s == null) return def;
        try { return Java.ParseDouble(s); }
        catch (FormatException) { return def; }
    }

    public double GetDouble(string key)
    {
        string s = Get(key) ?? throw new FSParseException("No key " + key);
        try { return Java.ParseDouble(s); }
        catch (FormatException) { throw new FSParseException("Cannot parse " + s + " for integer " + key); }
    }

    public long GetLong(string key, long def)
    {
        string s = Get(key);
        if (s == null) return def;
        try { return Java.ParseLong(s); }
        catch (FormatException) { return def; }
    }

    public long GetLong(string key)
    {
        string s = Get(key) ?? throw new FSParseException("No key " + key);
        try { return Java.ParseLong(s); }
        catch (FormatException) { throw new FSParseException("Cannot parse " + s + " for long " + key); }
    }

    public short GetShort(string key)
    {
        string s = Get(key) ?? throw new FSParseException("No key " + key);
        try { return Java.ParseShort(s); }
        catch (FormatException) { throw new FSParseException("Cannot parse " + s + " for short " + key); }
    }

    public short GetShort(string key, short def)
    {
        string s = Get(key);
        if (s == null) return def;
        try { return Java.ParseShort(s); }
        catch (FormatException) { return def; }
    }

    /// <summary>Java's byte is signed; this returns sbyte for the same range (-128..127).</summary>
    public sbyte GetByte(string key)
    {
        string s = Get(key) ?? throw new FSParseException("No key " + key);
        try
        {
            long l = Java.ParseLong(s);
            if (l < sbyte.MinValue || l > sbyte.MaxValue) throw new FormatException();
            return (sbyte)l;
        }
        catch (FormatException)
        {
            throw new FSParseException("Cannot parse \"" + s + "\" as a byte.");
        }
    }

    public sbyte GetByte(string key, sbyte def)
    {
        try { return GetByte(key); }
        catch (FSParseException) { return def; }
    }

    public byte[] GetByteArray(string key)
    {
        string s = Get(key) ?? throw new FSParseException("No key " + key);
        try { return Base64.Decode(s); }
        catch (IllegalBase64Exception) { throw new FSParseException("Cannot parse value \"" + s + "\" as a byte[]"); }
    }

    public char GetChar(string key)
    {
        string s = Get(key) ?? throw new FSParseException("No key " + key);
        if (s.Length == 1) return s[0];
        throw new FSParseException("Cannot parse " + s + " for char " + key);
    }

    public char GetChar(string key, char def)
    {
        string s = Get(key);
        if (s == null) return def;
        return s.Length == 1 ? s[0] : def;
    }

    public bool GetBoolean(string key, bool def) => Fields.StringToBool(Get(key), def);

    public bool GetBoolean(string key)
    {
        try { return Fields.StringToBool(Get(key)); }
        catch (FormatException e) { throw new FSParseException(e); }
    }

    public void Put(string key, int[] value)
    {
        RemoveValue(key);
        foreach (int v in value) PutAppend(key, v.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    public void Put(string key, double[] value)
    {
        RemoveValue(key);
        foreach (double v in value) PutAppend(key, Java.DoubleToString(v));
    }

    public void Put(string key, float[] value)
    {
        RemoveValue(key);
        foreach (float v in value) PutAppend(key, Java.FloatToString(v));
    }

    public void Put(string key, short[] value)
    {
        RemoveValue(key);
        foreach (short v in value) PutAppend(key, v.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    public void Put(string key, long[] value)
    {
        RemoveValue(key);
        foreach (long v in value) PutAppend(key, v.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    public void Put(string key, bool[] value)
    {
        RemoveValue(key);
        foreach (bool v in value) PutAppend(key, v ? "true" : "false");
    }

    public int[] GetIntArray(string key)
    {
        string[] strings = GetAll(key);
        if (strings == null) return null;
        var ret = new int[strings.Length];
        for (int i = 0; i < strings.Length; i++)
        {
            try { ret[i] = Java.ParseInt(strings[i]); }
            catch (FormatException e)
            {
                Logger.Error(this, "Cannot parse " + strings[i] + " : " + e, e);
                return null;
            }
        }
        return ret;
    }

    public short[] GetShortArray(string key)
    {
        string[] strings = GetAll(key);
        if (strings == null) return null;
        var ret = new short[strings.Length];
        for (int i = 0; i < strings.Length; i++)
        {
            try { ret[i] = Java.ParseShort(strings[i]); }
            catch (FormatException e)
            {
                Logger.Error(this, "Cannot parse " + strings[i] + " : " + e, e);
                return null;
            }
        }
        return ret;
    }

    public long[] GetLongArray(string key)
    {
        string[] strings = GetAll(key);
        if (strings == null) return null;
        var ret = new long[strings.Length];
        for (int i = 0; i < strings.Length; i++)
        {
            try { ret[i] = Java.ParseLong(strings[i]); }
            catch (FormatException e)
            {
                Logger.Error(this, "Cannot parse " + strings[i] + " : " + e, e);
                return null;
            }
        }
        return ret;
    }

    public double[] GetDoubleArray(string key)
    {
        string[] strings = GetAll(key);
        if (strings == null) return null;
        var ret = new double[strings.Length];
        for (int i = 0; i < strings.Length; i++)
        {
            try { ret[i] = Java.ParseDouble(strings[i]); }
            catch (FormatException e)
            {
                Logger.Error(this, "Cannot parse " + strings[i] + " : " + e, e);
                return null;
            }
        }
        return ret;
    }

    public float[] GetFloatArray(string key)
    {
        string[] strings = GetAll(key);
        if (strings == null) return null;
        var ret = new float[strings.Length];
        for (int i = 0; i < strings.Length; i++)
        {
            try { ret[i] = Java.ParseFloat(strings[i]); }
            catch (FormatException e)
            {
                Logger.Error(this, "Cannot parse " + strings[i] + " : " + e, e);
                return null;
            }
        }
        return ret;
    }

    public bool[] GetBooleanArray(string key)
    {
        string[] strings = GetAll(key);
        if (strings == null) return null;
        var ret = new bool[strings.Length];
        // Boolean.parseBoolean never throws: anything but "true" (any case) is false.
        for (int i = 0; i < strings.Length; i++) ret[i] = Java.ParseBooleanLenient(strings[i]);
        return ret;
    }

    public void PutOverwrite(string key, string[] strings) => PutOverwrite(key, Unsplit(strings));

    /// <summary>Put several strings, each Base64 (UTF-8) encoded, joined by ';'.</summary>
    public void PutEncoded(string key, string[] strings)
    {
        var copy = (string[])strings.Clone();
        for (int i = 0; i < copy.Length; i++) copy[i] = Base64.EncodeUTF8(strings[i]);
        PutSingle(key, Unsplit(copy));
    }

    public string GetString(string key) => Get(key) ?? throw new FSParseException("No such element " + key);

    public void SetHeader(params string[] headers) => header = headers;

    public string[] GetHeader() => header;

    public void Put(string key, string[] values) => PutSingle(key, Unsplit(values));
}
