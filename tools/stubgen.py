"""Generate inert Java skeletons for not-yet-converted classes, holding only the members the
converted code uses. They are then run through the normal translator (see regen_stubs.sh).

usage: stubgen.py OUTDIR spec...
  spec = path/to/X.java:Class:member,member,...   ('<init>' = all constructors)
Bodies: void -> {}, boolean -> false, numbers -> 0, char -> 0, else null.
Fields: static final constants keep their initializer; others lose it (and 'final').
"""
import re, sys, os

outdir = sys.argv[1]
os.makedirs(outdir, exist_ok=True)

def strip_comments(s):
    rx = re.compile(r'"(?:\\.|[^"\\\n])*"|\'(?:\\.|[^\'\\\n])*\'|/\*.*?\*/|//[^\n]*', re.S)
    return rx.sub(lambda m: m.group(0) if m.group(0)[0] in '"\'' else re.sub(r'[^\n]', ' ', m.group(0)), s)

def match_brace(s, i):
    d = 0
    while i < len(s):
        if s[i] == '{': d += 1
        elif s[i] == '}':
            d -= 1
            if d == 0: return i
        elif s[i] == '"':
            i += 1
            while s[i] != '"':
                if s[i] == '\\': i += 1
                i += 1
        elif s[i] == "'":
            i += 1
            while s[i] != "'":
                if s[i] == '\\': i += 1
                i += 1
        i += 1
    return -1

DEFAULTS = {'void': None, 'boolean': 'false', 'int': '0', 'long': '0', 'short': '0', 'byte': '0',
            'double': '0', 'float': '0', 'char': '0'}

def body_for(ret):
    if ret == 'void': return '{ }'
    v = DEFAULTS.get(ret, 'null')
    if ret in ('short', 'byte', 'char', 'float'): v = '(%s) 0' % ret
    return '{ return %s; }' % v

