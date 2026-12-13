"""Manual fix-ups applied after j2cs for the content filter files."""
import re, sys
sys.path.insert(0, '/home/claude/tools')
from j2cs_post import match_brace
D = sys.argv[1]
def edit(name, fn):
    p = D + '/' + name
    s = open(p).read()
    s2 = fn(s)
    open(p, 'w').write(s2)

def css(s):
    a = s.index('   //Function to merge two arrays into third array.'); b = s.index('	/* To save the memory')
    s = s[:a] + s[b:]
    i = s.index("outer:\t\tfor(int i=0;i<value.Length;i++) {")
    s = s.replace("outer:\t\tfor(int i=0;i<value.Length;i++) {", "\t\t\tfor(int i=0;i<value.Length;i++) {", 1)
    s = s.replace("\t\t\t\t\t\t\t\tcontinue outer;", "\t\t\t\t\t\t\t\tgoto continueOuter;", 1)
    i = s.index("\t\t\tfor(int i=0;i<value.Length;i++) {\n\t\t\t\tParsedWord word = value[i];")
    b = s.index('{', i); e = match_brace(s, b)
    s = s[:e] + "\tcontinueOuter: ;\n\t\t\t" + s[e:]
    s = re.sub(r'(?m)^(\s*)protected void InnerEncode\(', r'\1protected override void InnerEncode(', s)
    s = re.sub(r'(?m)^(\s*)protected bool MustEncode\(', r'\1protected override bool MustEncode(', s)
    s = s.replace("abstract protected void InnerEncode", "protected abstract void InnerEncode").replace("abstract protected bool MustEncode", "protected abstract bool MustEncode")
    s = s.replace("		public bool CheckValidity(string[] media,string[] elements,ParsedWord[] words, IFilterCallback cb)", "		public virtual bool CheckValidity(string[] media,string[] elements,ParsedWord[] words, IFilterCallback cb)")
    s = s.replace("		abstract bool IsSpecificFamily(string s);", "		protected abstract bool IsSpecificFamily(string s);").replace("		abstract bool IsGenericFamily(string s);", "		protected abstract bool IsGenericFamily(string s);")
    return s
edit('CSSTokenizerFilter.cs', css)

def html(s):
    s = s.replace("""			return true;
		};

		MetaTagVerifier()""", """			return true;
		}

		MetaTagVerifier()""")
    old = s[s.index('	static string M3uPlayerScriptTagContent() {'):s.index('	string ProcessTag(List<string> splitTag')]
    new = '''	static string M3uPlayerScriptTagContent() {
		Stream? m3uPlayerTagStream = typeof(HTMLFilter).Assembly.GetManifestResourceStream(M3U_PLAYER_TAG_FILE);
		string errorTag = "/* Error: could not load " + M3U_PLAYER_TAG_FILE + " */";
		if (m3uPlayerTagStream == null) {
			return errorTag;
		}
		string tagContent;
		try {
			using var bufferedReader = new StreamReader(m3uPlayerTagStream, Encoding.UTF8);
			StringBuilder stringBuilder = new StringBuilder("<script>");
			string? line;
			while ((line = bufferedReader.ReadLine()) != null) {
				stringBuilder.Append(line);
				stringBuilder.Append("\\n");
			}
			stringBuilder.Append("</script>");
			tagContent = stringBuilder.ToString();
		} catch (IOException) {
			Logger.Error(typeof(HTMLFilter), "Could not read m3uPlayer inline-script.");
			return errorTag;
		}
		return tagContent;
	}

'''
    s = s.replace(old, new)
    for n in ['void SetStyle', 'bool GetStyle', 'void ProcessStyle']:
        s = s.replace('		abstract ' + n, '		protected abstract ' + n)
    s = s.replace("		protected bool ExpungeTagIfNoAttributes() {", "		protected virtual bool ExpungeTagIfNoAttributes() {", 1)
    s = s.replace("\t\tParsedTag Sanitize(ParsedTag t, HTMLParseContext pc) {", "\t\tinternal virtual ParsedTag Sanitize(ParsedTag t, HTMLParseContext pc) {")
    s = s.replace("protected override ParsedTag Sanitize(", "internal override ParsedTag Sanitize(")
    return s
edit('HTMLFilter.cs', html)

def common(s):
    s = re.sub(r'\b(?<!I)ContentDataFilter\b', 'IContentDataFilter', s)
    s = re.sub(r'\b(?<!I)CharsetExtractor\b', 'ICharsetExtractor', s)
    s = re.sub(r'\bHashtable<', 'Dictionary<', s)
    s = re.sub(r'\bstatic (abstract |final )?class\b', r'\1class', s)
    s = re.sub(r'\bfinal class\b', 'sealed class', s)
    s = re.sub(r'(?m)^(\t+)(abstract |sealed )?class ', r'\1internal \2class ', s)
    if 'using Freenet.Keys;' not in s:
        s = s.replace('using Freenet.Support;', 'using Freenet.Keys;\nusing Freenet.Support;', 1)
    return s
import os
for f in os.listdir(D):
    if f.endswith('.cs'): edit(f, common)

def grfc(s):
    s = s.replace(': FilterCallback, URIProcessor', ': IFilterCallback, IURIProcessor')
    s = re.sub(r'(?<![\w.])ParsedTag\b', 'HTMLFilter.ParsedTag', s)
    s = re.sub(r'\bHTTPRequest\b', 'Freenet.Clients.Http.IHTTPRequest', s)
    s = s.replace('new HTTPRequestImpl(', 'new Freenet.Clients.Http.HTTPRequestImpl(')
    return s
edit('GenericReadFilterCallback.cs', grfc)
