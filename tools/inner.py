"""Java non-static inner classes -> explicit 'outer' references (on Java source, before j2cs).
Adds an 'outer' field and constructor parameter, qualifies unqualified uses of enclosing-instance
members with outer., rewrites Outer.this and new Inner(...)."""
import re, os, glob, sys
sys.path.insert(0, os.path.dirname(__file__))
from j2cs import protect, restore

SRC = '/home/claude/java/fred-next/src'
_index = None
def java_index():
    global _index
    if _index is None:
        _index = {}
        for p in glob.glob(SRC + '/**/*.java', recursive=True):
            _index.setdefault(os.path.basename(p)[:-5], []).append(p)
    return _index

KW = set('''abstract assert boolean break byte case catch char class const continue default do double else enum extends
final finally float for goto if implements import instanceof int interface long native new package private protected public
return short static strictfp super switch synchronized this throw throws transient try void volatile while true false null var
String Object'''.split())

def match(s, i, o='{', c='}'):
    d = 0
    while i < len(s):
        if s[i] == o: d += 1
        elif s[i] == c:
            d -= 1
            if d == 0: return i
        i += 1
    raise ValueError('unbalanced')

class Node:
    def __init__(self, name, start, bstart, bend, static, kind, ext, parent):
        self.name, self.start, self.bstart, self.bend = name, start, bstart, bend
        self.static, self.kind, self.ext, self.parent = static, kind, ext, parent
        self.children = []
        self.inst = set(); self.stat = set(); self.ctors = []
    @property
    def inner(self):
        return self.parent is not None and not self.static and self.kind == 'class'

DECL = re.compile(r'((?:(?:public|private|protected|static|final|abstract|strictfp)\s+)*)(class|interface|enum)\s+(\w+)(\s*<[^{]*?>)?([^{;]*)\{')

def parse(s):
    roots = []
    nodes = []
    for m in DECL.finditer(s):
        # skip "new X() {" anonymous and occurrences in expressions
        pre = s[max(0, m.start()-1):m.start()]
        if pre and (pre.isalnum() or pre == '_' or pre == '.'): continue
        b = m.end() - 1
        e = match(s, b)
        ext = None
        em = re.search(r'\bextends\s+([\w.]+)', m.group(5))
        if em and m.group(2) == 'class': ext = em.group(1).split('.')[-1]
        n = Node(m.group(3), m.start(), b, e, 'static' in m.group(1), m.group(2), ext, None)
        nodes.append(n)
    # nesting by span
    for n in nodes:
        par = None
        for p in nodes:
            if p is not n and p.bstart < n.start and n.bend < p.bend:
                if par is None or p.bstart > par.bstart: par = p
        n.parent = par
        if par: par.children.append(n)
        else: roots.append(n)
    # interfaces' and enums' nested types are static; a class nested in an interface is static
    for n in nodes:
        if n.parent and n.parent.kind in ('interface',): n.static = True
    # only treat classes inside a class body (not inside methods) as members: check depth
    for n in nodes:
        if n.parent:
            seg = s[n.parent.bstart+1:n.start]
            # remove child class bodies inside seg
            depth = 0
            for ch in seg:
                if ch == '{': depth += 1
                elif ch == '}': depth -= 1
            if depth != 0:
                n.local = True
            else:
                n.local = False
        else:
            n.local = False
    for n in nodes: members(s, n)
    return roots, nodes

def own_text(s, n):
    """Body text of n with nested class bodies blanked (same length)."""
    body = list(s[n.bstart+1:n.bend])
    for c in n.children:
        for k in range(c.start - n.bstart - 1, c.bend - n.bstart):
            if body[k] != '\n': body[k] = ' '
    return ''.join(body)

def members(s, n):
    t = own_text(s, n)
    i = 0; L = len(t); chunk_start = 0
    while i < L:
        ch = t[i]
        if ch == '{' or ch == ';':
            head = t[chunk_start:i]
            if ch == '{':
                j = match(t, i)
            else:
                j = i
            h = ' '.join(head.split())
            h = re.sub(r'@\w+(\([^)]*\))?\s*', '', h)
            static = re.search(r'\bstatic\b', h) is not None
            mm = re.search(r'(\w+)\s*\([^()]*(?:\([^()]*\)[^()]*)*\)\s*(?:throws [\w., ]+)?\s*$', h)
            if h.strip() == '' or h.strip() == 'static':
                pass
            elif mm and '=' not in h.split('(')[0]:
                name = mm.group(1)
                if name == n.name:
                    n.ctors.append(chunk_start)
                elif name not in KW:
                    (n.stat if static else n.inst).add(name)
            else:
                decl = re.split(r'=', h)[0] if ch == ';' else h
                # field declarators: names before '=' or ',' at top level
                for part in split_top(h if ch == ';' else ''):
                    pm = re.search(r'(\w+)\s*(?:\[\s*\])*\s*(?:=.*)?$', part.split('=')[0].strip() + ('' ))
                    if pm and pm.group(1) not in KW:
                        (n.stat if static else n.inst).add(pm.group(1))
            i = j + 1; chunk_start = i
            continue
        i += 1
    if n.kind == 'interface':
        n.stat |= n.inst; n.inst = set()

