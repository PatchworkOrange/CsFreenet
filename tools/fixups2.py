import re, sys, os
sys.path.insert(0, '/home/claude/tools')
from j2cs_post import match_brace
D = sys.argv[1]
def edit(name, fn):
    p = D + '/' + name
    s = open(p).read()
    open(p, 'w').write(fn(s))

def charzero(s):
    s = re.sub(r'\bchar (\w+)\s*=\s*0\s*([;,])', r'char \1 = (char)0\2', s)
    s = re.sub(r',\s*(\w+)\s*=\s*0;', lambda m: m.group(0), s)
    s = s.replace('char c = (char)0,prevc=0;', 'char c = (char)0,prevc=(char)0;')
    for v in ['quoting', 'prevc', 'stringchar', 'prevC', 'pprevC']:
        s = re.sub(r'(?m)^(\s*)' + v + r'\s*=\s*0;', r'\1' + v + ' = (char)0;', s)
    return s

def html(s):
    s = s.replace("protected override ParsedTag Sanitize(ParsedTag t, HTMLParseContext pc)", "internal override ParsedTag Sanitize(ParsedTag t, HTMLParseContext pc)")
    s = s.replace("\t\tpublic ParsedTag Sanitize(HTMLParseContext pc) {", "\t\tinternal ParsedTag Sanitize(HTMLParseContext pc) {")
    s = s.replace("\t\tpublic void Htmlwrite(TextWriter w,HTMLParseContext pc) {", "\t\tinternal void Htmlwrite(TextWriter w,HTMLParseContext pc) {")
    s = s.replace("\t\tpublic void Write(TextWriter w,HTMLParseContext pc) {", "\t\tinternal void Write(TextWriter w,HTMLParseContext pc) {")
    s = re.sub(r'\bprotected\b(?! internal)', 'protected internal', s)
    s = charzero(s)
    # HTMLParseContext is a Java inner class: give it its outer HTMLFilter
    i = s.index('internal class HTMLParseContext {')
    b = s.index('{', i); e = match_brace(s, b)
    body = s[b:e]
    body = body.replace('internal HTMLParseContext(TextReader r', 'internal readonly HTMLFilter outer;\n\t\tinternal HTMLParseContext(HTMLFilter outer, TextReader r', 1)
    body = re.sub(r'(\{\s*)(this\.r\s*=)', r'\1this.outer = outer;\n\t\t\t\2', body, count=1)
    for name in ['SaveText', 'ProcessTag', 'SaveComment']:
        body = re.sub(r'(?<![\w.])' + name + r'\(', 'outer.' + name + '(', body)
    s = s[:b] + body + s[e:]
    s = s.replace('new HTMLParseContext(', 'new HTMLParseContext(this, ')
    s = s.replace("h.RemoveIf(entry -> entry.GetValue() == null || entry.GetValue().JEquals(\"\") && pc.isXHTML);",
                  "foreach (string k in h.Where(entry => entry.Value == null || entry.Value.JEquals(\"\") && pc.isXHTML).Select(entry => entry.Key).ToList()) h.Remove(k);")
    return s
edit('HTMLFilter.cs', html)

def nolog(s):
    return re.sub(r'(?m)^\s*log(MINOR|DEBUG)\s*=\s*Logger\.ShouldLog\([^;]*\);\s*\n', '', s)
for f in os.listdir(D):
    if f.endswith('.cs'): edit(f, nolog)

def css(s):
    s = re.sub(r'\bprotected\b(?! internal)', 'protected internal', s)
    s = charzero(s)
    s = s.replace('static string toString(ParsedWord[] words)', 'static string ToString(ParsedWord[] words)')
    s = re.sub(r'\bmedias\.JRemove\(i\)', 'medias.JRemoveAt(i)', s)
    s = re.sub(r'\bpropertyVerifierList\.JRemove\(j\)', 'propertyVerifierList.JRemoveAt(j)', s)
    return s
edit('CSSTokenizerFilter.cs', css)

def cssread(s):
    s = s.replace('ContentFilter.JStartsWith(', 'ContentFilter.StartsWith(')
    return s
edit('CSSReadFilter.cs', cssread)

def ei(s):
    return s.replace('JavaPattern.JMatches(', 'JavaPattern.Matches(')
edit('ElementInfo.cs', ei)

def m3u(s):
    return s.replace('new string(fileUri, 0, fileIndex, StandardCharsets.UTF_8)', 'Encoding.UTF8.GetString(fileUri, 0, fileIndex)')
edit('M3UFilter.cs', m3u)
