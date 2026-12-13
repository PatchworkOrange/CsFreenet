"""Lower the remaining Java anonymous classes (on Java source) the way javac does: each becomes
a named nested class of the enclosing class (an inner class, unless the code is static), its
captured local variables become constructor parameters and fields, and the superclass
constructor arguments are evaluated in the new constructor. inner.py then handles the outer
reference."""
import re, sys, os
sys.path.insert(0, os.path.dirname(__file__))
from j2cs import protect, restore
from inner import parse, match, KW

LOCALDECL = re.compile(r'(?<![\w.])((?:final\s+)?([A-Za-z_][\w.]*(?:\s*<[^;(){}=]*?>)?(?:\s*\[\s*\])*))\s+([a-z_]\w*)\s*(?=[=;,:)])')
NOTTYPE = {'return', 'new', 'throw', 'else', 'case', 'instanceof', 'goto', 'break', 'continue', 'final', 'package', 'import'}

def enclosing_method(s, cls_bstart, cls_bend, pos, nested_spans):
    """(start of header, body start, is_static) of the member body containing pos."""
    i = cls_bstart + 1; last = i
    while i < cls_bend:
        if any(a <= i < b for a, b in nested_spans):
            b = [b for a, b in nested_spans if a <= i < b][0]
            i = b + 1; last = i; continue
        ch = s[i]
        if ch == '{':
            e = match(s, i)
            if i < pos < e:
                header = s[last:i]
                return last, i, re.search(r'\bstatic\b', header) is not None
            i = e + 1; last = i; continue
        if ch == ';':
            last = i + 1
        i += 1
    return None

def hoist_local_classes(s):
    """Java local classes (declared in a method body) become member classes of the enclosing class."""
    while True:
        roots, nodes = parse(s)
        loc = [n for n in nodes if getattr(n, 'local', False)]
        if not loc: return s
        n = loc[-1]
        par = n.parent
        decl = s[n.start:n.bend + 1]
        # static if the enclosing member is static
        em = enclosing_method(s, par.bstart, par.bend, n.start, [(c.start, c.bend) for c in par.children if c is not n])
        static = em is not None and em[2]
        # several methods may declare local classes with the same name: rename the later ones
        name = n.name
        taken = set(c.name for c in par.children if c is not n)
        if name in taken and em is not None:
            k = 2
            while (name + '_' + str(k)) in taken or re.search(r'\b' + name + '_' + str(k) + r'\b', s): k += 1
            newname = name + '_' + str(k)
            mb_start = em[1]; mb_end = match(s, mb_start)
            body = re.sub(r'\b' + re.escape(name) + r'\b', newname, s[mb_start:mb_end + 1])
            s = s[:mb_start] + body + s[mb_end + 1:]
            continue
        decl = re.sub(r'^((?:(?:final|abstract)\s+)*)class', r'\1' + ('static ' if static else '') + 'class', decl)
        s = s[:n.start] + s[n.bend + 1:]
        close = par.bend - (n.bend + 1 - n.start)
        s = s[:close] + '\n\t' + decl + '\n' + s[close:]