def split_top(h):
    out = []; d = 0; cur = ''
    for c in h:
        if c in '(<[{': d += 1
        elif c in ')>]}': d -= 1
        if c == ',' and d == 0: out.append(cur); cur = ''; continue
        cur += c
    if cur.strip(): out.append(cur)
    return out

_cache = {}
def chain_members(name, local_nodes, seen=None):
    """(instance, static) member names of class `name` and its superclasses."""
    seen = seen or set()
    if name in seen or name is None: return set(), set()
    seen.add(name)
    for n in local_nodes:
        if n.name == name:
            i, st = chain_members(n.ext, local_nodes, seen)
            return n.inst | i, n.stat | st
    if name in _cache: return _cache[name]
    _cache[name] = (set(), set())
    paths = java_index().get(name, [])
    if not paths: return set(), set()
    s, _ = protect(open(paths[0], errors='ignore').read())
    roots, nodes = parse(s)
    for n in nodes:
        if n.name == name and n.parent is None:
            i, st = chain_members(n.ext, nodes, seen)
            res = (n.inst | i, n.stat | st)
            _cache[name] = res
            return res
    return set(), set()

LOCAL = re.compile(r'(?<![\w.])(?:[A-Za-z_][\w.]*(?:\s*<[^;(){}=]*?>)?(?:\s*\[\s*\])*)\s+([a-z_]\w*)\s*(?=[=;,:)])')
LAMBDA1 = re.compile(r'(?<![\w.])([a-z_]\w*)\s*->')
LAMBDA2 = re.compile(r'\(([\w\s,]*)\)\s*->')

def locals_of(t):
    names = set()
    for m in LOCAL.finditer(t):
        typ = t[m.start():m.start(1)].split()[0] if t[m.start():m.start(1)].split() else ''
        if typ in ('return', 'new', 'throw', 'else', 'case', 'instanceof', 'goto', 'break', 'continue'): continue
        names.add(m.group(1))
    for m in LAMBDA1.finditer(t): names.add(m.group(1))
    for m in LAMBDA2.finditer(t):
        for p in m.group(1).split(','):
            p = p.strip().split()
            if p: names.add(p[-1])
    return names

