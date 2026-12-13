#!/usr/bin/env python3
"""Second stage for j2cs: static initializer blocks, log fields, method PascalCasing, exceptions.
usage: j2cs_post.py out_dir namespace file1.java file2.java ..."""
import re, sys, os
sys.path.insert(0, os.path.dirname(__file__))
from j2cs import translate, protect, restore

from j2cs_post_helpers import match_brace
from anon import anon
from inner import process as inner_process

def remove_log_callbacks(s):
    while True:
        m = re.search(r'Logger\.[rR]egisterLogThresholdCallback\(\s*new LogThresholdCallback\(\)\s*\{', s)
        if not m: return s
        end = match_brace(s, m.end() - 1)
        k = s.index(';', end)
        s = s[:m.start()] + s[k+1:]

def static_blocks(s):
    n = 0
    out = s
    while True:
        m = re.search(r'(?m)^(\s*)static\s*\{', out)
        if not m: return out
        b = out.index('{', m.start())
        e = match_brace(out, b)
        body = out[b+1:e]
        n += 1
        ind = m.group(1)
        rep = '%sprivate static readonly bool __staticInit%d = StaticInit%d();\n%sprivate static bool StaticInit%d() {%s\treturn true;\n%s}' % (ind, n, n, ind, n, body, ind)
        if body.strip() == '':
            rep = ''
        out = out[:m.start()] + rep + out[e+1:]

SKIP = {'toString','equals','hashCode','main'}
_ALL = None
def strip_modifier_comments(java):
    # synchronized /* why */ void f() -> synchronized void f()
    return re.sub(r'(\b(?:public|private|protected|static|final|synchronized|abstract)\s+)/\*(?:[^*]|\*(?!/))*\*/\s*', r'\1', java)

def all_methods():
    global _ALL
    if _ALL is None:
        import glob
        _ALL = set()
        for p in glob.glob('/home/claude/java/fred-next/src/**/*.java', recursive=True):
            _ALL |= declared_methods(strip_modifier_comments(open(p, errors='ignore').read()))
        _ALL -= {'lock','if','for','while','switch','catch','return','new','else','synchronized','super','this','lock','foreach','using','typeof','nameof','base','when','sizeof','checked','unchecked','default','fixed','stackalloc','await','yield','is','as','throw','in','out','ref','var'}
    return set(_ALL)

def declared_methods(java):
    names = set()
    for m in re.finditer(r'(?m)^\s*(?:(?:public|private|protected|static|final|abstract|synchronized|native)\s+)*(?:<[^>]+>\s+)?[\w.<>\[\], ?]+\s+([a-z]\w*)\s*\([^;{]*\)\s*(?:throws [\w., ]+)?\s*(?://[^\n]*)?\s*[{;]', java):
        name = m.group(1)
        if name not in SKIP and name not in ('if','for','while','switch','catch','return','new','else','synchronized'):
            names.add(name)
    return names

EXC = [
    (r'\bNumberFormatException\b', 'FormatException'),
    (r'\bIllegalArgumentException\b', 'ArgumentException'),
    (r'\bIllegalStateException\b', 'InvalidOperationException'),
    (r'\bNullPointerException\b', 'NullReferenceException'),
    (r'\bArrayIndexOutOfBoundsException\b', 'IndexOutOfRangeException'),
    (r'\bUnsupportedEncodingException\b', 'ArgumentException'),
    (r'\bUnsupportedOperationException\b', 'NotSupportedException'),
]

def ctor_chain(cs):
    out = cs
    pos = 0
    while True:
        m = re.compile(r'\)\s*\{((?:\s|\x00\d+\x00)*)(super|this)\(').search(out, pos)
        if not m: return out
        # find matching paren of the call
        start = m.end() - 1
        depth = 0; j = start
        while True:
            c = out[j]
            if c == '(': depth += 1
            elif c == ')':
                depth -= 1
                if depth == 0: break
            j += 1
        args = out[start+1:j]
        k = j + 1
        while out[k] in ' \t': k += 1
        if out[k] != ';':
            pos = m.end(); continue
        kw = 'base' if m.group(2) == 'super' else 'this'
        brace = out.index('{', m.start())
        out = out[:m.start()+1] + ' : ' + kw + '(' + args + ') {' + out[k+1:]
        pos = m.start() + 1

