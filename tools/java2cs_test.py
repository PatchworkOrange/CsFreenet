#!/usr/bin/env python3
"""
First-pass translator from JUnit 4 test classes (Freenet's test/ tree) to xUnit C#.

It handles the mechanical parts (namespaces, attributes, primitive types, camelCase ->
PascalCase calls, common java.lang idioms). The output always needs a manual review pass:
it is a starting point, not a finished conversion. Assertions keep their JUnit names via
`using static Freenet.Tests.JUnit;` so expected/actual order and messages stay identical.

Usage: java2cs_test.py <Input.java> <Output.cs>
"""
import re
import sys

# Calls that must not be PascalCased mechanically (handled specially below).
SPECIAL_CALLS = {"length", "charAt", "substring", "getClass"}

JAVA_TO_CS_TYPES = [
    (r"\bString\.ValueOf\(", "Convert.ToString("),
    (r"\bDouble\.ToString\(", "Java.DoubleToString("),
    (r"\bShort\.ToString\(", "Convert.ToString("),
    (r"\bDouble\.Compare\(", "JavaDouble.Compare("),
    (r"\bBigInteger\.ZERO\b", "BigInteger.Zero"),
    (r"\bBigInteger\.ONE\b", "BigInteger.One"),
    (r"\bnew BigInteger\((\"[^\"]*\")\)", r"BigInteger.Parse(\1)"),
    (r"\bnew BufferedReader\(", "("),
    (r"\bBufferedReader\b", "TextReader"),
    (r"\bString\b", "string"),
    (r"\bboolean\b", "bool"),
    (r"\bInteger\.MAX_VALUE\b", "int.MaxValue"),
    (r"\bInteger\.MIN_VALUE\b", "int.MinValue"),
    (r"\bLong\.MAX_VALUE\b", "long.MaxValue"),
    (r"\bLong\.MIN_VALUE\b", "long.MinValue"),
    (r"\bShort\.MAX_VALUE\b", "short.MaxValue"),
    (r"\bShort\.MIN_VALUE\b", "short.MinValue"),
    (r"\bDouble\.NaN\b", "double.NaN"),
    (r"\bObject\b", "object"),
    (r"\bfinal\s+", ""),
    (r"\bString\.valueOf\(", "Convert.ToString("),
    (r"\bSystem\.(?:a|A)rraycopy\(", "Array.Copy("),
    (r"\bSystem\.(?:c|C)urrentTimeMillis\(\)", "Freenet.Compat.Java.CurrentTimeMillis()"),
    (r"\bNumberFormatException\b", "FormatException"),
    (r"\bIllegalArgumentException\b", "ArgumentException"),
    (r"\bIllegalStateException\b", "InvalidOperationException"),
    (r"\bNullPointerException\b", "NullReferenceException"),
    (r"\bIndexOutOfBoundsException\b", "IndexOutOfRangeException"),
    (r"\bArrayIndexOutOfBoundsException\b", "IndexOutOfRangeException"),
    (r"\bThrowable\b", "Exception"),
    (r"\bInteger\.ParseInt\(", "Java.ParseInt("),
    (r"\bLong\.ParseLong\(", "Java.ParseLong("),
    (r"\bShort\.ParseShort\(", "Java.ParseShort("),
    (r"\bDouble\.ParseDouble\(", "Java.ParseDouble("),
    (r"\bInteger\.ToString\(", "Convert.ToString("),
    (r"\bLong\.ToString\(", "Convert.ToString("),
    (r"\bInteger\.ToHexString\(", "Java.IntToHexString("),
    (r"\bLong\.ToHexString\(", "Java.LongToHexString("),
    (r"\bInteger\b", "int"),
    (r"\bLong\b", "long"),
    (r"\bShort\b", "short"),
    (r"\bCharacter\b", "char"),
    (r"\bnew Random\(", "new JavaRandom("),
    (r"\bRandom\b", "JavaRandom"),
    (r"\bStringBuffer\b", "System.Text.StringBuilder"),
    (r"\.ToUpperCase\(\)", ".ToUpperInvariant()"),
    (r"\.ToLowerCase\(\)", ".ToLowerInvariant()"),
    (r"\.GetMessage\(\)", ".Message"),
    (r"\.Trim\(\)", ".JavaTrim()"),
    (r"\bArrays\.Equals\(", "JavaArrays.Equals("),
    (r"\bArrays\.ToString\(", "JavaArrays.ToString("),
    (r"\bArrays\.Fill\(", "Array.Fill("),
    (r"\bnew string\(([^,()]+),\s*StandardCharsets\.UTF_8\)", r"Java.Utf8.GetString(\1)"),
    (r'("(?:[^"\\]|\\.)*")\.GetBytes\((?:StandardCharsets\.UTF_8|"UTF-8")\)', r"Java.GetUtf8Bytes(\1)"),
    (r"([\w\]\)]+)\.GetBytes\(StandardCharsets\.UTF_8\)", r"Java.GetUtf8Bytes(\1)"),
    (r"([\w\]\)\"]+)\.GetBytes\(\"UTF-8\"\)", r"Java.GetUtf8Bytes(\1)"),
    (r"=\s*\{", "= new[] {"),
]


