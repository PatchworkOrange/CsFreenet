#!/usr/bin/env python3
"""Rough Java -> C# pre-translator. Output needs manual fixing; Java string/collection
semantics are kept via JavaCompat extension methods (J* names)."""
import re, sys

def protect(src):
    lits = []
    out = []
    i = 0; n = len(src)
    while i < n:
        c = src[i]
        if src.startswith('//', i):
            j = src.find('\n', i); j = n if j < 0 else j
        elif src.startswith('/*', i):
            j = src.index('*/', i) + 2
        elif c == '"' or c == "'":
            j = i + 1
            while src[j] != c:
                j += 2 if src[j] == '\\' else 1
            j += 1
        else:
            out.append(c); i += 1; continue
        lits.append(src[i:j])
        out.append('\x00%d\x00' % (len(lits) - 1))
        i = j
    return ''.join(out), lits

def restore(s, lits):
    return re.sub('\x00(\\d+)\x00', lambda m: lits[int(m.group(1))], s)

import glob as _glob, os as _os
_NSMAP = {'Freenet.Support.Math': 'Freenet.Support.Mathematics', 'Freenet.Support.Transport.Ip': 'Freenet.Support.Transport.IP',
          'Freenet.Node.Useralerts': 'Freenet.Node.UserAlerts', 'Freenet.Support.Io': 'Freenet.Support.IO', 'Freenet.Io': 'Freenet.IO'}
def pkg2ns(pkg):
    ns = '.'.join(('IO' if p == 'io' else p[0].upper() + p[1:]) for p in pkg.rstrip('.').split('.'))
    for k, v in _NSMAP.items():
        if ns == k or ns.startswith(k + '.'): ns = v + ns[len(k):]
    return ns
_IFACES = None
def _ifaces():
    global _IFACES
    if _IFACES is None:
        _IFACES = set()
        for p in _glob.glob('/home/claude/FreenetCS/src/Freenet/**/*.cs', recursive=True):
            for m in re.finditer(r'\binterface I([A-Z]\w*)', open(p, errors='ignore').read()):
                _IFACES.add(m.group(1))
        # Hand-written interfaces that sit beside a same-named class (type-erased views etc.).
        _IFACES -= {'DoublyLinkedListItem', 'StoreCallback', 'CachingFreenetStore'}
    return _IFACES

_JIDX = None
def _java_index():
    global _JIDX
    if _JIDX is None:
        _JIDX = {}
        for p in _glob.glob('/home/claude/java/fred-next/src/freenet/**/*.java', recursive=True):
            _JIDX.setdefault(_os.path.basename(p)[:-5], set()).add(_os.path.dirname(p))
    return _JIDX

_STATICS = None
def _static_classes():
    global _STATICS
    if _STATICS is None:
        _STATICS = set()
        for p in _glob.glob('/home/claude/FreenetCS/src/Freenet/**/*.cs', recursive=True):
            if '/Translated/' in p: continue
            for m in re.finditer(r'\bstatic\s+(?:partial\s+)?class\s+([A-Z]\w*)', open(p, errors='ignore').read()):
                _STATICS.add(m.group(1))
    return _STATICS

def _wildcard_params(s):
    # void f(Map<Long, ? extends T> m) -> <W1 extends T> void f(Map<Long, W1> m): C# generics are
    # invariant, so a wildcard parameter becomes a method type parameter. List<? extends X> is left
    # alone (it maps to the covariant IReadOnlyList<X>).
    rx = re.compile(r'(?<=[\s;{}])((?:(?:public|private|protected|static|final|abstract|synchronized)\s+)*)(?!return\b|new\b|else\b|throw\b)([A-Za-z_][\w.]*(?:<[^<>;(){}=]*(?:<[^<>]*>[^<>;(){}=]*)*>)?(?:\[\])*)\s+(\w+)\s*\(([^(){};]*\?\s+extends[^(){};]*)\)(\s*(?:throws[^{;]*)?)(?=[{;])')
    def rep(m):
        params = m.group(4); tps = []
        def w(mm):
            if re.search(r'\b(?:List|IList)<\s*$', params[:mm.start()]): return mm.group(0)
            tps.append('W%d extends %s' % (len(tps) + 1, mm.group(1)))
            return 'W%d' % len(tps)
        params2 = re.sub(r'\?\s+extends\s+([\w.]+(?:<[^<>]*>)?)', w, params)
        if not tps: return m.group(0)
        return '%s<%s> %s %s(%s)%s' % (m.group(1), ', '.join(tps), m.group(2), m.group(3), params2, m.group(5))
    return rx.sub(rep, s)

def _generic_methods(s):
    rx = re.compile(r'(?<=[\s;{}])((?:(?:public|private|protected|static|final|abstract|synchronized)\s*)*)<([^<>;(){}=]*(?:<[^<>]*>[^<>;(){}=]*)*)>\s+([\w.<>\[\], ?]+?)\s+(\w+)\s*\(')
    out = []; pos = 0
    while True:
        m = rx.search(s, pos)
        if not m: out.append(s[pos:]); break
        tparams = []; wheres = []
        d = 0; cur = ''
        for c in m.group(2) + ',':
            if c == '<': d += 1
            elif c == '>': d -= 1
            if c == ',' and d == 0:
                p = cur.strip(); cur = ''
                if not p: continue
                pm = re.match(r'(\w+)(?:\s+extends\s+(.+))?$', p, re.S)
                tparams.append(pm.group(1))
                if pm.group(2): wheres.append('where %s : %s' % (pm.group(1), ', '.join(x.strip() for x in pm.group(2).split('&'))))
                continue
            cur += c
        # find the end of the parameter list
        j = m.end(); d = 1
        while d:
            if s[j] == '(': d += 1
            elif s[j] == ')': d -= 1
            j += 1
        tm = re.match(r'\s*throws\s+[\w.,\s]+?(?=\s*[{;])', s[j:])
        if tm: j += tm.end()
        out.append(s[pos:m.start()] + m.group(1).rstrip() + ' ' + m.group(3) + ' ' + m.group(4) + '<' + ', '.join(tparams) + '>(' + s[m.end():j - (tm.end() if tm else 0)] + ('' if not wheres else ' ' + ' '.join(wheres)))
        pos = j
    return ''.join(out)

