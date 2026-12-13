"""Give translated C# methods Java's dispatch: 'override' when a base class (anywhere in the
project) has a virtual/abstract/override member with the same name and arity, otherwise
'virtual' for non-private instance methods. usage: virt.py <project-dir> <files...>"""
import re, sys, os, glob
sys.path.insert(0, '/home/claude/tools')
from j2cs import protect, restore

CLS = re.compile(r'\b(class|interface|struct|record)\s+(\w+)\s*(<[^{;]*?>)?\s*(?:\(([^)]*)\))?\s*(?::\s*([^{;]+?))?\s*(?:where [^{]*)?\{')
MODS = r'(?:(?:public|private|protected|internal|static|virtual|override|abstract|sealed|new|extern|unsafe|async|readonly|partial)[ \t]+)*'
METH = re.compile(r'(?m)^([ \t]*)((?:\[[^\]\n]*\][ \t]*)*)(' + MODS + r')([\w.]+(?:<[^()\n;{}=]*>)?(?:\[,*\])*\??)[ \t]+(\w+)[ \t]*(<[\w<>,.?\[\] ]*>)?[ \t]*\(')

def ptypes(params):
    p = params.strip()
    if not p: return ()
    out = []; d = 0; cur = ''
    for c in p:
        if c in '<([{': d += 1
        elif c in '>)]}': d -= 1
        if c == ',' and d == 0: out.append(cur); cur = ''; continue
        cur += c
    out.append(cur)
    res = []
    for q in out:
        q = q.split('=')[0].strip()
        q = re.sub(r'^\s*\[[^\]]+\]\s*(?=\w)', '', q)  # attributes
        q = re.sub(r'^(this|ref|out|in|params)\s+', '', q)
        q = re.sub(r'<.*>', '', q)
        toks = q.replace('?', ' ').split()
        t = toks[0] if len(toks) > 1 else (toks[0] if toks else '')
        if '[' in q: t += '[]'
        t = t.split('.')[-1]
        if t in ('IList', 'List'): t = 'IList'
        if t in ('IDictionary', 'Dictionary'): t = 'IDictionary'
        res.append(t)
    return tuple(res)

def sig_eq(base, mine):
    if len(base) != len(mine): return False
    for b, m in zip(base, mine):
        if b == m: continue
        if re.fullmatch(r'[A-Z]\d?', b.rstrip('[]')): continue   # a type parameter of the base
        return False
    return True

def arity(params):
    p = params.strip()
    if not p: return 0
    d = 0; n = 1
    for c in p:
        if c in '<([{': d += 1
        elif c in '>)]}': d -= 1
        elif c == ',' and d == 0: n += 1
    return n

def match(s, i, o, c):
    d = 0
    while i < len(s):
        if s[i] == o: d += 1
        elif s[i] == c:
            d -= 1
            if d == 0: return i
        i += 1
    return len(s) - 1

def scan(text):
    s, _ = protect(text)
    return scan_prot(s)

def scan_prot(s):
    """(classname, kind, bases[list], [(name, arity, mods, start, type)]) on protected text"""
    out = []
    for m in CLS.finditer(s):
        b = m.end() - 1
        e = match(s, b, '{', '}')
        bases = [x.strip() for x in re.split(r',(?![^<]*>)', m.group(5) or '') if x.strip()]
        bases = [re.sub(r'<.*', '', x).split('.')[-1] for x in bases]
        body = s[b+1:e]
        # blank nested types
        meths = []
        depth = 0; i = 0
        # find methods at depth 0 of body
        masked = list(body)
        for nm in CLS.finditer(body):
            nb = nm.end() - 1
            ne = match(body, nb, '{', '}')
            for k in range(nm.start(), ne + 1):
                if masked[k] != '\n': masked[k] = ' '
        mb = ''.join(masked)
        # depth map
        dep = [0] * (len(mb) + 1); d = 0
        for k, ch in enumerate(mb):
            dep[k] = d
            if ch == '{': d += 1
            elif ch == '}': d -= 1
        for mm in METH.finditer(mb):
            if dep[mm.start(3) if mm.group(3) else mm.start(4)] != 0: continue
            typ = mm.group(4).strip()
            if typ in ('return', 'new', 'else', 'throw', 'await', 'case', 'goto', 'using', 'lock', 'if', 'while', 'for', 'foreach', 'switch', 'catch'): continue
            name = mm.group(5)
            if name in ('if', 'while', 'for', 'foreach', 'switch', 'catch', 'lock', 'using', 'return'): continue
            if not typ.split() or typ.split()[-1] in ('operator',) or name == m.group(2): continue
            po = mm.end() - 1
            pc = match(mb, po, '(', ')')
            rest = mb[pc+1:pc+40].lstrip()
            if not (rest.startswith('{') or rest.startswith(';') or rest.startswith('=>') or rest.startswith('where')): continue
            meths.append((name, ptypes(mb[po+1:pc]), mm.group(3).split(), b + 1 + mm.start(3) if mm.group(3) else b + 1 + mm.start(4), typ))
        out.append((m.group(2), m.group(1), bases, meths))
    return out

