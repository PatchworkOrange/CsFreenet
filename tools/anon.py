"""Java anonymous classes of single-method job types -> C# lambda wrappers (on Java source)."""
import re
from j2cs_post_helpers import match_brace

def method_body(cls_body, sig_rx):
    m = re.search(sig_rx, cls_body)
    if not m: return None, None
    b = cls_body.index('{', m.end()-1)
    e = match_brace(cls_body, b)
    return cls_body[b+1:e], (m.start(), e+1)

def strip_members(body, spans):
    rest = body
    for a, b in sorted(spans, reverse=True):
        rest = rest[:a] + rest[b:]
    rest = re.sub(r'@Override', '', rest)
    rest = re.sub(r'//[^\n]*', '', rest)
    rest = re.sub(r'/\*.*?\*/', '', rest, flags=re.S)
    return rest

def anon(src):
    out = src
    pos = 0
    rx = re.compile(r'new (PersistentJob|Runnable|PrioRunnable|NativeThread\.PrioRunnable|FastRunnable)\(\)\s*\{')
    while True:
        m = rx.search(out, pos)
        if not m: return out
        b = m.end() - 1
        e = match_brace(out, b)
        body = out[b+1:e]
        kind = m.group(1).split('.')[-1]
        spans = []
        ok = True
        name = None
        ts, tspan = method_body(body, r'public\s+String\s+toString\s*\(\s*\)\s*\{')
        if tspan:
            spans.append(tspan)
            mm = re.match(r'\s*return\s+(.*?);\s*$', ts, re.S)
            name = mm.group(1) if mm else None
        if kind == 'PersistentJob':
            rb, rspan = method_body(body, r'public\s+boolean\s+run\s*\(\s*(?:final\s+)?ClientContext\s+(\w+)\s*\)\s*(?:throws[^{]*)?\{')
            if rspan:
                var = re.search(r'ClientContext\s+(\w+)', body[rspan[0]:rspan[1]]).group(1)
                spans.append(rspan)
                rep = 'new PersistentJob(%s -> {%s}%s)' % (var, rb, (', ' + name) if name else '')
        else:
            rb, rspan = method_body(body, r'public\s+void\s+run\s*\(\s*\)\s*\{')
            if rspan:
                spans.append(rspan)
                if kind == 'PrioRunnable':
                    pb, pspan = method_body(body, r'public\s+int\s+getPriority\s*\(\s*\)\s*\{')
                    if not pspan: ok = False
                    else:
                        spans.append(pspan)
                        mm = re.match(r'\s*return\s+(.*?);\s*$', pb, re.S)
                        if not mm: ok = False
                        else: rep = 'new PrioRunnable(() -> {%s}, %s%s)' % (rb, mm.group(1), (', ' + name) if name else '')
                else:
                    rep = 'new %s(() -> {%s}%s)' % ('Runnable' if kind == 'Runnable' else 'FastRunnable', rb, (', ' + name) if name else '')
        if not rspan: ok = False
        if ok and strip_members(body, spans).strip() != '':
            ok = False
        if ok:
            from j2cs import protect as _pr
            pb, _ = _pr(body)
            if re.search(r'(?<![\w.])this\b', pb):
                ok = False   # 'this' is the anonymous object: needs a real class (anon2)
        if not ok:
            pos = m.end(); continue
        out = out[:m.start()] + rep + out[e+1:]
        pos = m.start() + 1

# ---- anonymous implementations of interfaces -> lambda-based adapter classes ----
ADAPTERS = {}   # iface -> list of (ret, name, params, field)
ADAPTER_CTX = {}   # iface -> (written name, package line, imports)

def split_params(p):
    out = []; d = 0; cur = ''
    for c in p:
        if c in '<(': d += 1
        elif c in '>)': d -= 1
        if c == ',' and d == 0: out.append(cur.strip()); cur = ''; continue
        cur += c
    if cur.strip(): out.append(cur.strip())
    res = []
    for q in out:
        q = re.sub(r'\bfinal\s+', '', q).strip()
        q = re.sub(r'@\w+\s*', '', q)
        typ, name = q.rsplit(None, 1)
        res.append((typ, name))
    return res

BOX = {'boolean': 'Boolean', 'int': 'Integer', 'long': 'Long', 'short': 'Short', 'byte': 'JBytePrim__', 'double': 'Double', 'float': 'Float', 'char': 'Character', 'File': 'FileInfo'}

