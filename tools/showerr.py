import re,sys
seen=set()
pat=sys.argv[1] if len(sys.argv)>1 else ''
for l in open('/tmp/err.txt'):
    m=re.match(r'(/\S+?)\((\d+),(\d+)\): error (CS\d+): (.*?) \[',l)
    if not m or not re.search(pat,l): continue
    f,ln=m.group(1),int(m.group(2))
    if (f,ln) in seen: continue
    seen.add((f,ln))
    src=open(f).read().split('\n')[ln-1].strip()
    print(f.split('/')[-1],ln,m.group(4),m.group(5)[:90],'\n    ',src[:200])