def _try_resources(s):
    out = []; pos = 0
    rx = re.compile(r'\btry\s*\(')
    while True:
        m = rx.search(s, pos)
        if not m: out.append(s[pos:]); break
        j = m.end(); d = 1
        while d:
            if s[j] == '(': d += 1
            elif s[j] == ')': d -= 1
            j += 1
        decls = [x.strip() for x in s[m.end():j-1].split(';') if x.strip()]
        k = j
        while s[k].isspace(): k += 1
        if s[k] != '{': out.append(s[pos:m.end()]); pos = m.end(); continue
        d = 0; e = k
        while True:
            if s[e] == '{': d += 1
            elif s[e] == '}':
                d -= 1
                if d == 0: break
            e += 1
        body = _try_resources(s[k:e+1])
        usings = ' '.join('\x03USING\x03 (%s)' % x for x in decls)
        rest = s[e+1:]
        if re.match(r'\s*(catch|finally)\b', rest):
            out.append(s[pos:m.start()] + 'try { ' + usings + ' ' + body + ' }')
        else:
            out.append(s[pos:m.start()] + usings + ' ' + body)
        pos = e + 1
    return ''.join(out)

def translate(src, namespace):
    s, lits = protect(src)
    s = _try_resources(s)
    s = s.replace('JBytePrim__', 'byte')
    s = re.sub(r'\b0[xX]([89a-fA-F][0-9a-fA-F]{15})[lL]\b', r'unchecked((long)0x\1UL)', s)
    s = re.sub(r'(?<![\w.])Thread(\s+\w+\s*=\s*)new Thread\(', r'JavaThread\1new JavaThread(', s)
    s = _wildcard_params(s)
    s = _generic_methods(s)
    s = re.sub(r'\.<([\w<>, \[\]]+)>\s*(\w+)\s*\(', r'.\2<\1>(', s)
    # generic class declarations: class X<T extends Y> -> class X<T> where T : Y
    def _gclass(m):
        params = []; wheres = []
        for p in re.split(r',(?![^<]*>)', m.group(3)):
            pm = re.match(r'\s*(\w+)(?:\s+extends\s+(.+))?\s*$', p, re.S)
            params.append(pm.group(1))
            if pm.group(2) and pm.group(2).strip() != 'Object':
                wheres.append(' where %s : %s' % (pm.group(1), ', '.join(x.strip() for x in pm.group(2).split('&'))))
        return m.group(1) + m.group(2) + '<' + ', '.join(params) + '>' + m.group(4) + ''.join(wheres) + ' {'
    s = re.sub(r'(\b(?:class|interface)\s+)(\w+)<((?:[^<>{]|<[^<>]*>)*\bextends\b(?:[^<>{]|<[^<>]*>)*)>([^{]*?)\s*\{', _gclass, s)
    s = re.sub(r'\.toArray\(\s*[\w.]+(?:\[\])?::new\s*\)', '.toArray()', s)
    s = re.sub(r'(?<![\w.])(\d+)\.(?![\d\w.])', r'\1.0', s)
    s = re.sub(r'([\w.]+(?:<[^<>()]*>)?(?:\[\])*)\.\.\.\s+(\w+)', '\x02PARAMS\x02 ' + r'\1[] \2', s)
    s = re.sub(r'<\?\s+super\s+', '<', s)
    s = re.sub(r"\b(?:List|IList)<\s*\?\s+extends\s+([\w.]+)>", r"IReadOnlyList<\1>", s)
    s = re.sub(r'(?<=[<,])\s*\?\s+extends\s+', ' ', s)
    s = re.sub(r'\bDouble\.MIN_VALUE\b', 'double.Epsilon', s)
    s = re.sub(r'\bFloat\.MIN_VALUE\b', 'float.Epsilon', s)
    s = re.sub(r'\bHashtable<', 'Dictionary<', s)
    s = re.sub(r'->', '=>', s)
    s = re.sub(r'catch\s*\(\s*((?:[\w.]+\s*\|\s*)+[\w.]+)\s+(\w+)\s*\)', lambda m: 'catch (Exception %s) when (%s)' % (m.group(2), ' || '.join('%s \x01IS\x01 %s' % (m.group(2), t.strip()) for t in m.group(1).split('|'))), s)
    s = re.sub(r'\bSystem\.(out|err)\.println\(', r'Console.\1WriteLine(', s).replace('Console.outWriteLine(', 'Console.WriteLine(').replace('Console.errWriteLine(', 'Console.Error.WriteLine(')
    s = re.sub(r'\bSystem\.(out|err)\.print\(', r'Console.\1Write(', s).replace('Console.outWrite(', 'Console.Write(').replace('Console.errWrite(', 'Console.Error.Write(')
    _aliases = []
    if re.search(r'^import\s+java\.net\.(?:Socket|\*);', s, flags=re.M):
        s = re.sub(r'(?<![\w.])Socket\b(?!\s*\()', 'System.Net.Sockets.Socket', s)
    for m in re.finditer(r'^import\s+static\s+((?:[a-z]\w*\.)+)((?:[A-Z]\w*\.)*[A-Z]\w*)\.(?:\w+|\*)\s*;', s, flags=re.M):
        if m.group(1) == 'java.util.concurrent.' and m.group(2) == 'TimeUnit':
            u = 'using static Freenet.Compat.TimeUnit;'
        elif m.group(1).startswith('freenet.'):
            parts = m.group(2).split('.')
            parts = [p if not (p in _ifaces() and p not in _static_classes()) else 'I' + p for p in parts]
            u = 'using static %s.%s;' % (pkg2ns(m.group(1)), '.'.join(parts))
        else:
            continue
        if u not in _aliases: _aliases.append(u)
    for m in re.finditer(r'^import\s+(?!static)((?:[a-z]\w*\.)+)([A-Z]\w*)\.([A-Z]\w*);', s, flags=re.M):
        ns = pkg2ns(m.group(1))
        outer = ('I' + m.group(2)) if m.group(2) in _ifaces() else m.group(2)
        inner_n = ('I' + m.group(3)) if m.group(3) in _ifaces() else m.group(3)
        if m.group(1).startswith('freenet.') and (m.group(2), m.group(3)) not in (('Logger', 'LogLevel'),):
            _aliases.append('using %s = %s.%s.%s;' % (inner_n, ns, outer, inner_n))
    _pkg = re.search(r'^package\s+([\w.]+);', s, flags=re.M)
    _pkgdir = '/home/claude/java/fred-next/src/' + _pkg.group(1).replace('.', '/') if _pkg else None
    _qual = {}
    # an imported nested type that has the same name as a class of this package: C# finds the
    # package's class before a using alias, so qualify it fully
    for m in re.finditer(r'^import\s+(?!static)((?:[a-z]\w*\.)+)([A-Z]\w*)\.([A-Z]\w*);', s, flags=re.M):
        if _pkgdir and m.group(1).startswith('freenet.') and _os.path.exists(_pkgdir + '/' + m.group(3) + '.java'):
            _qual[m.group(3)] = '%s.%s.%s' % (pkg2ns(m.group(1)), m.group(2), m.group(3))
    # Java classes whose C# port has another name
    for jfull, csname in (('freenet.node.probe.Type', 'Freenet.Node.Probe.ProbeType'), ('freenet.node.probe.Error', 'Freenet.Node.Probe.ProbeError')):
        pkg, cls = jfull.rsplit('.', 1)
        if re.search(r'^import\s+' + re.escape(jfull) + r'\s*;', s, flags=re.M) or (_pkg and _pkg.group(1) == pkg):
            _qual[cls] = csname
    # explicit imports of a name that several freenet packages define: alias it, so the namespace
    # usings (J2CS_USINGS) don't make it ambiguous
    for m in re.finditer(r'^import\s+(?!static)(freenet\.(?:[a-z]\w*\.)+)([A-Z]\w*);', s, flags=re.M):
        if len(_java_index().get(m.group(2), ())) > 1 and m.group(2) not in _ifaces():
            _aliases.append('using %s = %s.%s;' % (m.group(2), pkg2ns(m.group(1)), m.group(2)))
    for m in re.finditer(r'^import\s+(?!static)((?:[a-z]\w*\.)+)([A-Z]\w*);', s, flags=re.M):
        if _pkgdir and m.group(1).startswith('freenet.') and _os.path.exists(_pkgdir + '/' + m.group(2) + '.java'):
            ns = pkg2ns(m.group(1))
            _qual[m.group(2)] = ns + '.' + m.group(2)
    # strip package/imports
    s = re.sub(r'^package [^;]+;\s*\n', '', s, flags=re.M)
    s = re.sub(r'^import [^;]+;\s*\n', '', s, flags=re.M)
    s = re.sub(r'@Override\s*\n?\s*', '/*@Override*/ ', s)
    s = re.sub(r'@SuppressWarnings\([^)]*\)\s*', '', s)
    s = re.sub(r'@Deprecated\s*', '', s)
    s = re.sub(r'\bthrows\s+[\w.]+(\s*,\s*[\w.]+)*\s*(?=[{;])', '', s)
    for kw in ['string','object','in','out','params','base','ref','lock','event','checked','decimal','operator','fixed','internal','as','delegate','implicit','explicit','namespace','readonly','sealed','sizeof','typeof','uint','ulong','ushort','unchecked','unsafe','using','virtual','override','bool','is','params','struct','foreach','yield']:
        s = re.sub(r'(?<![\w.@"])' + kw + r'\b', '@' + kw, s)
    s = re.sub(r'\b(\w+)\.class\b', r'typeof(\1)', s)
    s = re.sub(r'\bboolean\b', 'bool', s)
    s = re.sub(r'\bString\b', 'string', s)
    s = re.sub(r'(?<![\w.])Date\b(?!\s*\.)', 'JavaDate', s)
    s = re.sub(r'(?<![\w.])SimpleDateFormat\b', 'JavaDateFormat', s)
    s = re.sub(r'\bDoublyLinkedListImpl\.Item<[\w.]+>', 'DoublyLinkedListItem', s)
    s = re.sub(r'\.setTimeZone\(TimeZone\.getTimeZone\("(?:UTC|GMT)"\)\)', '.TimeZone = TimeZoneInfo.Utc', s)
    s = re.sub(r'(?<![\w.])Short\b(?=\s+\w|\s*>|\s*\[)', 'short', s)
    s = re.sub(r'(?<![\w.])(Integer|Long|Boolean|Double|Float|Byte|Short)\b(?=\s*[>,])', lambda m: {'Integer':'int','Long':'long','Boolean':'bool','Double':'double','Float':'float','Byte':'byte?','Short':'short'}[m.group(1)], s)
    s = re.sub(r'(\bimplements\b[^{]*?)(?<![\w.])Runnable\b', r'\1IRunnable', s)
    s = re.sub(r'\bObject\b', 'object', s)
    s = re.sub(r'\bInteger\b(?!\.)', 'int', s)
    s = re.sub(r'\bLong\b(?!\.)', 'long', s)
    s = re.sub(r'\bCharacter\b(?!\.)', 'char', s)
    s = re.sub(r'\bBoolean\b(?!\.)', 'bool', s)
    s = re.sub(r'\binstanceof\b', 'is', s)
    s = re.sub(r'\bstatic\s+((?:final\s+|abstract\s+)*)class\b', r'\1class', s)
    s = re.sub(r'\b(?:static\s+)?((?:public\s+|private\s+|protected\s+)?)static\s+(interface|enum)\b', r'\1\2', s)
    s = re.sub(r'\bfinal\s+class\b', 'class', s)
    s = re.sub(r'\b(?:private|protected)\s+((?:abstract\s+|final\s+)*)class\b', r'public \1class', s)
    s = re.sub(r'\b(?:private|protected)\s+(interface|enum)\b', r'public \1', s)
    s = re.sub(r'\bThrowable\b', 'Exception', s)
    s = re.sub(r'\.exists\(\)', '.JExists()', s)
    if not (_pkg and _pkg.group(1) == 'freenet.node'):
        s = re.sub(r'(?<![\w.])Node\.(?=[A-Za-z_])(?!Probe\b|UserAlerts\b|Stats\b|Diagnostics\b|Updater\b)', 'Freenet.Node.Node.', s)
    s = re.sub(r'\.toArray\(\s*new\s+([\w.]+)\s*\[[^\]]*\]\s*\)', r'.JToArray<\1>()', s)
    s = re.sub(r'\.toArray\((\w+)\)', '.toArray()', s)
    s = re.sub(r'(?<![\w.]Arrays)(?<!Collections)(?<!Arrays)\.sort\(', '.JSort(', s)
    s = re.sub(r'\.concat\(', '.JConcat(', s)
    s = re.sub(r'\.getClass\(\)', '.GetType()', s)
    s = re.sub(r'\bArrays\.sort\(', 'JavaArrays.Sort(', s)
    s = re.sub(r'\bCollections\.sort\(', 'JavaArrays.SortList(', s)
    s = re.sub(r'\bnew String\((\w+),\s*(?:StandardCharsets\.UTF_8|"UTF-8")\)', r'Encoding.UTF8.GetString(\1)', s)
    s = re.sub(r'\bnew String\((\w+),\s*(\w+),\s*(\w+),\s*(?:StandardCharsets\.UTF_8|"UTF-8")\)', r'Encoding.UTF8.GetString(\1, \2, \3)', s)
    s = re.sub(r'\b([A-Z]\w*(?:\.[A-Z]\w*)*)\.values\(\)', r'\1.Values()', s)
    s = re.sub(r'(?<![\w.])hashCode\(\)', 'GetHashCode()', s)
    s = re.sub(r'\bInterruptedException\b', 'ThreadInterruptedException', s)
    s = re.sub(r'\bStackTraceElement\b', 'System.Diagnostics.StackFrame', s)
    s = re.sub(r'\bnew FileInputStream\(', 'JavaIO.OpenRead(', s)
    s = re.sub(r'\bnew FileOutputStream\(', 'JavaIO.OpenWrite(', s)
    s = re.sub(r'\bnew BufferedOutputStream\(', 'new BufferedStream(', s)
    s = re.sub(r'(?<![\w.])(InputStream|OutputStream|FileInputStream|FileOutputStream|BufferedInputStream|BufferedOutputStream|DataOutputStream\b(?=\s+@?\w+\s*=\s*new\s+BufferedStream))\b(?=\s+@?\w)', 'Stream', s)
    s = re.sub(r'(?<![\w.])ArrayList\b(?!\s*<)', 'List<object>', s)
    s = re.sub(r'\bTarArchive(OutputStream|Entry)\b', r'Freenet.Compat.Tar.TarArchive\1', s)
    s = re.sub(r'(?<![\w.])(ZipOutputStream|ZipEntry)\b', r'Freenet.Compat.Zip.\1', s)
    s = re.sub(r'\.keySet\(\)\.iterator\(\)', '.KeysIterator()', s)
    s = re.sub(r'\.values\(\)\.iterator\(\)', '.ValuesIterator()', s)
    s = re.sub(r'\.entrySet\(\)\.iterator\(\)', '.iterator()', s)
    s = re.sub(r'(?<![\w.])(?:Map\.Entry|Entry)<', 'KeyValuePair<', s)
    s = re.sub(r'(?<![\w.])Iterator<', 'IRemovableIterator<', s)
    s = re.sub(r'\bSystem\.currentTimeMillis\(\)', 'Java.CurrentTimeMillis()', s)
    s = re.sub(r'\bSystem\.nanoTime\(\)', 'Java.NanoTime()', s)
    s = re.sub(r'\b(?:TimeUnit\.)?(MILLISECONDS|SECONDS|MINUTES|HOURS|DAYS)\.toMillis\(([^()]*)\)', lambda m: '((long)(%s) * %d)' % (m.group(2), {'MILLISECONDS': 1, 'SECONDS': 1000, 'MINUTES': 60000, 'HOURS': 3600000, 'DAYS': 86400000}[m.group(1)]), s)
    s = re.sub(r'\b(Long|Integer|Short|Byte|Double|Float)\.(MAX_VALUE|MIN_VALUE)\b', lambda m: {'Long': 'long', 'Integer': 'int', 'Short': 'short', 'Byte': 'sbyte', 'Double': 'double', 'Float': 'float'}[m.group(1)] + ('.MaxValue' if m.group(2) == 'MAX_VALUE' else '.MinValue'), s)
    s = re.sub(r'(?<![\w.])wait\(\)', 'Monitor.Wait(this)', s)
    s = re.sub(r'(?<![\w.])wait\(((?:[^()]|\((?:[^()]|\([^()]*\))*\))*)\)', r'Monitor.Wait(this, (int)Math.Min(int.MaxValue, \1))', s)
    s = re.sub(r'(?<![\w.])notifyAll\(\)', 'Monitor.PulseAll(this)', s)
    s = re.sub(r'(?<![\w.])notify\(\)', 'Monitor.Pulse(this)', s)
    s = re.sub(r'([\w.]+)\.wait\(\)', r'Monitor.Wait(\1)', s)
    s = re.sub(r'([\w.]+)\.wait\(((?:[^()]|\((?:[^()]|\([^()]*\))*\))*)\)', r'Monitor.Wait(\1, (int)Math.Min(int.MaxValue, \2))', s)
    s = re.sub(r'([\w.]+)\.notifyAll\(\)', r'Monitor.PulseAll(\1)', s)
    s = re.sub(r'([\w.]+)\.notify\(\)', r'Monitor.Pulse(\1)', s)
    s = re.sub(r'\binstanceof\s+HashMap\b(?!<)', 'instanceof IDictionary<string, object>', s)
    s = re.sub(r'\bextends\s+Thread\b', 'extends JavaThread', s)
    s = re.sub(r'\bfreenet\.((?:[a-z0-9]+\.)+)([A-Z]\w*)', lambda m: pkg2ns('freenet.' + m.group(1)) + '.' + m.group(2), s)
    s = re.sub(r'(?<![\w.])(?<!class )(?<!interface )(?<!enum )Node\b(?=\s+\w)(?!\s+(?:implements|extends)\b)', 'Freenet.Node.Node', s)
    s = re.sub(r'\b(public|protected|private|static|synchronized|abstract|internal)(\s+(?:static\s+|synchronized\s+)*)final\s+(?=[\w<>\[\], .?]+?\s+\w+\s*\()', r'\1\2', s)
    s = re.sub(r'(?m)^(\s*)final\s+(?=(?:public|protected|private|static|synchronized)\b[^=;]*\()', r'\1', s)
    s = re.sub(r'\bpublic\s+int\s+hashCode\s*\(\s*\)', 'public override int GetHashCode()', s)
    s = re.sub(r'\bpublic\s+boolean\s+equals\s*\(\s*(?:final\s+)?Object\s+(\w+)\s*\)', r'public override bool Equals(object \1)', s)
    s = re.sub(r'(implements|extends|,)\s*(?:java\.io\.)?Serializable\s*(?=[,{])', lambda m: '' if m.group(1) == ',' else m.group(1) + ' __DROP__', s)
    s = re.sub(r',\s*(?:java\.io\.)?Serializable\b', '', s)
    s = re.sub(r'\bimplements\s+__DROP__\s*,\s*', 'implements ', s)
    s = re.sub(r'\b(?:implements|extends)\s+__DROP__\s*', '', s)
    s = re.sub(r',\s*Cloneable\b', '', s)
    s = re.sub(r'\bimplements\s+Cloneable\s*,\s*', 'implements ', s)
    s = re.sub(r'\bimplements\s+Cloneable\b\s*', '', s)
    s = re.sub(r'\bComparable<', 'IComparable<', s)
    s = re.sub(r'(?<![\w.])(?<!class )(?<!interface )Config\b(?=\s+\w)(?!\s+(?:implements|extends)\b)', 'Freenet.Config.Config', s)
    s = re.sub(r'(?<![\w.])File\b(?=\s+\w|\s*\[|\s*\()', 'FileInfo', s)
    s = re.sub(r'\bnew (?:TreeMap|TreeSet|WeakHashMap)<', lambda m: m.group(0).replace('new ', 'new Java'), s)
    s = re.sub(r'(?<![\w.])(TreeMap|TreeSet|WeakHashMap)<', r'Java\1<', s)
    s = re.sub(r'(?<![\w.])(?<!Array)(?<!Linked)List<', 'IList<', s)
    s = re.sub(r'\bfinal static\b', 'static readonly', s)
    s = re.sub(r'\bstatic final\b', 'static readonly', s)
    s = re.sub(r'\bprivate final\b', 'private readonly', s)
    s = re.sub(r'\bprotected final\b', 'protected readonly', s)
    s = re.sub(r'\bpublic final\b', 'public readonly', s)
    s = re.sub(r'([(,]\s?)final\s+', r'\1', s)
    s = re.sub(r'^(\s*)final\s+', r'\1', s, flags=re.M)
    s = re.sub(r'\bnew HashMap<', 'new JavaHashMap<', s)
    s = re.sub(r'(?<!Java)\bHashMap<', 'IDictionary<', s)
    s = re.sub(r'\bMap<', 'IDictionary<', s)
    s = re.sub(r'\bArrayList<', 'List<', s)
    s = re.sub(r'\b(?:LinkedList|ArrayDeque|Deque)<', 'JavaLinkedList<', s)
    s = re.sub(r'\bLinkedHashSet<', 'JavaLinkedHashSet<', s)
    s = re.sub(r'\bEnumMap<', 'JavaEnumMap<', s)
    s = re.sub(r'\bComparator<', 'IComparer<', s)
    s = re.sub(r'\bSecureRandom\b', 'JavaSecureRandom', s)
    s = re.sub(r'\bShort\.parseShort\(', 'Java.ParseShort(', s)
    s = re.sub(r'\bnew IList<', 'new List<', s)
    s = re.sub(r'\bHashSet<', 'HashSet<', s)
    s = re.sub(r'\bSet<', 'ISet<', s)
    s = re.sub(r'\bCollection<', 'ICollection<', s)
    s = re.sub(r'\b(?:List|IList)<\?\s*extends\s+([\w.]+)>', r'IReadOnlyList<\1>', s)
    s = re.sub(r'<\?\s*extends\s+([\w.]+)>', r'<\1>', s)
    s = re.sub(r'<\?>', '<object>', s)
    # for-each
    s = re.sub(r'for\s*\(\s*(?:final\s+)?([\w.<>\[\], ]+?)\s+(@?\w+)\s*:\s*', r'foreach (\1 \2 in ', s)
    # arity-dependent Java collection names: one-argument calls keep Java semantics via J* helpers
    def _arity_fix(src, name, one):
        out = []; i = 0
        rx = re.compile(r'\.' + name + r'\(')
        while True:
            m = rx.search(src, i)
            if not m: out.append(src[i:]); break
            j = m.end(); d = 1; commas = 0; empty = True
            while j < len(src) and d:
                c = src[j]
                if c in '([{': d += 1
                elif c in ')]}': d -= 1
                elif c == ',' and d == 1: commas += 1
                if d and not c.isspace(): empty = False
                j += 1
            n = 0 if empty else commas + 1
            rep = '.' + (one if n == 1 else name[0].upper() + name[1:]) + '('
            out.append(src[i:m.start()] + rep); i = m.end()
        return ''.join(out)
    s = _arity_fix(s, 'get', 'JGet')
    s = _arity_fix(s, 'remove', 'JRemove')
    s = re.sub(r'\.toArray\(new [\w<>.]+\[[^\[\];]*\]\)', '.toArray()', s)
    s = re.sub(r'\bnew Random\(', 'new JavaRandom(', s)
    s = re.sub(r'(?<![\w.])Random\b(?=\s+\w)', 'JavaRandom', s)
    s = re.sub(r'(?<![\w.])HashMap\b(?!\s*<)', 'IDictionary<string, object>', s)
    # string/collection methods -> compat
    rep = {
        r'\.length\(\)': '.Length',
        r'\.size\(\)': '.Size()',
        r'\.charAt\(': '.JCharAt(',
        r'\.substring\(': '.JSubstring(',
        r'\.equals\(': '.JEquals(',
        r'\.equalsIgnoreCase\(': '.JEqualsIgnoreCase(',
        r'\.toLowerCase\(\)': '.JToLowerCase()',
        r'\.toUpperCase\(\)': '.JToUpperCase()',
        r'\.trim\(\)': '.JTrim()',
        r'\.indexOf\(': '.JIndexOf(',
        r'\.lastIndexOf\(': '.JLastIndexOf(',
        r'\.startsWith\(': '.JStartsWith(',
        r'\.endsWith\(': '.JEndsWith(',
        r'\.contains\(': '.JContains(',
        r'\.containsKey\(': '.ContainsKey(',
        r'\.split\(': '.JSplit(',
        r'\.matches\(': '.JMatches(',
        r'\.replaceAll\(': '.JReplaceAll(',
        r'\.replaceFirst\(': '.JReplaceFirst(',
        r'\.replace\(': '.JReplace(',
        r'\.isEmpty\(\)': '.JIsEmpty()',
        r'\.toCharArray\(\)': '.ToCharArray()',
        r'\.toString\(\)': '.ToString()',
        r'\.hashCode\(\)': '.GetHashCode()',
        r'\.append\(': '.Append(',
        r'\.add\(': '.JAdd(',
        r'\.addAll\(': '.JAddAll(',
        r'\.get\(': '.JGet(',
        r'\.put\(': '.JPut(',
        r'\.remove\(': '.JRemove(',
        r'\.clear\(\)': '.Clear()',
        r'\.keySet\(\)': '.Keys',
        r'\.values\(\)': '.Values',
        r'\.compareTo\(': '.JCompareTo(',
        r'\.setLength\(': '.JSetLength(',
        r'\.insert\(': '.Insert(',
        r'\.deleteCharAt\(': '.JDeleteCharAt(',
        r'\.reverse\(\)': '.JReverse()',
        r'\.write\(': '.Write(',
        r'\.read\(': '.JRead(',
        r'\.flush\(\)': '.Flush()',
        r'\.close\(\)': '.Close()',
        r'\.codePointAt\(': '.JCodePointAt(',
    }
    for k, v in rep.items():
        s = re.sub(k, v, s)
    s = re.sub(r'\bCharacter\.isDigit\(', 'char.IsDigit(', s)
    s = re.sub(r'\bCharacter\.isLetter\(', 'JavaChar.IsLetter(', s)
    s = re.sub(r'\bCharacter\.isLetterOrDigit\(', 'JavaChar.IsLetterOrDigit(', s)
    s = re.sub(r'\bCharacter\.isWhitespace\(', 'JavaChar.IsWhitespace(', s)
    s = re.sub(r'\bCharacter\.', 'JavaChar.', s)
    s = re.sub(r'\bInteger\.parseInt\(', 'JavaNum.ParseInt(', s)
    s = re.sub(r'\bInteger\.toHexString\(', 'JavaNum.ToHexString(', s)
    s = re.sub(r'\bInteger\.', 'JavaNum.', s)
    s = re.sub(r'\bDouble\.parseDouble\(', 'JavaNum.ParseDouble(', s)
    s = re.sub(r'\bFloat\.parseFloat\(', 'JavaNum.ParseFloat(', s)
    s = re.sub(r'\bLong\.parseLong\(', 'JavaNum.ParseLong(', s)
    s = re.sub(r'\b(?:Double|Long|Float|Short|Byte)\.compare\(', 'JavaNum.Compare(', s)
    s = re.sub(r'\bBoolean\.parseBoolean\(', 'JavaNum.ParseBoolean(', s)
    s = re.sub(r'\bLong\.signum\(', 'JavaNum.Signum(', s)
    s = re.sub(r'\bnew [Ss]tring\(\)', '""', s)
    s = re.sub(r'\(byte\)\s*-\s*(\d+)\b', r'unchecked((byte)-\1)', s)
    s = re.sub(r'(?<![\w.])SortedMap<', 'JavaTreeMap<', s)
    s = re.sub(r'\bString\.valueOf\(|\bstring\.valueOf\(', 'JavaString.ValueOf(', s)
    s = re.sub(r'\bstring\.format\(', 'JavaString.Format(', s)
    s = re.sub(r'\bSystem\.arraycopy\(', 'Array.Copy(', s)
    s = re.sub(r'\bLogger\.minor\(', 'Logger.Minor(', s)
    s = re.sub(r'\bLogger\.normal\(', 'Logger.Normal(', s)
    s = re.sub(r'\bLogger\.error\(', 'Logger.Error(', s)
    s = re.sub(r'\bLogger\.warning\(', 'Logger.Warning(', s)
    s = re.sub(r'\bLogger\.debug\(', 'Logger.Debug(', s)
    s = re.sub(r'\bLogger\.shouldLog\(LogLevel\.(\w+)', r'Logger.ShouldLog(LogLevel.\1', s)
    s = re.sub(r'\bLogger\.registerClass\((?:[^()]|\([^()]*\))*\);', '', s)
    s = re.sub(r'\bNodeL10n\.getBase\(\)\.getString\(', 'NodeL10n.GetBase().GetString(', s)
    s = re.sub(r'\bHTMLEncoder\.encode\(', 'HTMLEncoder.Encode(', s)
    s = re.sub(r'\bnew StringBuilder\(\)', 'new StringBuilder()', s)
    s = re.sub(r'(?<!\bthis)\.length\b(?!\()', '.Length', s)
    s = re.sub(r'\bextends\s+([\w.<>, ]+?)\s+implements\b', r'extends \1,', s)
    s = re.sub(r'\bextends\b', ':', s)
    s = re.sub(r'\bimplements\b', ':', s)
    s = re.sub(r'\bnull\s*!=', 'null !=', s)
    s = re.sub(r'\bArrays\.asList\(', 'JavaArrays.AsList(', s)
    s = re.sub(r'\bPattern\.compile\(', 'JavaPattern.Compile(', s)
    s = re.sub(r'\bPattern\.(CASE_INSENSITIVE|DOTALL|MULTILINE|UNICODE_CASE)', r'JavaPattern.\1', s)
    s = re.sub(r'\bPattern\b', 'JavaPattern', s)
    s = re.sub(r'\bMatcher\b', 'JavaMatcher', s)
    s = re.sub(r'\.matcher\(', '.Matcher(', s)
    s = re.sub(r'\.find\(\)', '.Find()', s)
    s = re.sub(r'\.group\(', '.Group(', s)
    s = re.sub(r'\.start\(\)', '.Start()', s)
    s = re.sub(r'\.end\(\)', '.End()', s)
    s = re.sub(r'\.toArray\(new [\w<>]+\[0\]\)', '.ToArray()', s)
    s = re.sub(r'\.toArray\(new [\w<>]+\[\]\s*\{\s*\}\)', '.ToArray()', s)
    s = re.sub(r'\.toArray\(new [\w<>]+\[[^\]]+\]\)', '.ToArray()', s)
    for a, b in [('FilterCallback','IFilterCallback'),('FoundURICallback','IFoundURICallback'),('TagReplacerCallback','ITagReplacerCallback'),
                 ('URIProcessor','IURIProcessor'),('LinkFilterExceptionProvider','ILinkFilterExceptionProvider'),('ContentDataFilter','IContentDataFilter'),
                 ('CharsetExtractor','ICharsetExtractor'),('Bucket','IBucket'),('BucketFactory','IBucketFactory'),('InputStream','Stream'),('OutputStream','Stream'),
                 ('Reader','TextReader'),('Writer','TextWriter'),('URI','JavaURI'),('Iterator','IEnumerator')]:
        s = re.sub(r'(?<![\w.])' + a + r'\b(?=\s*[\w<>\[\]]+\s*[=;,)(]|\s*\w)', b, s)
    s = re.sub(r'\bnew URI\(', 'new JavaURI(', s)
    s = re.sub(r'\b(JavaChar|JavaNum)\.([a-z])', lambda m: m.group(1) + '.' + m.group(2).upper(), s)
    s = re.sub(r'\bDouble\.isNaN\(', 'double.IsNaN(', s)
    s = re.sub(r'\bDouble\.isInfinite\(', 'double.IsInfinity(', s)
    s = re.sub(r'\bCollections\.addAll\(', 'JavaArrays.AddAll(', s)
    s = re.sub(r'\bCollections\.unmodifiableSet\(', 'JavaArrays.Unmodifiable(', s)
    s = re.sub(r'\bCollections\.unmodifiableMap\(', 'JavaArrays.UnmodifiableMap(', s)
    s = re.sub(r'\bCollections\.unmodifiableList\(', 'JavaArrays.UnmodifiableList(', s)
    s = re.sub(r'\bCollections\.emptyList\(\)', 'new List<object>()', s)
    s = re.sub(r'\bsynchronized\s*\(', 'lock (', s)
    s = re.sub(r'(?m)^(\s*)((?:/\*@Override\*/ )?)((?:(?:public|private|protected|static|final|abstract)\s+)*)synchronized\s+((?:(?:public|private|protected|static|final)\s+)*)', r'\1[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)] \2\3\4', s)
    s = re.sub(r'(?m)^\s*(?:private |public |protected )?static (?:final|readonly) long serialVersionUID\s*=\s*-?\d+L;\s*\n', '', s)
    s = re.sub(r'\btransient\s+', '', s)
    s = re.sub(r'\bvolatile\s+(?=(?:long|double)\b)', '', s)
    s = re.sub(r'\b(\w+)\s+(\w+)\[\]\s*(=|;|,|\))', r'\1[] \2\3', s)
    s = re.sub(r'\btry\s*\(', 'using (', s)
    s = re.sub(r'\.getMessage\(\)', '.Message', s)
    s = re.sub(r'\.getLocalizedMessage\(\)', '.Message', s)
    s = re.sub(r'\.delete\(', '.JDelete(', s)
    s = re.sub(r'\.set\(', '.JSet(', s)
    s = re.sub(r'\.subList\(', '.JSubList(', s)
    s = re.sub(r'\.entrySet\(\)', '', s)
    s = re.sub(r'\bArrays\.copyOfRange\(', 'JavaArrays.CopyOfRange(', s)
    s = re.sub(r'\bArrays\.copyOf\(', 'JavaArrays.CopyOf(', s)
    s = re.sub(r'\bArrays\.equals\(', 'JavaArrays.Equals(', s)
    s = re.sub(r'\bArrays\.fill\(', 'Array.Fill(', s)
    s = re.sub(r'\bMath\.([a-z])', lambda m: 'Math.' + m.group(1).upper(), s)
    s = re.sub(r'\.([a-z])(\w*)\(', lambda m: '.' + m.group(1).upper() + m.group(2) + '(', s)
    s = re.sub(r'\bnew InputStreamReader\(', 'JavaCharsets.NewReader(', s)
    s = re.sub(r'\bnew OutputStreamWriter\(', 'JavaCharsets.NewWriter(', s)
    s = re.sub(r'\bnew Buffered(?:Reader|Writer)\(((?:[^()]|\((?:[^()]|\([^()]*\))*\))*?),\s*\d+\)', r'\1', s)
    s = re.sub(r'\bnew BufferedReader\(((?:[^()]|\((?:[^()]|\([^()]*\))*\))*?)\)', r'\1', s)
    s = re.sub(r'\b(InputStreamReader|BufferedReader)\b', 'TextReader', s)
    s = re.sub(r'\b(OutputStreamWriter|BufferedWriter|NullWriter)\b(?!\()', 'TextWriter', s)
    s = re.sub(r'\bnew NullWriter\(\)', 'TextWriter.Null', s)
    s = re.sub(r'\bByteArrayInputStream\b', 'MemoryStream', s)
    s = re.sub(r'\bCharset\.isSupported\(', 'JavaCharsets.IsSupported(', s)
    s = re.sub(r'\bfreenet\.support\.URLEncoder\.', 'Freenet.Support.URLEncoder.', s)
    s = re.sub(r'\bfreenet\.support\.io\.FileUtil\.', 'FileUtil.', s)
    s = re.sub(r'\b(?:Map\.)?Entry<', 'KeyValuePair<', s)
    s = re.sub(r'([\w.]+)<([^<>]+(?:<[^<>]+>)?)> (\w+)\s*=\s*new (\w+)<>\(', r'\1<\2> \3 = new \4<\2>(', s)
    s = re.sub(r'\bnew StringTokenizer\(', 'new JavaStringTokenizer(', s)
    s = re.sub(r'\bStringTokenizer\b', 'JavaStringTokenizer', s)
    s = re.sub(r'\bStandardCharsets\.UTF_8\b', 'Encoding.UTF8', s)
    s = re.sub(r'\bStandardCharsets\.US_ASCII\b', 'Encoding.ASCII', s)
    s = re.sub(r'\bStandardCharsets\.ISO_8859_1\b', 'Encoding.Latin1', s)
    s = re.sub(r'\bArrays\.JEquals\(', 'JavaArrays.Equals(', s)
    s = re.sub(r'\.GetBytes\(Encoding\.UTF8\)', '.JGetBytesUtf8()', s)
    s = re.sub(r'\b(StaticToadlet|ExternalLinkToadlet|ToadletContextImpl)\.', r'Freenet.Clients.Http.\1.', s)
    s = re.sub(r'\bnew ParseException\(', 'new JavaParseException(', s)
    s = re.sub(r'\bParseException\b', 'FormatException', s)
    _ifs = _ifaces()
    s = re.sub(r'\b([A-Z]\w*)\.([A-Z]\w*)\b(?!\s*\()', lambda m: m.group(1) + '.' + ('I' + m.group(2) if m.group(2) in _ifs and m.group(2) not in ('Runnable',) and m.group(2) not in set(re.findall(r'\b(?:class|enum)\s+([A-Z]\w*)', s)) and not m.group(2).isupper() else m.group(2)), s)
    # classes declared in this file are classes here, whatever hand-written interface shares the name
    _own_classes = set(re.findall(r'\b(?:class|enum)\s+([A-Z]\w*)', s))
    for name in sorted(_ifaces(), key=len, reverse=True):
        if name in ('Runnable',) or name in _own_classes: continue
        s = re.sub(r'(?<![\w.])' + name + r'\b(?!\s*\()', 'I' + name, s)
    _st = _static_classes()
    s = re.sub(r'(?<![\w.])I([A-Z]\w*)\.([A-Z][A-Z_0-9]+)\b(?!\s*\()', lambda m: (m.group(1) if m.group(1) in _st else 'I' + m.group(1)) + '.' + m.group(2), s)
    extra = ''.join('using %s;\n' % u for u in _os.environ.get('J2CS_USINGS', '').split(',') if u)
    _have = set(a.split()[1] for a in _aliases)
    extra += ''.join(a + '\n' for a in _aliases)
    extra += ''.join('using %s;\n' % a for a in [
        'CompatibilityMode = Freenet.Client.InsertContext.CompatibilityMode' if not (_pkgdir and _os.path.exists(_pkgdir + '/CompatibilityMode.java') and not re.search(r'^import\s+freenet\.client\.InsertContext\.CompatibilityMode;', src, flags=re.M)) else 'X__none = X__none',
        'Version = Freenet.Node.Version' if re.search(r'(?<![\w.])Version\.', s) else 'X__none = X__none',
        'ARCHIVE_TYPE = Freenet.Client.ArchiveManager.ARCHIVE_TYPE',
        'COMPRESSOR_TYPE = Freenet.Support.Compress.ICompressor.COMPRESSOR_TYPE',
        'FetchExceptionMode = Freenet.Client.FetchException.FetchExceptionMode',
        'InsertExceptionMode = Freenet.Client.InsertException.InsertExceptionMode',
        'DocumentType = Freenet.Client.Metadata.DocumentType'] if a.split()[0] not in _have and re.search(r'\b' + a.split()[0] + r'\b', s))
    if False: extra += 'using CompatibilityMode = Freenet.Client.InsertContext.CompatibilityMode;\nusing ARCHIVE_TYPE = Freenet.Client.ArchiveManager.ARCHIVE_TYPE;\nusing COMPRESSOR_TYPE = Freenet.Support.Compress.ICompressor.COMPRESSOR_TYPE;\n' if 'CompatibilityMode' in s or 'ARCHIVE_TYPE' in s or 'COMPRESSOR_TYPE' in s else ''
    head = extra + 'using System.Text;\nusing Freenet.Compat;\nusing Freenet.Support.IO;\nusing Freenet.L10n;\nusing Freenet.Support;\n\nnamespace %s;\n\n' % namespace
    s = s.replace('\x01IS\x01', 'is').replace('\x02PARAMS\x02', 'params').replace('\x03USING\x03', 'using')
    s = re.sub(r'\b(public|private|protected|internal|static)(\s+(?:static\s+|volatile\s+)*)final\s+', r'\1\2readonly ', s)
    s = re.sub(r'(?<![\w.])final\s+(?=[\w<>\[\],.]+\s+\w+\s*[=;:,)])', '', s)
    s = re.sub(r'\.(ref|out|in|object|string|base|event|operator|params|internal|lock|checked|fixed|decimal|delegate|implicit|explicit|unsafe|extern|sizeof|typeof|stackalloc|readonly|override|virtual|namespace|struct|sbyte|ushort|uint|ulong|foreach|as|is)\b(?!\s*\()', r'.@\1', s)
    s = re.sub(r'(?m)^(\s*(?:(?:public|private|protected|internal|abstract|static|sealed|final)\s+)*)(class|interface)\s', r'\1partial \2 ', s)
    s = re.sub(r'(?m)^([ \t]+)((?:(?:abstract|static|sealed)\s+)*)partial\s+(class|interface)\b', r'\1public \2partial \3', s)
    s = re.sub(r'\bwhere (\w+) : (I[A-Z]\w*)', r'where \1 : class, \2', s)
    s = re.sub(r'(?<![\w.])(?<!@)protected\s+(?!internal)', 'protected internal ', s)
    for name, q in _qual.items():
        s = re.sub(r'(?<![\w.])' + name + r'\b', q, s)
    return head + restore(s, lits)

if __name__ == '__main__':
    print(translate(open(sys.argv[1]).read(), sys.argv[2]))
