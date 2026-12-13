"""C#-level fixups for translated files:
 - instance field initializers that use instance members / this / lambdas move into constructors
   (Java runs them after super(); C# forbids them in initializers)
 - 'case NAME:' on JavaEnum constants -> pattern labels
 - a final 'break;' in every switch (Java lets the last section fall out)
 - J-aliases for 1-argument get/add/remove/contains/put methods (calls are translated to J* names)
usage: post_cs.py project_dir files..."""
import re, sys, os, glob
sys.path.insert(0, '/home/claude/tools')
from j2cs import protect, restore
from virt import CLS, match

def enum_table(proj):
    tab = {}
    for p in glob.glob(proj + '/**/*.cs', recursive=True):
        if '/obj/' in p: continue
        t = open(p, errors='ignore').read()
        nsm = re.search(r'^namespace\s+([\w.]+)', t, re.M)
        ns = nsm.group(1) if nsm else ''
        for m in re.finditer(r'class (\w+) : JavaEnum<\1>', t):
            outers = []
            for cm in CLS.finditer(t, 0, m.start()):
                cb = cm.end() - 1
                if cm.start() < m.start() and match(t, cb, '{', '}') > m.start(): outers.append(cm.group(2))
            qual = '.'.join([ns] + outers + [m.group(1)]) if ns else m.group(1)
            body_start = t.index('{', m.end())
            body = t[body_start:match(t, body_start, '{', '}')]
            for c in re.finditer(r'public static readonly ' + m.group(1) + r' ([A-Z_0-9]+)\s*=', body):
                tab.setdefault(c.group(1), []).append(qual)
    return tab

def classes(s):
    res = []
    for m in CLS.finditer(s):
        if m.group(1) != 'class': continue
        b = m.end() - 1
        e = match(s, b, '{', '}')
        res.append((m.group(2), m.start(), b, e, s[max(0, m.start() - 80):m.start()]))
    return res

def depth0_mask(s, b, e):
    """positions inside class body at member depth (nested types blanked out)"""
    body = list(s[b+1:e])
    for nm in CLS.finditer(s, b + 1, e):
        nb = nm.end() - 1
        ne = match(s, nb, '{', '}')
        for k in range(nm.start() - b - 1, ne - b):
            if 0 <= k < len(body) and body[k] != '\n': body[k] = ' '
    return ''.join(body)

FIELD = re.compile(r'(?m)^([ \t]*)((?:(?:public|private|protected|internal|readonly|volatile|new)[ \t]+)*)([\w.]+(?:<[^;=(){}]*?>)?(?:\[,*\])*\??)[ \t]+(\w+)[ \t]*=[ \t]*')

