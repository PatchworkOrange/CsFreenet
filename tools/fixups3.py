import re,sys,os
D=sys.argv[1]
def rd(f): return open(os.path.join(D,f)).read()
def wr(f,s): open(os.path.join(D,f),'w').write(s)
def rep(s,old,new,count=1,f=''):
    if old not in s: print('fixups3 MISSING',f,old[:70]); return s
    return s.replace(old,new) if count==0 else s.replace(old,new,count)
for f in ['CSSTokenizerFilter.cs','GenericReadFilterCallback.cs','HTMLFilter.cs']:
    wr(f, rep(rd(f),'Charset.IsSupported(','JavaCharsets.IsSupported(',0,f))
f='CSSTokenizerFilter.cs'; s=rd(f)
s=rep(s,'private readonly ParsedIdentifier listType;','internal readonly ParsedIdentifier listType;',1,f)
s=rep(s,'private readonly ParsedString separatorString;','internal readonly ParsedString separatorString;',1,f)
s=rep(s,'this.parserExpressions = new List<object>();','this.parserExpressions = new List<string>();',1,f)
s=rep(s,'private readonly List<string> parserExpressions;','private readonly IList<string> parserExpressions;',1,f)
s=rep(s,'\t\t\t\t\tc = 0;','\t\t\t\t\tc = (char)0;',1,f)
s=s.replace("""					// Otherwise same as \\r ...
				case '\\f':
				case '\\r':""","""					// Otherwise same as \\r ...
					goto case '\\r';
				case '\\f':
				case '\\r':""")
s=s.replace("""					// Otherwise same as \\r ...
				case '\\r':
				case '\\f':""","""					// Otherwise same as \\r ...
					goto case '\\r';
				case '\\r':
				case '\\f':""")
s=re.sub(r'([^A-Za-z0-9_.])toString\(','\\1ToString(',s)
wr(f,s)
f='HTMLFilter.cs'; s=rd(f)
s=rep(s,'h.RemoveIf(entry -> entry.Value == null || entry.Value.JEquals("") && pc.isXHTML);',
 'foreach (var key in h.Where(entry => entry.Value == null || entry.Value.JEquals("") && pc.isXHTML).Select(e => e.Key).ToList()) h.Remove(key);',1,f)
s=rep(s,"""								mode = INTAG;
								b.Append(c);
							}
					}
				}
			}""","""								mode = INTAG;
								b.Append(c);
							}
							break;
					}
				}
			}""",1,f)
s=rep(s,'\t\tIDictionary<string, object> SanitizeHash(IDictionary<string, object> h,','\t\tinternal virtual IDictionary<string, object> SanitizeHash(IDictionary<string, object> h,',1,f)
s=rep(s,'/*@Override*/ IDictionary<string, object> SanitizeHash(','internal override IDictionary<string, object> SanitizeHash(',0,f)
s=rep(s,'\t\t\tstring s = toString();','\t\t\tstring s = ToString();',1,f)
wr(f,s)
f='ContentFilter.cs'; s=rd(f)
s=rep(s,'input = new BufferedInputStream(input);','var bufferedInput = new BufferedInputStream(input);\n\t\tinput = bufferedInput;',1,f)
s=rep(s,'input.Mark(bufferSize);','bufferedInput.Mark(bufferSize);',1,f)
s=rep(s,'input.Reset();','bufferedInput.Reset();',1,f)
wr(f,s)
f='M3UFilter.cs'; s=rd(f)
s=rep(s,'new string(fileUri, 0, fileIndex, Encoding.UTF8)','Encoding.UTF8.GetString(fileUri, 0, fileIndex)',1,f)
wr(f,s)
# package-private static members the translator left without an access modifier
import glob
for p in glob.glob(os.path.join(D,'*.cs')):
    s=open(p).read()
    s2=re.sub(r'(?m)^(\t+)(static (?:readonly )?[\w<>,\[\] ]+ \w+\s*[=;])',r'\1internal \2',s)
    if s2!=s: open(p,'w').write(s2)
f='HTMLFilter.cs'; s=rd(f)
s=rep(s,'''		protected internal bool ExpungeTagIfNoAttributes() {
			return true;''','''		protected internal override bool ExpungeTagIfNoAttributes() {
			return true;''',1,f)
wr(f,s)
f='CSSTokenizerFilter.cs'; s=rd(f)
s=rep(s,'''					if(logDEBUG) Logger.Debug(this, "Ignoring BOM");
					w.Write(x);''','''					if(logDEBUG) Logger.Debug(this, "Ignoring BOM");
					w.Write((char)x);''',1,f)
wr(f,s)
