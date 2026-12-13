"""Qualify interface constants used unqualified by implementing classes.

Java lets a class implementing an interface use its constants bare; C# does not (static
members of interfaces are not inherited). For each interface with constants (translated ones
are scanned; hand-written ones listed in HAND), files declaring a class that implements it,
directly or through translated base classes, get bare uses rewritten to Qualifier.NAME.
usage: iface_consts.py file.cs...
"""
import re, sys, os
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from j2cs import protect, restore

HAND = {}
HAND_BASES = {}

files = sys.argv[1:]
srcs = {f: open(f).read() for f in files}
consts = dict(HAND)
bases = {k: set(v) for k, v in HAND_BASES.items()}
decl_rx = re.compile(r'\b(?:class|interface)\s+(\w+)(?:<[^>{]*>)?\s*:\s*([^{]+?)\s*(?:where\b[^{]*)?\{')
for f, s in srcs.items():
    for m in re.finditer(r'\binterface\s+(I\w+)(?:<[^>{]*>)?[^{]*\{', s):
        # depth-0 constant declarations of the interface body
        i = m.end(); d = 1; j = i
        while d and j < len(s):
            d += {'{': 1, '}': -1}.get(s[j], 0); j += 1
        body = s[i:j-1]
        names = re.findall(r'(?m)^\s*(?:(?:public|internal|protected)\s+)?(?:const|static\s+readonly)\s+[\w<>\[\],. ?]+\s+([A-Z][A-Z0-9_]*)\s*=', body)
        if names: consts[m.group(1)] = (m.group(1), names)
    for m in decl_rx.finditer(s):
        bases.setdefault(m.group(1), set()).update(re.sub(r'<[^<>]*>', '', b).strip().split('.')[-1] for b in m.group(2).split(','))

def implements(cls, iface, seen=()):
    if cls in seen: return False
    for b in bases.get(cls, ()):
        if b == iface or implements(b, iface, seen + (cls,)): return True
    return False

for f, s0 in srcs.items():
    s, lits = protect(s0)
    orig = s
    declared = re.findall(r'\b(?:class|interface)\s+(\w+)', s)
    for iface, (qual, names) in consts.items():
        if not any(c != iface and implements(c, iface) for c in declared): continue
        own = set(re.findall(r'\b(?:const|static\s+readonly)\s+[\w<>\[\],. ?]+\s+([A-Z][A-Z0-9_]*)\s*=', s)) if qual != iface or iface not in declared else set(names)
        for n in names:
            if n in own: continue
            s = re.sub(r'(?<![\w.])' + n + r'\b(?!\s*=[^=])', qual + '.' + n, s)
    if s != orig: open(f, 'w').write(restore(s, lits))
