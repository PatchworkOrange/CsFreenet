import re, sys
SIG = r'((?:public|private|protected|internal)\s+)?((?:static\s+|abstract\s+)*)([\w<>\[\],.?]+)\s+(\w+)\s*\('
for p in sys.argv[1:]:
    s = open(p).read()
    ov = set(m.group(4) for m in re.finditer(r'/\*@Override\*/\s*' + SIG, s))
    nonov = set()
    for m in re.finditer(r'(?m)^[ \t]*' + SIG + r'[^;{)]*\)\s*[{;]', s):
        if m.group(3) in ('return', 'new', 'else', 'throw'): continue
        nonov.add(m.group(4))
    def vis_of(g):
        g = (g or '').strip()
        return 'protected ' if g in ('', 'private') else g + ' '
    def repl(m):
        name = m.group(4)
        if name in nonov or name in ('Equals', 'GetHashCode'):
            return vis_of(m.group(1)) + (m.group(2) or '') + 'override ' + m.group(3) + ' ' + name + '('
        return re.sub(r'/\*@Override\*/\s*', '', m.group(0))
    # base declarations (not preceded by @Override) -> virtual
    def virt(m):
        if m.group(4) not in ov or 'abstract' in (m.group(2) or '') or 'static' in (m.group(2) or '') or m.group(3) in ('return', 'new', 'else', 'throw', 'override', 'virtual'):
            return m.group(0)
        return m.group('ind') + vis_of(m.group(1)) + (m.group(2) or '') + 'virtual ' + m.group(3) + ' ' + m.group(4) + '('
    s = re.sub(r'(?m)^(?P<ind>[ \t]*)' + SIG + r'(?=[^;{)]*\)\s*\{)', virt, s)
    s = re.sub(r'/\*@Override\*/\s*' + SIG, repl, s)
    open(p, 'w').write(s)