def move_initializers(s):
    edits = []
    for name, cstart, b, e, pre in classes(s):
        if re.search(r'\bstatic\s+(?:\w+\s+)*$', pre): continue
        mb = depth0_mask(s, b, e)
        dep = []; d = 0
        for ch in mb:
            dep.append(d)
            if ch in '{': d += 1
            elif ch == '}': d -= 1
        inst = set(re.findall(r'(?m)^[ \t]*(?:(?:public|private|protected|internal|readonly|volatile|virtual|override|abstract|new|sealed)[ \t]+)*[\w.<>\[\],?]+[ \t]+(\w+)[ \t]*[=;(]', mb))
        inst -= set(re.findall(r'(?m)^[ \t]*(?:\w+[ \t]+)*?(?:static|const)[ \t]+(?:\w+[ \t]+)*?[\w.<>\[\],?]+[ \t]+(\w+)[ \t]*[=;(]', mb))
        moves = []
        for fm in FIELD.finditer(mb):
            if dep[fm.start(3)] != 0: continue
            mods = fm.group(2)
            if 'const' in mods or 'static' in mods: continue
            if fm.group(3) in ('return', 'var', 'new', 'else', 'throw', 'case', 'using'): continue
            # expression up to ';' at depth 0
            k = fm.end(); dd = 0
            while k < len(mb):
                c = mb[k]
                if c in '([{': dd += 1
                elif c in ')]}': dd -= 1
                elif c == ';' and dd == 0: break
                k += 1
            expr = mb[fm.end():k]
            ids = set(re.findall(r'(?<![\w.])([A-Za-z_]\w*)\b(?!\s*\.\s*\w+\s*\()', expr)) | set(re.findall(r'(?<![\w.])([A-Za-z_]\w*)\s*\(', expr))
            if not ('=>' in expr or re.search(r'\bthis\b', expr) or (ids & inst)): continue
            moves.append((b + 1 + fm.start(), b + 1 + fm.end(), b + 1 + k, fm.group(4), s[b+1+fm.end():b+1+k]))
        if not moves: continue
        assigns = ''.join(' this.%s = %s;' % (n, ex) for (_, _, _, n, ex) in moves)
        # constructors
        ctors = list(re.finditer(r'(?m)^[ \t]*(?:(?:public|private|protected|internal)[ \t]+)*' + name + r'[ \t]*\(', mb))
        ctors = [c for c in ctors if dep[c.start() + len(c.group(0)) - len(c.group(0).lstrip())] == 0]
        found = False
        for c in ctors:
            po = b + 1 + c.end() - 1
            pc = match(s, po, '(', ')')
            k = pc + 1
            while s[k].isspace(): k += 1
            chain = None
            if s[k] == ':':
                cm = re.match(r':\s*(base|this)\s*\(', s[k:])
                chain = cm.group(1)
                cp = k + cm.end() - 1
                k = match(s, cp, '(', ')') + 1
                while s[k].isspace(): k += 1
            if s[k] != '{': continue
            found = True
            if chain == 'this': continue
            edits.append((k + 1, 0, assigns))
        if not found:
            edits.append((b + 1, 0, '\n\tpublic %s() {%s }\n' % (name, assigns)))
        for (fs, ee, ke, n, ex) in moves:
            edits.append((ee - 1, ke - (ee - 1), ''))   # remove ' = expr' keep ';'
            # strip trailing '=' and spaces before
    out = s
    for pos, ln, txt in sorted(edits, key=lambda x: (-x[0], x[1])):
        out = out[:pos] + txt + out[pos+ln:]
    out = re.sub(r'[ \t]*=[ \t]*;', ';', out)
    return out

def enum_switch(s, tab, file_consts):
    out = s; pos = 0
    while True:
        m = re.compile(r'\bswitch\s*\(').search(out, pos)
        if not m: return out
        po = m.end() - 1
        pc = match(out, po, '(', ')')
        expr = out[po+1:pc].strip()
        k = pc + 1
        while out[k].isspace(): k += 1
        if out[k] != '{': pos = m.end(); continue
        e = match(out, k, '{', '}')
        body = out[k+1:e]
        # only labels at this switch's depth
        d = 0; newbody = []; i = 0
        labels = list(re.finditer(r'\bcase\s+([A-Z_][A-Z_0-9]*)\s*:', body))
        rep = []
        for lm in labels:
            seg = body[:lm.start()]
            dd = seg.count('{') - seg.count('}')
            if dd != 0: continue
            nm = lm.group(1)
            if nm in file_consts or nm not in tab: continue
            enums = tab[nm]
            t = enums[0]
            for cand in enums:
                if re.search(r'\b' + cand.split('.')[-1] + r'\b', s): t = cand; break
            rep.append((lm.start(), lm.end(), 'case var _ when %s == %s.%s:' % (expr, t, nm)))
        for a, bb, txt in reversed(rep):
            body = body[:a] + txt + body[bb:]
        out = out[:k+1] + body + out[e:]
        pos = m.end()

def final_break(s):
    out = s; pos = 0
    while True:
        m = re.compile(r'\bswitch\s*\(').search(out, pos)
        if not m: return out
        po = m.end() - 1
        pc = match(out, po, '(', ')')
        k = pc + 1
        while out[k].isspace(): k += 1
        if out[k] != '{': pos = m.end(); continue
        e = match(out, k, '{', '}')
        before = out[k+1:e].rstrip()
        if before and not re.search(r'(\bbreak|\breturn\b[^;]*|\bthrow\b[^;]*|\bcontinue|\bgoto\b[^;]*);$', before) and re.search(r'\b(case\b|default\s*:)', before):
            out = out[:e] + ' break; ' + out[e:]
        pos = m.end()