def foreach_assign(cs):
    out = cs
    pos = 0
    rx = re.compile(r'foreach \(([\w<>\[\], .?]+?) (\w+) in ')
    while True:
        m = rx.search(out, pos)
        if not m: return out
        typ, var = m.group(1), m.group(2)
        # find end of header
        depth = 0; j = m.start() + len('foreach ')
        while True:
            c = out[j]
            if c == '(': depth += 1
            elif c == ')':
                depth -= 1
                if depth == 0: break
            j += 1
        k = j + 1
        while out[k] in ' \t\n\r': k += 1
        if out[k] != '{':
            pos = m.end(); continue
        e = match_brace(out, k)
        body = out[k+1:e]
        if re.search(r'(?<![\w.])' + var + r'\s*=[^=]', body):
            out = out[:m.start()] + 'foreach (' + typ + ' ' + var + '__ in ' + out[m.end():k+1] + ' ' + typ + ' ' + var + ' = ' + var + '__;' + out[k+1:]
        pos = m.end()

def _args_end(s, i):
    # i: index just after '('; returns (index of matching ')', list of top-level comma positions)
    d = 0; commas = []
    while i < len(s):
        c = s[i]
        if c in '([{': d += 1
        elif c in ')]}':
            if d == 0: return i, commas
            d -= 1
        elif c == ',' and d == 0: commas.append(i)
        i += 1
    return -1, commas

def new_file2(cs):
    # new FileInfo(parent, child) (Java new File(File|String, String)) -> JavaIO.NewFile(parent, child)
    out = []; pos = 0
    for m in re.finditer(r'\bnew FileInfo\(', cs):
        if m.start() < pos: continue
        end, commas = _args_end(cs, m.end())
        if end < 0 or len(commas) != 1: continue
        out.append(cs[pos:m.start()]); out.append('JavaIO.NewFile('); pos = m.end()
    out.append(cs[pos:])
    return ''.join(out)

def new_string_enc(cs):
    # new String(bytes, charset) / new String(bytes, off, len, charset) -> charset.GetString(...)
    out = []; pos = 0
    for m in re.finditer(r'\bnew string\(', cs):
        if m.start() < pos: continue
        end, commas = _args_end(cs, m.end())
        if end < 0 or len(commas) not in (1, 3): continue
        enc = cs[commas[-1] + 1:end].strip()
        if not re.fullmatch(r'Encoding\.\w+', enc): continue
        args = cs[m.end():commas[-1]]
        out.append(cs[pos:m.start()]); out.append('%s.GetString(%s)' % (enc, args)); pos = end + 1
    out.append(cs[pos:])
    return ''.join(out)

def generic_factories(cs):
    # x = LRUMap.CreateSafeMap(...): Java infers the type arguments from x's declared type
    def rep(m):
        name, cls = m.group(1), m.group(2)
        d = re.search(re.escape(cls) + r'<((?:[^<>;=]|<[^<>;=]*>)*)>\s+' + re.escape(name) + r'\s*[;=,)]', cs)
        if not d: return m.group(0)
        return m.group(0)[:-len(cls + '.' + m.group(3) + '(')] + '%s<%s>.%s(' % (cls, d.group(1), m.group(3))
    return re.sub(r'(?<![\w.])(?:this\.)?(\w+)\s*=\s*(LRUMap|LRUQueue)\.(CreateSafeMap|CreateSafeQueue)\(', rep, cs)

def fill_diamonds(cs):
    # x = new T<>(...) where x is declared elsewhere in the file as Decl<Args> x
    def rep(m):
        name = m.group(1)
        d = re.search(r'[\w.]+<((?:[^<>;=]|<[^<>;=]*>)*)>(?:\[\])?\s+' + re.escape(name) + r'\s*[;=,)]', cs)
        if not d: return m.group(0)
        return '%s = new %s<%s>(' % (name, m.group(2), d.group(1))
    cs = re.sub(r'(?<![\w.])(?:this\.)?(\w+)\s*=\s*new ([\w.]+)<>\(', lambda m: (('this.' if m.group(0).lstrip().startswith('this.') else '') + rep(m)), cs)
    return cs

def _brace_end(s, i):
    d = 0
    while i < len(s):
        if s[i] == '{': d += 1
        elif s[i] == '}':
            d -= 1
            if d == 0: return i
        i += 1
    return -1