def process(src):
    s, lits = protect(src)
    roots, nodes = parse(s)
    inners = [n for n in nodes if n.inner and not n.local]
    if not inners and not re.search(r'\b\w+\.this\b', s):
        return src
    edits = []  # (pos, oldlen, newtext)
    def ancestors(n):
        a = []; p = n.parent
        while p is not None:
            a.append(p)
            if not n.inner: break
            n = p; p = p.parent
        return a
    def chain_up(n):
        """classes reachable through outer refs: [(depth, node)]"""
        out = []; cur = n; d = 0
        while cur.inner and not cur.local:
            d += 1; cur = cur.parent; out.append((d, cur))
        return out
    for n in nodes:
        t = own_text(s, n)
        base = n.bstart + 1
        up = chain_up(n)
        # X.this
        for m in re.finditer(r'(?<![\w.])(\w+)\.this\b', t):
            name = m.group(1)
            if name == n.name: rep = 'this'
            else:
                hit = [d for d, a in up if a.name == name]
                if not hit: continue
                rep = '.'.join(['outer'] * hit[0])
            edits.append((base + m.start(), m.end() - m.start(), rep))
        if not up: continue
        own_i, own_s = chain_members(n.name, nodes)
        excl_base = own_i | own_s | {n.name}
        # per-member-body local scopes
        scopes = []
        i2 = 0; depth = 0; last = 0
        while i2 < len(t):
            ch = t[i2]
            if ch == '{' and depth == 0:
                e2 = match(t, i2)
                header = t[last:i2]
                scopes.append((last, e2, locals_of(header + ";" + t[i2:e2+1])))
                i2 = e2 + 1; last = i2; continue
            if ch == ';' and depth == 0: last = i2 + 1
            i2 += 1
        def excl_at(pos):
            for a, b2, loc in scopes:
                if a <= pos <= b2: return excl_base | loc
            return excl_base
        levels = []
        for d, a in up:
            ai, ast = chain_members(a.name, nodes)
            levels.append((d, ai, ast))
        for m in re.finditer(r'(?<![\w.$])([a-zA-Z_]\w*)\b', t):
            name = m.group(1)
            if name in KW or name in excl_at(m.start()): continue
            if t[max(0, m.start()-4):m.start()] == 'new ': continue
            after = t[m.end():m.end()+2]
            if after.startswith(':') and not after.startswith('::'):
                # label or ternary/case; only skip labels (identifier at statement start)
                if re.search(r'(^|[;{}])\s*$', t[:m.start()]): continue
            for d, ai, ast in levels:
                if name in ast: break
                if name in ai:
                    edits.append((base + m.start(), 0, 'outer.' * d))
                    break
    # constructors and fields of inner classes
    for n in inners:
        P = n.parent
        sup_inner = None
        for c in nodes:
            if c.name == n.ext and c.inner and c.parent is P: sup_inner = c
        if not n.ctors:
            if sup_inner:
                txt = '\n\t%s(%s outer) { super(outer); }\n' % (n.name, P.name)
            else:
                txt = '\n\tfinal %s outer;\n\t%s(%s outer) { this.outer = outer; }\n' % (P.name, n.name, P.name)
            edits.append((n.bstart + 1, 0, txt))
        else:
            if not sup_inner:
                edits.append((n.bstart + 1, 0, '\n\tfinal %s outer;\n' % P.name))
            t = own_text(s, n)
            for cs in n.ctors:
                k = n.bstart + 1 + cs
                mm = re.compile(r'\b' + n.name + r'\s*\(').search(s, k)
                pos = mm.end()
                close = match(s, pos - 1, '(', ')')
                empty = s[pos:close].strip() == ''
                edits.append((pos, 0, '%s outer%s' % (P.name, '' if empty else ', ')))
                b = s.index('{', close)
                body_start = b + 1
                cm = re.match(r'\s*(super|this)\s*\(', s[body_start:])
                if cm:
                    cp = body_start + cm.end()
                    cclose = match(s, cp - 1, '(', ')')
                    semi = s.index(';', cclose)
                    if cm.group(1) == 'this' or sup_inner:
                        e2 = s[cp:cclose].strip() == ''
                        edits.append((cp, 0, 'outer' + ('' if e2 else ', ')))
                        if cm.group(1) == 'super' and not sup_inner:
                            edits.append((semi + 1, 0, ' this.outer = outer;'))
                    else:
                        edits.append((semi + 1, 0, ' this.outer = outer;'))
                else:
                    if not sup_inner:
                        edits.append((body_start, 0, ' this.outer = outer;'))
                    else:
                        edits.append((body_start, 0, ' super(outer);'))
    # instantiations
    names = {n.name: n for n in inners}
    if names:
        for m in re.finditer(r'(?:(\w+)\s*\.\s*)?new\s+(\w+)\s*(?:<[^()]*>)?\s*\(', s):
            nm = m.group(2)
            if nm not in names: continue
            target = names[nm].parent
            pos = m.end()
            close = match(s, pos - 1, '(', ')')
            empty = s[pos:close].strip() == ''
            if m.group(1):
                ref = m.group(1)
                edits.append((m.start(), m.end() - m.start(), 'new %s(' % nm))
                edits.append((pos, 0, ref + ('' if empty else ', ')))
                continue
            # innermost class containing pos
            ctx = None
            for c in nodes:
                if c.bstart < m.start() < c.bend and (ctx is None or c.bstart > ctx.bstart): ctx = c
            if ctx is None: continue
            if ctx is target: ref = 'this'
            else:
                ref = None; cur = ctx; d = 0
                while cur.inner and not cur.local:
                    d += 1; cur = cur.parent
                    if cur is target: ref = '.'.join(['outer'] * d); break
                if ref is None: ref = '/*OUTER?*/this'
            edits.append((pos, 0, ref + ('' if empty else ', ')))
    # apply
    edits.sort(key=lambda e: (e[0], e[1]), reverse=True)
    out = s
    last = None
    for pos, ln, txt in edits:
        if last == (pos, ln, txt): continue
        last = (pos, ln, txt)
        out = out[:pos] + txt + out[pos+ln:]
    return restore(out, lits)

if __name__ == '__main__':
    for p in sys.argv[1:]:
        print(process(open(p).read()))