def labeled_loops(s):
    out = s
    while True:
        m = re.search(r'(?m)(?<![\w.?:])([A-Za-z_]\w*)\s*:\s*(?=(?:for|foreach|while|do)\b)', out)
        if not m: return out
        if m.group(1) in ('default', 'case', 'else'): 
            # not a label; avoid infinite loop by marking
            out = out[:m.end()] + out[m.end():]
            return out
        label = m.group(1)
        k = m.end()
        kw = re.match(r'(for|foreach|while|do)\b', out[k:]).group(1)
        j = k + len(kw)
        if kw != 'do':
            while out[j].isspace(): j += 1
            j = match(out, j, '(', ')') + 1
        while out[j].isspace(): j += 1
        if out[j] != '{':
            out = out[:m.start()] + out[m.end():]   # body without braces: no jumps possible across it
            continue
        be = match(out, j, '{', '}')
        end = be + 1
        if kw == 'do':
            wm = re.match(r'\s*while\s*\(', out[end:])
            pe = match(out, end + wm.end() - 1, '(', ')')
            end = out.index(';', pe) + 1
        body = out[j:be]
        uses_break = re.search(r'\bbreak\s+' + label + r'\s*;', body) is not None
        body = re.sub(r'\bcontinue\s+' + label + r'\s*;', 'goto %s_continue;' % label, body)
        body = re.sub(r'\bbreak\s+' + label + r'\s*;', 'goto %s_break;' % label, body)
        body += ' %s_continue: ;' % label
        tail = out[be:end]
        after = (' %s_break: ;' % label) if uses_break else ''
        out = out[:m.start()] + out[m.end():j] + body + tail + after + out[end:]

def j_aliases(s):
    edits = []
    for name, cstart, b, e, pre in classes(s):
        mb = depth0_mask(s, b, e)
        have_names = set(re.findall(r'(?m)^[ \t]*(?:\[[^\]\n]*\][ \t]*)*(?:\w+[ \t]+)*[\w<>\[\],.?]+[ \t]+(J(?:Get|Add|Remove|Contains|Put|IsEmpty|Read))[ \t]*\(', mb))
        have = set()
        for mm in re.finditer(r'(?m)^[ \t]*(?:\[[^\]\n]*\][ \t]*)*((?:(?:public|internal|protected)[ \t]+)(?:(?:virtual|override|abstract|new)[ \t]+)*)([\w.<>\[\],?]+)[ \t]+(Get|Add|Remove|Contains|Put|IsEmpty|Read)[ \t]*\(([^()]*)\)', mb):
            ret, meth, params = mm.group(2), mm.group(3), mm.group(4).strip()
            n = 0 if not params else params.count(',') + 1
            key = 'J%s/%d' % (meth, n)
            if key in have or ('J' + meth) in have_names: continue
            have.add(key)
            args = ', '.join(p.split()[-1] for p in params.split(',')) if params else ''
            vis = 'public' if 'public' in mm.group(1) else 'internal'
            edits.append((e, '\t%s %s J%s(%s) => %s(%s);\n' % (vis, ret, meth, params, meth, args)))
    out = s
    for pos, txt in sorted(edits, key=lambda x: -x[0]):
        out = out[:pos] + txt + out[pos:]
    return out

if __name__ == '__main__':
    proj = sys.argv[1]
    tab = enum_table(proj)
    for f in sys.argv[2:]:
        s, lits = protect(open(f).read())
        consts = set(re.findall(r'\bconst\s+\w+\s+([A-Z_0-9]+)\s*=', s))
        s = move_initializers(s)
        s = enum_switch(s, tab, consts)
        s = final_break(s)
        s = labeled_loops(s)
        s = j_aliases(s)
        open(f, 'w').write(restore(s, lits))
