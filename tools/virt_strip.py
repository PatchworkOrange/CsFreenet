import re, sys
for p in sys.argv[1:]:
    s = open(p).read()
    s = re.sub(r'/\*@Override\*/\s*', '', s)
    open(p, 'w').write(s)
