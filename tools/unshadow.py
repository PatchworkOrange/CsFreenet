import re,sys,subprocess
# usage: unshadow.py <build-dir>; repeatedly builds and renames CS0136 locals within their scope.
def match(s,i,o,c):
    d=0
    while i<len(s):
        if s[i]==o: d+=1
        elif s[i]==c:
            d-=1
            if d==0: return i
        i+=1
    raise Exception("nomatch")
def enclosing_open(s,pos):
    d=0;i=pos
    while i>0:
        i-=1
        if s[i]=='}': d+=1
        elif s[i]=='{':
            if d==0: return i
            d-=1
    raise Exception("noenc")
def fix(path,line,col,name):
    s=open(path).read()
    lines=s.split('\n')
    pos=sum(len(l)+1 for l in lines[:line-1])+col-1
    assert s[pos:pos+len(name)]==name,(path,line,s[pos:pos+20])
    # for-header?
    m=None
    k=max(s.rfind('for',max(0,pos-60),pos), s.rfind('foreach',max(0,pos-60),pos))
    if k!=-1 and re.match(r'(for|foreach)\s*\(',s[k:]) and '{' not in s[k:pos] and ';' not in s[k:pos]:
        hdr_open=s.index('(',k); hdr_close=match(s,hdr_open,'(',')')
        j=hdr_close+1
        while s[j].isspace(): j+=1
        end=match(s,j,'{','}') if s[j]=='{' else s.index(';',j)
        start=k
    else:
        start=pos; o=enclosing_open(s,pos); end=match(s,o,'{','}')
        if re.search(r'switch\s*\([^{]*\)\s*$', s[max(0,o-200):o]):
            # switch section: scope ends at the next case/default label at this depth
            d=0; i=pos
            while i<end:
                ch=s[i]
                if ch=='{': d+=1
                elif ch=='}': d-=1
                elif d==0 and re.match(r'\b(case\b|default\s*:)', s[i:i+8]) and not re.match(r'\w', s[i-1]):
                    end=i; break
                i+=1
    n=1
    while re.search(r'\b%s%d\b'%(name,n),s): n+=1
    new='%s%d'%(name,n)
    seg=re.sub(r'(?<![\w.])%s\b'%re.escape(name),new,s[start:end])
    s=s[:start]+seg+s[end:]
    open(path,'w').write(s)
    print("renamed",path.split('/')[-1],line,name,'->',new)
seen=set()
for it in range(40):
    out=subprocess.run(['dotnet','build'],cwd=sys.argv[1],capture_output=True,text=True).stdout
    errs=sorted(set(re.findall(r'(\S+\.cs)\((\d+),(\d+)\): error CS0136: A local or parameter named \'(\w+)\'',out)))
    if not errs: break
    done=set()
    # one per file per iteration, from the bottom so positions stay valid
    for f,l,c,n in sorted(errs,key=lambda e:-int(e[1])):
        if f in done: continue
        if (f,l,n) in seen: print('STUCK',f,l,n); sys.exit(1)
        seen.add((f,l,n)); done.add(f); fix(f,int(l),int(c),n)
print('\n'.join(l for l in out.split('\n') if ' error ' in l)[:3000])