def fix_catch_order(cs):
    # Java catch chains where several types map to Exception: move specific catches ahead of the
    # first unfiltered catch (Exception ...), and drop later duplicate unfiltered ones.
    rx = re.compile(r'\}\s*catch\s*\(')
    pos = 0
    while True:
        m = rx.search(cs, pos)
        if not m: return cs
        start = m.start() + 1
        clauses = []; i = start
        while True:
            cm = re.compile(r'\s*catch\s*\(\s*([\w.]+)\s+(\w+)\s*\)\s*(when\s*\((?:[^()]|\([^()]*\))*\)\s*)?\{').match(cs, i)
            if not cm: break
            e = _brace_end(cs, cm.end() - 1)
            if e < 0: break
            clauses.append((cm.group(1), bool(cm.group(3)), cs[i:e+1]))
            i = e + 1
        pos = m.end()
        if len(clauses) < 2: continue
        first_gen = next((k for k, c in enumerate(clauses) if c[0] in ('Exception', 'System.Exception') and not c[1]), None)
        if first_gen is None or first_gen == len(clauses) - 1: continue
        before = clauses[:first_gen]; gen = clauses[first_gen]; after = clauses[first_gen+1:]
        moved = [c for c in after if not (c[0] in ('Exception', 'System.Exception') and not c[1])]
        new = before + moved + [gen]
        if new == clauses: continue
        text = ''.join(('\n' if not c[2].startswith((' ', '\n', '\t')) else '') + c[2] for c in new)
        cs = cs[:start] + text + cs[i:]
        pos = start
    return cs

_GENERIC_CLASSES = None
def _generic_classes():
    global _GENERIC_CLASSES
    if _GENERIC_CLASSES is None:
        import glob
        _GENERIC_CLASSES = set()
        for p in glob.glob('/home/claude/FreenetCS/src/Freenet/**/*.cs', recursive=True):
            if '/Translated/' in p: continue
            _GENERIC_CLASSES |= set(re.findall(r'\bclass\s+(\w+)<', open(p, errors='ignore').read()))
    return _GENERIC_CLASSES

def raw_is(cs):
    # Java raw instanceof X followed by a cast to X<T>: use the cast's type in the test
    def rep(m):
        cast = re.search(r'\(' + re.escape(m.group(1)) + r'(<[^<>()]+>)\)', cs[m.end():m.end() + 300])
        return m.group(0)[:-len(m.group(1))] + m.group(1) + cast.group(1) if cast else m.group(0)
    names = '|'.join(sorted(_generic_classes(), key=len, reverse=True))
    if not names: return cs
    return re.sub(r'\bis (' + names + r')\b(?!\s*<)', rep, cs)

def _typeof_name(cs, clsname):
    m = re.search(r'\bclass\s+' + re.escape(clsname) + r'\s*<([^<>{]*)>', cs)
    return clsname + ('<' + ',' * m.group(1).count(',') + '>' if m else '')

_HAND_ENUMS = None
def _hand_enums():
    global _HAND_ENUMS
    if _HAND_ENUMS is None:
        import glob
        _HAND_ENUMS = set()
        for p in glob.glob('/home/claude/FreenetCS/src/Freenet/**/*.cs', recursive=True):
            if '/Translated/' in p: continue
            _HAND_ENUMS |= set(re.findall(r'\benum\s+(\w+)', open(p, errors='ignore').read()))
        _HAND_ENUMS.discard('')
    return sorted(_HAND_ENUMS) or ['__none__']