def pascal(name: str) -> str:
    return name[0].upper() + name[1:] if name else name


def replace_balanced(text, opener, new_open, new_close):
    """Replace opener...) with new_open...new_close, matching nested parentheses."""
    while True:
        i = text.find(opener)
        if i < 0:
            return text
        j = i + len(opener)
        depth = 1
        k = j
        while k < len(text) and depth:
            if text[k] == "(":
                depth += 1
            elif text[k] == ")":
                depth -= 1
            k += 1
        text = text[:i] + new_open + text[j:k - 1] + new_close + text[k:]


def fix_jagged(text):
    """T[][] x = new[] { {..},{..} } -> new T[][] { new T[] {..}, ... }"""
    out = []
    pos = 0
    for m in re.finditer(r"(\w+)\[\]\[\]\s+\w+\s*=\s*new\[\]\s*\{", text):
        if m.start() < pos:
            continue
        t = m.group(1)
        out.append(text[pos:m.start()])
        head = text[m.start():m.end()].replace("new[]", f"new {t}[][]", 1)
        out.append(head)
        i = m.end()
        depth = 1
        buf = []
        while i < len(text) and depth:
            c = text[i]
            if c == "{":
                depth += 1
                if depth == 2:
                    buf.append(f"new {t}[] ")
            elif c == "}":
                depth -= 1
            buf.append(c)
            i += 1
        out.append("".join(buf))
        pos = i
    out.append(text[pos:])
    return "".join(out)


def wrap_expected(text):
    """[Fact] /* expected: X */ void M() { body }  ->  body wrapped in JavaExceptions.Expect("X", ...)."""
    out = []
    pos = 0
    for m in re.finditer(r"\[Fact\] /\* expected: ([\w.]+) \*/\s*public void \w+\(\)\s*\{", text):
        if m.start() < pos:
            continue
        name = m.group(1).split(".")[-1]
        i = m.end()
        depth = 1
        while depth:
            if text[i] == "{":
                depth += 1
            elif text[i] == "}":
                depth -= 1
            i += 1
        body = text[m.end():i - 1]
        out.append(text[pos:m.end()])
        out.append('\n\t\tJavaExceptions.Expect("' + name + '", () => {' + body + '});\n\t}')
        pos = i
    out.append(text[pos:])
    return "".join(out)


def namespace_for(package: str) -> str:
    parts = []
    for p in package.split("."):
        if p == "math":
            parts.append("Mathematics")
        elif p == "io":
            parts.append("IO")
        elif p == "l10n":
            parts.append("L10n")
        else:
            parts.append(pascal(p))
    return ".".join(parts)


