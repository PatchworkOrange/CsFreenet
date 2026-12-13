"""Java enums -> classes extending JavaEnum<T> (on Java source, before the other passes)."""
import re, sys, os
sys.path.insert(0, os.path.dirname(__file__))
from j2cs import protect, restore
from inner import match

def split_top(s):
    out = []; d = 0; cur = ''
    for c in s:
        if c in '({[<': d += 1
        elif c in ')}]>': d -= 1
        if c == ',' and d == 0: out.append(cur); cur = ''; continue
        cur += c
    if cur.strip(): out.append(cur)
    return out

def convert(src):
    s, lits = protect(src)
    while True:
        m = re.search(r'((?:(?:public|private|protected|static)\s+)*)enum\s+(\w+)\s*((?:implements\s+[\w.<>, ]+)?)\s*\{', s)
        if not m: break
        name = m.group(2)
        b = m.end() - 1
        e = match(s, b)
        body = s[b+1:e]
        # constants end at the first ';' at depth 0 (or the end of the body)
        d = 0; semi = None
        for i, c in enumerate(body):
            if c in '({[': d += 1
            elif c in ')}]': d -= 1
            elif c == ';' and d == 0: semi = i; break
        consts_txt = body[:semi] if semi is not None else body
        rest = body[semi+1:] if semi is not None else ''
        decls = []
        for idx, part in enumerate([p for p in split_top(consts_txt) if p.strip()]):
            part = part.strip()
            part = re.sub(r'^(?:\x00\d+\x00\s*)+', '', part).strip()
            part = re.sub(r'(?:\s*\x00\d+\x00)+$', '', part).strip()
            part = re.sub(r'^(@\w+(\([^)]*\))?\s*)+', '', part)
            if not part: continue
            cm = re.match(r'(\w+)\s*(\((.*?)\))?\s*(\{.*\})?\s*$', part, re.S)
            if not cm: raise ValueError('enum constant: ' + part[:60])
            cname, args, cbody = cm.group(1), (cm.group(3) or '').strip(), cm.group(4) or ''
            allargs = '%d, "%s"%s' % (idx, cname, (', ' + args) if args else '')
            # the name literal must survive restore(): protect it by hand
            decls.append('\tpublic static final %s %s = new %s(%s)%s;\n' % (name, cname, name, allargs, (' ' + cbody) if cbody else ''))
        # constructors
        ctor_rx = re.compile(r'(?m)^(\s*)((?:private\s+|protected\s+|public\s+)?)' + name + r'\s*\(([^()]*)\)\s*\{')
        found = False
        def fixctor(cm2):
            nonlocal found
            found = True
            params = cm2.group(3).strip()
            return '%sprivate %s(int __ordinal, String __name%s) {' % (cm2.group(1), name, (', ' + params) if params else '')
        rest2 = ctor_rx.sub(fixctor, rest)
        # chain: this(...) -> this(__ordinal, __name, ...); otherwise super(__ordinal, __name)
        out_rest = ''; pos = 0
        for cm2 in re.finditer(r'private ' + name + r'\(int __ordinal, String __name[^)]*\)\s*\{', rest2):
            out_rest += rest2[pos:cm2.end()]
            after = rest2[cm2.end():]
            tm = re.match(r'(\s*)this\s*\(', after)
            if tm:
                inner_args_start = cm2.end() + tm.end()
                out_rest += rest2[cm2.end():inner_args_start] + '__ordinal, __name' + ('' if rest2[inner_args_start:].lstrip().startswith(')') else ', ')
                pos = inner_args_start
            else:
                out_rest += ' super(__ordinal, __name);'
                pos = cm2.end()
        out_rest += rest2[pos:]
        if not found:
            out_rest = '\n\tprivate %s(int __ordinal, String __name) { super(__ordinal, __name); }\n' % name + out_rest
        mods = m.group(1)
        is_nested = s.rfind('{', 0, m.start()) != -1 and re.search(r'\b(class|interface|enum)\b', s[:m.start()]) is not None
        mods2 = mods if ('static' in mods or not is_nested) else mods + 'static '
        # abstract methods at depth 0 of this enum only (not of nested types)
        _d = 0; _top = []
        for _c in out_rest:
            if _c == '{': _d += 1
            elif _c == '}': _d -= 1
            elif _d == 0: _top.append(_c)
        abstract = 'abstract ' if re.search(r'\babstract\b[^;{}]*\(', ''.join(_top)) else ''
        impl = m.group(3).strip()
        head = '%s%sclass %s extends JavaEnum<%s>%s {' % (mods2, abstract, name, name, (' ' + impl) if impl else '')
        newbody = '\n' + ''.join(decls) + out_rest
        s = s[:m.start()] + head + newbody + s[e:]
    # enum API
    s = re.sub(r'\b([A-Z]\w*)\.valueOf\(', r'\1.ValueOf(', s)
    return restore(s, lits)

if __name__ == '__main__':
    print(convert(open(sys.argv[1]).read()))