for spec in sys.argv[2:]:
    paths, cls, members = spec.split(':')
    want = set(members.split(',')) if members else set()
    newret = set(w[:-4] for w in want if w.endswith('!new'))
    want = set(w[:-4] if w.endswith('!new') else w for w in want)
    paths = paths.split('|')
    body = ''; imports = []; pkg = None; src = ''
    for k, path in enumerate(paths):
        s1 = strip_comments(open(path).read())
        if pkg is None:
            pkg = re.search(r'^package\s+[\w.]+;', s1, re.M).group(0); src = s1
        imports += [im for im in re.findall(r'^import\s+[\w.*]+;', s1, re.M) if im not in imports]
        own = cls if k == 0 else os.path.basename(path)[:-5]
        cm = re.search(r'\b(?:class|interface)\s+' + own + r'\b[^{]*\{', s1)
        b1 = s1[cm.end():match_brace(s1, cm.end() - 1)]
        if k > 0: b1 = re.sub(r'\b' + own + r'\s*\(', 'NOT_A_CTOR(', b1)
        body += '\n' + b1 + '\n'
    # depth-0 declarations of the class body
    out = []; i = 0; d = 0; start = 0
    decls = []
    while i < len(body):
        c = body[i]
        if c == '{':
            if d == 0:
                head = body[start:i]
                e = match_brace(body, i)
                decls.append((head.strip(), body[i:e+1]))
                i = e + 1; start = i; continue
            d += 1
        elif c == ';' and d == 0:
            decls.append((body[start:i].strip(), None)); start = i + 1
        elif c == '"':
            i += 1
            while body[i] != '"':
                if body[i] == '\\': i += 1
                i += 1
        i += 1
    members_out = []
    for head, blk in decls:
        head = re.sub(r'@\w+(\([^)]*\))?\s*', '', head).strip()
        if not head: continue
        mm = re.match(r'^((?:(?:public|protected|private|static|final|synchronized|abstract|native)\s+)*)(<[^>]+>\s+)?([\w.<>\[\], ?]+?)\s+(\w+)\s*\(([^)]*)\)\s*(throws [\w., ]+)?$', head, re.S)
        cm2 = re.match(r'^((?:(?:public|protected|private)\s+)*)' + cls + r'\s*\(([^)]*)\)\s*(throws [\w., ]+)?$', head, re.S)
        if cm2 and '<init>' in want:
            members_out.append('public %s(%s) { }' % (cls, cm2.group(2)))
            if cm2.group(2).strip() and 'protected %s() { }' % cls not in members_out:
                members_out.append('protected %s() { }' % cls)  # for stub subclasses
            continue
        if mm and blk is not None or (mm and blk is None and 'abstract' in (mm.group(1) or '')):
            if mm.group(4) not in want: continue
            mods = re.sub(r'\b(private|protected|synchronized|final|native|abstract)\s+', '', mm.group(1) or '')
            if 'public' not in mods: mods = 'public ' + mods
            _nt = re.sub(r'^(Set|List|Map|Collection|SortedSet|SortedMap)\b', lambda x: {'Set':'HashSet','List':'ArrayList','Map':'HashMap','Collection':'ArrayList','SortedSet':'TreeSet','SortedMap':'TreeMap'}[x.group(1)], mm.group(3).strip())
            body = ('{ return new %s(); }' % _nt) if mm.group(4) in newret else body_for(mm.group(3).strip())
            members_out.append('%s%s%s %s(%s) %s' % (mods, mm.group(2) or '', mm.group(3), mm.group(4), mm.group(5), body))
            continue
        if blk is None:
            fm = re.match(r'^((?:(?:public|protected|private|static|final|volatile|transient)\s+)*)([\w.<>\[\], ?]+?)\s+(\w+)\s*(=\s*(.*))?$', head, re.S)
            if fm and fm.group(3) in want:
                mods = fm.group(1) or ''
                const = 'static' in mods and 'final' in mods and fm.group(4)
                mods = re.sub(r'\b(private|protected)\s+', '', mods)
                if 'public' not in mods: mods = 'public ' + mods
                if const:
                    members_out.append('%s%s %s = %s;' % (mods, fm.group(2), fm.group(3), fm.group(5).strip()))
                else:
                    members_out.append('%s%s %s;' % (re.sub(r'\bfinal\s+', '', mods), fm.group(2), fm.group(3)))
    missing = want - {'<init>', '<extends>'} - set(w for w in want if w.startswith('<extends=')) - set(re.findall(r'(\w+)\s*(?:\(|=|;)', ' '.join(members_out)))
    if missing: print('stubgen: %s: not found: %s' % (cls, ', '.join(sorted(missing))), file=sys.stderr)
    seen = set(); dedup = []
    for m in members_out:
        key = re.sub(r'\{.*$', '', m).strip()
        key = re.sub(r'(\w+)\s*(,|\))', r'\2', key)  # drop parameter names
        if key not in seen: seen.add(key); dedup.append(m)
    members_out = dedup
    text = ' '.join(members_out)
    imports = [im for im in imports if re.search(r'\b' + re.escape(im.rstrip(';').split('.')[-1]) + r'\b', text)]
    kind = 'interface' if re.search(r'\binterface\s+' + cls + r'\b', src) else 'class'
    ext = ''
    forced = [w for w in want if w.startswith('<extends=')]
    if forced:
        ext = ' extends ' + forced[0][len('<extends='):-1]
    elif '<extends>' in want:
        em = re.search(r'\bclass\s+' + cls + r'\b\s*(?:<[^>]*>)?\s*extends\s+([\w.]+)', src)
        if em:
            ext = ' extends ' + em.group(1)
            sup = em.group(1).split('.')[-1]
            imports += [im for im in re.findall(r'^import\s+[\w.]+;', src, re.M) if im.rstrip(';').endswith('.' + sup) and im not in imports]
    java = '\n'.join([pkg] + imports + ['', '/** Not yet converted: inert stub generated by tools/stubgen.py. */',
                                        'public %s %s%s {' % (kind, cls, ext)] + ['\t' + m for m in members_out] + ['}', ''])
    open(os.path.join(outdir, cls + '.java'), 'w').write(java)