def translate(src: str) -> str:
    out = src
    pkg = re.search(r"^\s*package\s+([\w.]+)\s*;", out, re.M)
    ns = namespace_for(pkg.group(1)) + ".Tests" if pkg else "Freenet.Tests"
    out = re.sub(r"^\s*package\s+[\w.]+\s*;\s*\n", "", out, flags=re.M)
    out = re.sub(r"^\s*import\s+[^;]+;\s*\n", "", out, flags=re.M)

    # Attributes
    out = re.sub(r"@Test\s*\(\s*expected\s*=\s*([\w.]+)\.class\s*\)", r"[Fact] /* expected: \1 */", out)
    out = re.sub(r"@Test\b", "[Fact]", out)
    out = re.sub(r"@Override\s*", "", out)
    out = re.sub(r"@SuppressWarnings\([^)]*\)\s*", "", out)
    out = re.sub(r"@Deprecated\s*", "[Obsolete] ", out)

    # throws clauses on method declarations
    out = re.sub(r"\)\s*throws\s+[\w.,\s]+\{", ") {", out)

    # Method declarations: public void testFoo( -> public void TestFoo(
    def decl(m):
        return f"{m.group(1)}{pascal(m.group(2))}("
    declared = set(re.findall(r"^\s*(?:(?:public|private|protected|static|final|synchronized)\s+)+[\w<>\[\],.]+\s+([a-z]\w*)\s*\(", out, flags=re.M))
    out = re.sub(r"^(\s*(?:(?:public|private|protected|static|final|synchronized)\s+)+[\w<>\[\],.]+\s+)([a-z]\w*)\(", decl, out, flags=re.M)
    for name in sorted(declared, key=len, reverse=True):
        out = re.sub(r"(?<![\w.])" + name + r"\(", pascal(name) + "(", out)

    # Method calls: .fooBar( -> .FooBar(   (except special cases)
    def call(m):
        name = m.group(1)
        if name in SPECIAL_CALLS:
            return m.group(0)
        return "." + pascal(name) + "("
    out = re.sub(r"\.([a-z]\w*)\(", call, out)

    # java.lang idioms
    out = re.sub(r"\.length\(\)", ".Length", out)
    out = re.sub(r"\.length\b", ".Length", out)
    out = replace_balanced(out, ".charAt(", "[", "]")
    out = re.sub(r"\.Equals\(", ".Equals(", out)

    for pat, rep in JAVA_TO_CS_TYPES:
        out = re.sub(pat, rep, out)

    # Statements and idioms
    out = re.sub(r"System\.out\.Println\(", "Console.WriteLine(", out)
    out = re.sub(r"System\.err\.Println\(", "Console.Error.WriteLine(", out)
    out = re.sub(r"System\.out\.Print\(", "Console.Write(", out)
    out = re.sub(r"\bfor\s*\(\s*([\w<>\[\],.]+)\s+(\w+)\s*:\s*", r"foreach (\1 \2 in ", out)
    out = re.sub(r"\bNoSuchElementException\b", "InvalidOperationException", out)
    out = re.sub(r"\bIterator<", "IJavaIterator<", out)
    out = re.sub(r"\b([A-Z]\w*)\.class\b", r"typeof(\1)", out)
    out = re.sub(r"\)\s*->", ") =>", out)
    out = re.sub(r"\b(\w+)\s*->", r"\1 =>", out)
    out = re.sub(r"^(\s*)assert(?:\s+|(?=\())(.+?);\s*$", r"\1Assert.True(\2);", out, flags=re.M)
    out = re.sub(r"\bnew ByteArrayOutputStream\(\)", "new MemoryStream()", out)
    out = re.sub(r"\bByteArrayOutputStream\b", "MemoryStream", out)
    out = re.sub(r"\bnew ByteArrayInputStream\(", "new MemoryStream(", out)
    out = re.sub(r"\bByteArrayInputStream\b", "MemoryStream", out)
    out = re.sub(r"\.ToByteArray\(\)", ".ToArray()", out)
    out = re.sub(r"^\s*Security\.AddProvider\(new BouncyCastleProvider\(\)\);\s*\n", "", out, flags=re.M)
    out = re.sub(r"\bByte (\w+) = null;", r"object \1 = null; // Java: Byte = null, unboxed below", out)
    out = re.sub(r"\.IntValue\(\)", ".Value", out)
    out = re.sub(r"\bArrays\.CopyOfRange\(", "JavaArrays.CopyOfRange(", out)
    out = re.sub(r"\bArrays\.CopyOf\(", "JavaArrays.CopyOf(", out)
    out = re.sub(r"\bArrays\.HashCode\(", "JavaArrays.HashCode(", out)
    out = re.sub(r"assertThrows\(\s*typeof\((\w+)\)\s*,", r"assertThrows<\1>(", out)

    out = re.sub(r"\bnew string\(([^,()]+(?:\([^()]*\))?)\s*,\s*StandardCharsets\.UTF_8\)", r"Java.Utf8.GetString(\1)", out)
    out = re.sub(r"\bnew string\(([^,()]+\([^()]*\))\)", r"Java.Utf8.GetString(\1)", out)
    out = fix_jagged(out)
    out = re.sub(r"\b(\w+)\[\]\s+(\w+)\s*=\s*new\[\]\s*\{", r"\1[] \2 = new \1[] {", out)

    # (byte)0xNN literals may be out of range in C#
    out = re.sub(r"\(byte\)\s*(0x[0-9A-Fa-f]+|-?\d+)", r"unchecked((byte)(\1))", out)

    # static initialiser -> static constructor placeholder
    cls = re.search(r"public\s+class\s+(\w+)", out)
    cname = cls.group(1) if cls else "Test"
    out = re.sub(r"\n(\s*)static\s*\{", rf"\n\1static {cname}() {{", out)

    before = re.search(r"@Before\s*\n\s*public\s+void\s+(\w+)\s*\(", out)
    if before:
        out = re.sub(r"@Before\s*\n", "", out)
        out = re.sub(r"(public\s+class\s+\w+[^{]*\{)", rf"\1\n    public {cname}() {{ {before.group(1)}(); }}\n", out, count=1)

    out = wrap_expected(out)

    header = (
        "using System.Numerics;\n"
        "using System.Text;\n"
        "using Freenet.Compat;\n"
        "using Freenet.Node;\n"
        "using Freenet.Tests;\n"
        "using Freenet.Support;\n"
        "using Xunit;\n"
        "using static Freenet.Tests.JUnit;\n"
        "using static Freenet.Tests.Hamcrest;\n\n"
        f"namespace {ns};\n\n"
    )
    return header + out.strip() + "\n"


if __name__ == "__main__":
    with open(sys.argv[1], encoding="utf-8") as f:
        src = f.read()
    with open(sys.argv[2], "w", encoding="utf-8") as f:
        f.write(translate(src))