def anon_ifaces(src, ifaces):
    from j2cs import protect, restore
    out = src; pos = 0
    rx = re.compile(r'new ([A-Z][\w.]*)\(\)\s*\{')
    while True:
        m = rx.search(out, pos)
        if not m: return out
        t = m.group(1).split('.')[-1]
        if t not in ifaces or t in ('Runnable', 'PrioRunnable', 'FastRunnable', 'PersistentJob'):
            pos = m.end(); continue
        b = m.end() - 1
        e = match_brace(out, b)
        body = re.sub(r'(?:private\s+)?static\s+final\s+long\s+serialVersionUID\s*=\s*-?\d+L\s*;', '', out[b+1:e])
        prot, lits = protect(body)
        # collect methods; reject if anything else present
        meths = []; i = 0; ok = True; rest = prot
        mrx = re.compile(r'(?:@\w+\s*)*(?:public\s+|protected\s+)?(?:final\s+)?([\w.<>\[\], ?]+?)\s+(\w+)\s*\(([^()]*)\)\s*(?:throws\s+[\w., ]+)?\s*\{')
        spans = []
        for mm in mrx.finditer(prot):
            if any(a <= mm.start() < bb for a, bb in spans): continue
            bb = match_brace(prot, mm.end() - 1)
            spans.append((mm.start(), bb + 1))
            meths.append((mm.group(1).strip(), mm.group(2), mm.group(3), prot[mm.end():bb]))
        for a, bb in sorted(spans, reverse=True): rest = rest[:a] + rest[bb+1:]
        rest = re.sub(r'@\w+', '', rest)
        if rest.strip() or not meths:
            pos = m.end(); continue
        # bodies calling the anonymous object's own methods need a real class (anon2)
        own = set(n for _, n, _, _ in meths)
        if any(re.search(r'(?<![\w.])(' + '|'.join(map(re.escape, own)) + r')\s*\(', mb) for _, _, _, mb in meths):
            pos = m.end(); continue
        lst = ADAPTERS.setdefault(t, [])
        if t not in ADAPTER_CTX:
            pk = re.search(r'^package\s+[\w.]+;', src, re.M)
            outer_n = m.group(1).split('.')[0]
            imps = re.findall(r'^import\s+(?:static\s+)?[\w.*]+;', src, re.M)
            ADAPTER_CTX[t] = (m.group(1), pk.group(0) if pk else '', imps)
        assigns = []
        for ret, name, params, mbody in meths:
            ps = split_params(params)
            sig = (ret, name, tuple(ty for ty, _ in ps))
            field = None
            for r2, n2, p2, f2 in lst:
                if (r2, n2, p2) == sig: field = f2
            if field is None:
                k = sum(1 for _, n2, _, _ in lst if n2 == name)
                field = name + '_' + (str(k + 1) if k else '')
                lst.append((ret, name, sig[2], field))
            mbody = re.sub(r'(?<![\w.])this\b', '__a', mbody)
            assigns.append('__a.%s = (%s) -> {%s};' % (field, ', '.join(n for _, n in ps), mbody))
        rep = 'Anon.of(new Anon_%s(), __a -> { %s })' % (t, ' '.join(assigns))
        rep = restore(rep, lits)
        out = out[:m.start()] + rep + out[e+1:]
        pos = m.start() + 1

def adapter_java(iface):
    written, pk, imps = ADAPTER_CTX.get(iface, (iface, '', []))
    lines = [pk] + imps + ['public class Anon_%s implements %s {' % (iface, written)]
    for ret, name, ptypes, field in ADAPTERS[iface]:
        boxed = [BOX.get(p, p) for p in ptypes]
        if ret == 'void':
            dt = 'Action' + ('<%s>' % ', '.join(boxed) if boxed else '')
        else:
            dt = 'Func<%s>' % ', '.join(boxed + [BOX.get(ret, ret)])
        lines.append('\tpublic %s %s;' % (dt, field))
        params = ', '.join('%s p%d' % (p, i) for i, p in enumerate(ptypes))
        args = ', '.join('p%d' % i for i in range(len(ptypes)))
        call = '%s.invoke(%s)' % (field, args)
        lines.append('\tpublic %s %s(%s) { %s%s; }' % (ret, name, params, '' if ret == 'void' else 'return ', call))
    lines.append('}')
    return '\n'.join(lines) + '\n'