def post(cs, methods, clsname):
    cs, lits = protect(cs)
    cs = ctor_chain(cs)
    cs = re.sub(r'\bsuper\.', 'base.', cs)
    cs = re.sub(r'(?m)^(\s*)assert\b([^;]*);', lambda m: m.group(1) + '; // assert' + m.group(2).replace('\n', '\n//'), cs)
    cs = re.sub(r'(?m)^(\s*)Assert\(([^;]*)\);', lambda m: m.group(1) + '; // assert ' + m.group(2).replace('\n', '\n//'), cs)
    cs = re.sub(r'\bStringBuffer\b', 'StringBuilder', cs)
    cs = re.sub(r'(?<![.\w])(Error|Throwable|RuntimeException)\b(?=\s*\w+\s*\)|\s*\()', 'Exception', cs)
    cs = re.sub(r'\bLinkedHashMap<', 'OrderedDictionary<', cs)
    cs = re.sub(r'\bnew Exception\((e|e1|e2|x|t)\)', r'new Exception(\1.Message, \1)', cs)
    cs = re.sub(r'(?m)^(\s*)int (STATE\w*|INTAG\w*)\s*=\s*(\d+);', r'\1const int \2 = \3;', cs)
    cs = re.sub(r'\bURLDecoder\.Decode\(([^,()]+(?:\([^()]*\))?),\s*\x00\d+\x00\)', r'JavaURLDecoder.Decode(\1)', cs)
    cs = re.sub(r'\bURLEncoder\.Encode\(([^,()]+(?:\([^()]*\))?),\s*\x00\d+\x00\)', r'JavaURLEncoder.Encode(\1)', cs)
    cs = foreach_assign(cs)
    cs = remove_log_callbacks(cs)
    cs = re.sub(r'(?m)^([ \t]*)(?:private |protected |public )?(?:readonly )?bool (logMINOR|logDEBUG);', r'\1static volatile bool \2;', cs)
    cs = re.sub(r'\bnew string\((\w+),\s*Encoding\.UTF8\)', r'Encoding.UTF8.GetString(\1)', cs)
    cs = re.sub(r'(?:private |protected |public )?static volatile bool (logMINOR|logDEBUG);',
                lambda m: 'private static bool %s => Logger.ShouldLog(LogLevel.%s, typeof(%s));' % (m.group(1), 'MINOR' if m.group(1)=='logMINOR' else 'DEBUG', _typeof_name(cs, clsname)), cs)
    cs = re.sub(r'(?m)^[ \t]*(?:this\.)?(logMINOR|logDEBUG)\s*=\s*Logger\.ShouldLog\((?:[^()]|\([^()]*\))*\)\s*;[ \t]*\n', '', cs)
    cs = static_blocks(cs)
    # fields assigned in static initializers can't be readonly
    for body in re.findall(r'private static bool StaticInit\d+\(\) \{(.*?)\n\s*return true;', cs, flags=re.S):
        for name in set(re.findall(r'(?m)^\s*(\w+)\s*=[^=]', body)):
            cs = re.sub(r'\bstatic readonly ([\w<>\[\], ]+?\s+' + name + r'\s*;)', r'static \1', cs)
    # static final primitives with literal initializers -> const
    cs = re.sub(r'\bstatic readonly (int|long|short|byte|char|bool|double|float|string) (\w+)\s*=\s*(-?\d+L?|\x00\d+\x00|true|false)\s*;', r'const \1 \2 = \3;', cs)
    for a, b in EXC: cs = re.sub(a, b, cs)
    cs = re.sub(r'\b(StringIndexOutOfBoundsException|IndexOutOfBoundsException)\b', 'ArgumentOutOfRangeException', cs)
    cs = re.sub(r'(?<![\w"])([a-z]\w*)(?=\s*(?:<[\w\s,.\[\]?]*(?:<[\w\s,.\[\]?]*>[\w\s,.\[\]?]*)*>)?\s*\()', lambda m: (m.group(1)[0].upper() + m.group(1)[1:]) if m.group(1) in methods else m.group(1), cs)
    cs = re.sub(r'(?:public String toString\(\)|public string toString\(\))(?!\s*;)', 'public override string ToString()', cs)
    cs = re.sub(r'(?<![\w"])@(?!unchecked\b|checked\b)([a-z]\w*)(?=\s*\()', lambda m: m.group(1)[0].upper() + m.group(1)[1:], cs)
    cs = re.sub(r'(?<![\w"])@(unchecked|checked)(?=\s*\()', r'\1', cs)
    cs = re.sub(r'(?<![\w"])@([A-Z]\w*)', r'\1', cs)
    cs = re.sub(r'(?<![\w.])string\.ValueOf\(', 'JavaString.ValueOf(', cs)
    cs = re.sub(r'\.SetTimeZone\(TimeZone\.GetTimeZone\(\x00\d+\x00\)\)', '.TimeZone = TimeZoneInfo.Utc', cs)
    cs = re.sub(r'(?<![\w.])File\.(separatorChar|separator|ListRoots|CreateTempFile|pathSeparator)\b', r'JavaFile.\1', cs)
    cs = re.sub(r'(?<![\w.])(?:double|Double)\.DoubleToLongBits\(', 'JavaNum.DoubleToLongBits(', cs)
    cs = re.sub(r'(?<![\w.])(?:double|Double)\.LongBitsToDouble\(', 'BitConverter.Int64BitsToDouble(', cs)
    cs = re.sub(r'(?<![\w.])Math\.Ceil\(', 'Math.Ceiling(', cs)
    cs = re.sub(r'\bbase\.JEquals\(', 'base.Equals(', cs)
    cs = re.sub(r'(class \w+_Anon\d+ : )Runnable\b', r'\1IRunnable', cs)
    cs = new_file2(cs)
    cs = new_string_enc(cs)
    cs = re.sub(r'(?<![\w.])(?:Long|JavaNum)\.ToString\(', 'JavaString.ValueOf(', cs)
    cs = re.sub(r'(?<![\w.])Objects\.JEquals\(', 'Equals(', cs)
    cs = re.sub(r'(?<![\w.])Objects\.(?:HashCode|Hash)\(', 'JavaObjects.Hash(', cs)
    cs = re.sub(r'(?<![\w.])GetClass\(\)', 'GetType()', cs)
    cs = re.sub(r'(?<![\w.])toString\(\)', 'ToString()', cs)
    cs = re.sub(r'\bFiles\.ReadAllBytes\(([\w.]+)\.ToPath\(\)\)', r'File.ReadAllBytes(\1.FullName)', cs)
    cs = re.sub(r'\bLocale\.GetDefault\(\)\.GetLanguage\(\)', 'System.Globalization.CultureInfo.CurrentCulture.TwoLetterISOLanguageName', cs)
    cs = re.sub(r'\bRuntime\.GetRuntime\(\)\.AvailableProcessors\(\)', 'Environment.ProcessorCount', cs)
    cs = re.sub(r'(?<![\w.])Runtime\b', 'JavaRuntime', cs)
    cs = re.sub(r'(?<![\w.])DateFormat\.GetDateTimeInstance\(\)', 'JavaDateFormat.DefaultDateTimeInstance()', cs)
    cs = re.sub(r'(?<![\w.])DateFormat\b', 'JavaDateFormat', cs)
    cs = re.sub(r'(?<![\w.])System\.GetProperty\(', 'JavaSystem.GetProperty(', cs)
    cs = re.sub(r'(?<![\w.])System\.Exit\(', 'Environment.Exit(', cs)
    cs = re.sub(r'(?<![\w.])Collections\.(Synchronized\w+|UnmodifiableList|UnmodifiableSet|UnmodifiableMap|EmptyList|EmptySet|EmptyMap|Shuffle|Reverse)\b', r'JavaCollections.\1', cs)
    cs = re.sub(r'(?<![\w.])Arrays\.', 'JavaArrays.', cs)
    cs = re.sub(r'(?<![\w.])ConcurrentHashMap<', 'System.Collections.Concurrent.ConcurrentDictionary<', cs)
    cs = re.sub(r'(?<![\w.])SocketException\b', 'JavaSocketException', cs)
    cs = re.sub(r'\bis (?:Error|RuntimeException)\b', 'is Exception', cs)
    cs = re.sub(r'\bLogger\.LogLevel\.', 'LogLevel.', cs)
    cs = re.sub(r'(?<![\w.])Runnable(?=\s+@?\w+\s*[=;,)]|\[\]|>)', 'IRunnable', cs)
    cs = re.sub(r'\bThread\.CurrentThread\(\)', 'Thread.CurrentThread', cs)
    cs = re.sub(r'\bThread\.Sleep\(', 'JavaThread.Sleep(', cs)
    cs = re.sub(r'\bMath\.(Max|Min)\((-?\d+), ', r'Math.\1((int)\2, ', cs)
    cs = re.sub(r'\bJavaNum\.ValueOf\(', 'JavaNum.ParseInt(', cs)
    cs = re.sub(r'\bnew BufferedWriter\(', 'JavaIO.Buffered(', cs)
    cs = re.sub(r'\bnew TextReader\(', 'JavaIO.Reader(', cs)
    cs = re.sub(r'(?<![\w.])BufferedWriter\b', 'TextWriter', cs)
    cs = re.sub(r'\bFiles\.GetFileStore\(Paths\.JGet\(\x00\d+\x00\)\)\.GetUnallocatedSpace\(\)', 'new FileInfo(".").GetUsableSpace()', cs)
    cs = re.sub(r'\(WeakReference<\s*([\w.]+)>\[\]\)\s*new WeakReference<object>\[', r'new WeakReference<\1>[', cs)
    cs = re.sub(r'(?<![\w.])Option<object>', 'Option', cs)
    cs = re.sub(r'\bLocation\.JEquals\(', 'Location.Equals(', cs)
    cs = re.sub(r'\bjava\.util\.JavaArrays\.', 'JavaArrays.', cs)
    cs = re.sub(r'\bnew Exception\(((?:e|ex|t|x|ioe|cause|err)\d*)\)', r'new Exception(\1.Message, \1)', cs)
    cs = re.sub(r'\bnew string\(([\w.]+), (Encoding\.\w+)\)', r'\2.GetString(\1)', cs)
    cs = re.sub(r'([\w.]+(?:\(\))?)\.GetBytes\((Encoding\.\w+)\)', r'\2.GetBytes(\1)', cs)
    cs = re.sub(r'\.(isUnix|isWindows|isMac)\b(?!\s*\()', lambda m: '.' + m.group(1)[0].upper() + m.group(1)[1:] + '()', cs)
    cs = re.sub(r'\bnew ([\w.]+)\[([^\[\]]+)\]\[([^\[\]]+)\]', r'JavaArrays.NewJagged<\1>(\2, \3)', cs)
    cs = re.sub(r'\bObjects::nonNull\b', '(__o => __o != null)', cs)
    cs = re.sub(r'\bObjects::isNull\b', '(__o => __o == null)', cs)
    cs = re.sub(r'\b([A-Z]\w*)::(new)\b', r'(() => new \1())', cs)
    cs = re.sub(r'\b([A-Z]\w*)::([a-z]\w*)\b', lambda m: '(__p => __p.%s())' % (m.group(2)[0].upper() + m.group(2)[1:]), cs)
    cs = re.sub(r'\b([a-z]\w*)::([a-z]\w*)\b', lambda m: '%s.%s' % (m.group(1), m.group(2)[0].upper() + m.group(2)[1:]), cs)
    cs = fill_diamonds(cs)
    cs = generic_factories(cs)
    cs = fix_catch_order(cs)
    # the superclass arguments of an anonymous class are evaluated in the enclosing object: this -> outer
    cs = re.sub(r'(\b\w+_Anon\d+\([^)]*\)\s*:\s*base\()([^)]*)\)', lambda m: m.group(1) + re.sub(r'(?<![\w.])this\b', 'outer', m.group(2)) + ')', cs)
    cs = re.sub(r'(?<![\w.])Config\.RequestType\b', 'Freenet.Config.Config.RequestType', cs)
    cs = re.sub(r'\((\w+)\) base\.Clone\(\)', r'(\1)MemberwiseClone()', cs)
    cs = re.sub(r'\bcatch\s*\(CloneNotSupportedException\b', 'catch (InvalidOperationException', cs)
    cs = re.sub(r'(?<![\w.])Assert\((?:[^;()]|\([^;()]*\))*\);', '{ } // assert', cs)
    cs = re.sub(r'(?<![\w.])(' + '|'.join(_hand_enums()) + r')\.ValueOf\(', r'Enum.Parse<\1>(', cs)
    cs = re.sub(r'(\bclass \w+\s*:\s*)WeakReference<', r'\1JavaWeakReference<', cs)
    cs = re.sub(r'\bISet<((?:[^<>]|<[^<>]*>)+)> (\w+)\s*=\s*JavaCollections\.SynchronizedSet\(new WeakHashSet<', r'WeakHashSet<\1> \2 = JavaCollections.SynchronizedSet(new WeakHashSet<', cs)
    cs = re.sub(r'\((?:Exception|Throwable) (\w+)\)(\s*): base\(\1\)', r'(Exception \1)\2: base(\1.Message, \1)', cs)
    cs = re.sub(r'(?<![\w.])(?:Double|Integer|Long|Float|Short|Boolean)\.ToString\((?=[^)])', 'JavaString.ValueOf(', cs)
    cs = re.sub(r'(?<![\w.])(?:double|int|long|float|short|bool)\.ToString\((?=[^)])', 'JavaString.ValueOf(', cs)
    cs = re.sub(r'([\w.]+)\.GetFD\(\)\.Sync\(\)', r'JavaIO.Sync(\1)', cs)
    cs = re.sub(r'\b([\w.]+(?:<[\w.<>, ]+>)?) (\w+) = ([\w.()]+)\.(GetPrev|GetNext|GetParent)\(\);', lambda m: m.group(0) if m.group(1) in ('var', 'return') else '%s %s = (%s)%s.%s();' % (m.group(1), m.group(2), m.group(1), m.group(3), m.group(4)), cs)
    cs = re.sub(r'(?<![\w.])Math\.Round\(', 'JavaMath.Round(', cs)
    cs = re.sub(r'(?<![\w.])Math\.Random\(\)', 'JavaMath.Random()', cs)
    cs = raw_is(cs)
    cs = re.sub(r'(?<![\w.])equals\(', 'Equals(', cs)
    cs = re.sub(r'(?<![\w.])Byte\b(?=\s+\w)', 'byte?', cs)
    cs = re.sub(r'(?<=[<,])(\s*)Byte(?=\s*[,>])', r'\1byte?', cs)
    cs = re.sub(r'(?<=[<,])(\s*)File(?=\s*[,>])', r'\1FileInfo', cs)
    cs = re.sub(r'\.Format\(([^,()]+), new StringBuilder\(\), new FieldPosition\(0\)\)', r'.Format(\1)', cs)
    cs = re.sub(r'GregorianCalendar (\w+) = new GregorianCalendar\((\d+), (\d+), (\d+)\);\s*\1\.TimeZone = TimeZoneInfo\.Utc;',
                lambda m: 'JavaDate %s = new JavaDate(new DateTimeOffset(%s, %d, %s, 0, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds());' % (m.group(1), m.group(2), int(m.group(3)) + 1, m.group(4)), cs)
    cs = re.sub(r'public (?:virtual )?string ToString\(\)(?!\s*;)', 'public override string ToString()', cs)
    cs = re.sub(r'(?<![\w.])LogLevel\.Values\(\)', 'Enum.GetValues<LogLevel>()', cs)
    cs = re.sub(r'(?<![\w.])(NANOSECONDS|MICROSECONDS|MILLISECONDS|SECONDS|MINUTES|HOURS|DAYS)\.(To\w+)\(', r'TimeUnit.\1.\2(', cs)
    cs = re.sub(r'\bMonitor\.(Wait|Pulse|PulseAll)\((is|as|in|out|ref|lock|event|object|string|params|operator|checked|fixed|internal)\b', r'Monitor.\1(@\2', cs)
    return restore(cs, lits)