def lower(src):
    s, lits = protect(src)
    s = hoist_local_classes(s)
    counter = {}
    while True:
        roots, nodes = parse(s)
        # innermost-first: find an anonymous class body whose body contains no other anonymous class
        found = None
        for m in re.finditer(r'\bnew\s+([A-Z][\w.]*)\s*(<[^(){};]*>)?\s*\(', s):
            po = m.end() - 1
            pc = match(s, po, '(', ')')
            k = pc + 1
            while k < len(s) and s[k].isspace(): k += 1
            if k >= len(s) or s[k] != '{': continue
            e = match(s, k)
            inner_anon = re.search(r'\bnew\s+[A-Z][\w.]*\s*(<[^(){};]*>)?\s*\((?:[^;{}()]|\((?:[^;{}()]|\([^;{}()]*\))*\))*\)\s*\{', s[k+1:e])
            if inner_anon: continue
            found = (m, po, pc, k, e); break
        if not found: break
        m, po, pc, k, e = found
        tname = m.group(1); targs = m.group(2) or ''
        args = s[po+1:pc]
        body = s[k+1:e]
        # enclosing named class
        enc = None
        for n in nodes:
            if n.bstart < m.start() < n.bend and (enc is None or n.bstart > enc.bstart): enc = n
        if enc is None: break
        nested = [(c.start, c.bend) for c in enc.children]
        em = enclosing_method(s, enc.bstart, enc.bend, m.start(), nested)
        static = False; captured = []
        if not em:
            # a field initializer: static if the declaration is
            j = m.start()
            while j > enc.bstart and s[j] not in ';{}': j -= 1
            static = re.search(r'\bstatic\b', s[j+1:m.start()]) is not None
        if em:
            hstart, bstart, static = em
            before = s[hstart:m.start()]
            decls = {}
            # params of the method header
            hdr = s[hstart:bstart]
            for dm in LOCALDECL.finditer(hdr + ';' + s[bstart:m.start()]):
                typ = dm.group(2)
                if typ.split()[0] in NOTTYPE or typ in KW and typ not in ('int', 'long', 'boolean', 'short', 'byte', 'char', 'double', 'float', 'String', 'Object'): continue
                decls[dm.group(3)] = re.sub(r'\s+', ' ', typ)
            used = set(re.findall(r'(?<![\w.])([a-z_]\w*)\b', body + ' ' + args))
            declared_in_body = set(dm.group(3) for dm in LOCALDECL.finditer(body))
            used_in_args = set(re.findall(r'(?<![\w.])([a-z_]\w*)\b', args))
            for name in sorted(used & set(decls)):
                # the superclass arguments are evaluated outside the body, so a name the body
                # also declares (say a method parameter) still means the enclosing variable there
                if name in declared_in_body and name not in used_in_args: continue
                captured.append((decls[name], name))
        # is the target an interface?
        is_iface = False
        jidx = __import__('inner').java_index()
        if tname.split('.')[-1] in jidx:
            t = open(jidx[tname.split('.')[-1]][0], errors='ignore').read()
            is_iface = re.search(r'\binterface\s+' + tname.split('.')[-1] + r'\b', t) is not None
        else:
            for n in nodes:
                if n.name == tname.split('.')[-1]: is_iface = n.kind == 'interface'
        base = re.sub(r'\W', '', tname.split('.')[-1])
        counter[base] = counter.get(base, 0) + 1
        cname = '%s_Anon%d' % (base, counter[base])
        while re.search(r'\b' + cname + r'\b', s):
            counter[base] += 1; cname = '%s_Anon%d' % (base, counter[base])
        fields = ''.join('\t\tfinal %s %s;\n' % (t, n) for t, n in captured)
        params = ', '.join('%s %s' % (t, n) for t, n in captured)
        assigns = ''.join(' this.%s = %s;' % (n, n) for t, n in captured)
        if is_iface:
            ctor = '\t\t%s(%s) {%s }\n' % (cname, params, assigns)
            head = '\t%sclass %s implements %s%s {\n' % ('static ' if static else '', cname, tname, targs)
        else:
            ctor = '\t\t%s(%s) { super(%s);%s }\n' % (cname, params, args, assigns)
            head = '\t%sclass %s extends %s%s {\n' % ('static ' if static else '', cname, tname, targs)
        cls = '\n' + head + fields + ctor + body + '\n\t}\n'
        call = 'new %s(%s)' % (cname, ', '.join(n for t, n in captured))
        # replace expression, then add class before the enclosing class's closing brace
        s = s[:m.start()] + call + s[e+1:]
        delta = len(call) - (e + 1 - m.start())
        close = enc.bend + delta
        s = s[:close] + cls + s[close:]
    return restore(s, lits)

if __name__ == '__main__':
    print(lower(open(sys.argv[1]).read()))