def main():
    proj = sys.argv[1]; files = sys.argv[2:]
    fileset = set(os.path.abspath(f) for f in files)
    info = {}   # class -> (kind, bases, meths)
    for p in glob.glob(proj + '/**/*.cs', recursive=True):
        if '/obj/' in p or '/bin/' in p: continue
        if os.environ.get('VIRT_SKIP') and os.environ['VIRT_SKIP'] in p: continue
        for c in scan(open(p, errors='ignore').read()):
            info.setdefault(c[0], c[1:])
    translated = set()
    for f in files:
        for c in scan(open(f).read()):
            info[c[0]] = c[1:]
            translated.add(c[0])
    def base_class(cls):
        k = info.get(cls)
        if not k or k[0] != 'class': return None
        for b in k[1][:1]:
            if b in info and info[b][0] == 'class': return b
        return None
    def base_virtual(cls, name, ar, seen=None):
        b = base_class(cls)
        while b:
            for (n, a, mods, _, _) in info[b][2]:
                if n == name and sig_eq(a, ar) and ('virtual' in mods or 'abstract' in mods or 'override' in mods or
                        (b in translated and 'static' not in mods and 'private' not in mods)):
                    acc = [x for x in mods if x in ('public', 'protected', 'internal', 'private')]
                    if b in translated:
                        higher = base_virtual(b, name, ar)
                        if higher: return higher
                    return acc or ['private']
            b = base_class(b)
        return False
    for f in files:
        text, lits = protect(open(f).read())
        edits = []
        for cls, kind, bases, meths in scan_prot(text):
            if kind != 'class': continue
            for (n, a, mods, pos, typ) in meths:
                if 'static' in mods or 'private' in mods and not base_virtual(cls, n, a): continue
                if n in ('ToString', 'Equals', 'GetHashCode', 'Finalize'):
                    want = 'override' if n != 'Finalize' else None
                    if n == 'Equals' and a != 1: want = None
                    if n != 'Equals' and a != 0: want = None
                else:
                    want = 'override' if base_virtual(cls, n, a) else ('virtual' if 'abstract' not in mods else None)
                newmods = [x for x in mods if x not in ('virtual', 'override', 'new', 'sealed')]
                if 'abstract' in mods and want == 'override': newmods = [x for x in newmods] ; want = 'override'
                if want == 'virtual' and 'abstract' in mods: want = None
                if want == 'override':
                    bacc = base_virtual(cls, n, a) if n not in ('ToString', 'Equals', 'GetHashCode') else ['public']
                    newmods = [x for x in newmods if x not in ('public', 'protected', 'internal', 'private')]
                    newmods = list(bacc) + newmods
                    newmods.append(want)
                elif want:
                    if 'private' in newmods:
                        newmods = ['protected' if x == 'private' else x for x in newmods]
                    newmods.append(want)
                if not any(x in newmods for x in ('public', 'protected', 'internal', 'private')) and want:
                    newmods.insert(0, 'internal')
                old = ' '.join(mods)
                new = ' '.join(newmods)
                if old != new:
                    edits.append((pos, len(text[pos:]) - len(text[pos:].lstrip()) if False else 0, old, new))
        # apply from end
        s = text
        for pos, _, old, new in sorted(edits, key=lambda e: -e[0]):
            seg = s[pos:pos + len(old) + 1]
            if old and s.startswith(old, pos):
                s = s[:pos] + new + s[pos + len(old):]
            elif not old:
                s = s[:pos] + new + ' ' + s[pos:]
        open(f, 'w').write(restore(s, lits))

if __name__ == "__main__":
    main()