if __name__ == '__main__':
    outdir, ns = sys.argv[1], sys.argv[2]
    files = sys.argv[3:]
    import j2cs as _j, anon as _anon
    raw = {f: strip_modifier_comments(open(f).read()) for f in files}
    for f, s in raw.items():
        for m in re.finditer(r'\binterface\s+([A-Z]\w*)', s): _j._ifaces().add(m.group(1))
    import anon2 as _anon2
    import enum2class as _e2c
    srcs = {f: inner_process(_anon2.lower(_anon.anon_ifaces(anon(_e2c.convert(s)), _j._ifaces()))) for f, s in raw.items()}
    for t in _anon.ADAPTERS:
        if any(os.path.exists(os.path.join(d, 'Anon_%s.cs' % t)) for d in ('/home/claude/FreenetCS/src/Freenet/Compat/Anon',)) and t not in raw: pass
        srcs[os.path.join(outdir, 'Anon_%s.java' % t)] = _anon.adapter_java(t)
    methods = all_methods()
    for f, s in srcs.items(): methods |= declared_methods(s)
    methods -= {'unchecked','checked','default','sizeof','lock','foreach','using','typeof','nameof','base','when','checked','default','fixed','is','as','in','out','ref','var','if','for','while','switch','catch','return','new','else','synchronized','super','this'}
    from collections import Counter
    _names = Counter(os.path.basename(f) for f in srcs)
    for f, s in srcs.items():
        cls = os.path.basename(f)[:-5]
        outname = cls if _names[os.path.basename(f)] == 1 else os.path.basename(os.path.dirname(f)).capitalize() + '.' + cls
        fns = ns
        if ns == 'auto':
            pm = re.search(r'^package\s+([\w.]+);', s, re.M)
            import j2cs as _jj; fns = _jj.pkg2ns(pm.group(1) if pm else 'freenet.client.async')
        cs = post(translate(s, fns), methods, cls)
        open(os.path.join(outdir, outname + '.cs'), 'w').write(cs)
    print(sorted(methods))
